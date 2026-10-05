#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#include <ctype.h>

// =============================================================================
// Control de acceso Godzilla Gym
//
// Dos lectores en el mismo Arduino:
//   - LECTOR WIEGAND (pines 2 y 3): manda "TAG:<id>" hacia la app.
//   - LECTOR SERIE   (pin 5):       manda "TAG2:<id>" hacia la app.
//
// Los dos son independientes: cada uno tiene su propia lectura y su propio
// bloque de código. El relé de la puerta (pin 7) lo maneja la app con
// "OPEN" / "DENY", igual que siempre.
// =============================================================================


// -----------------------------------------------------------------------------
// Relé de la puerta (compartido por los dos lectores)
// -----------------------------------------------------------------------------
const int PIN_RELE = 7;

// Confirmado con multímetro en el hardware real: este módulo de relé activa
// con el pin en HIGH (no en LOW, que es lo más común en otros módulos).
const bool RELE_ACTIVO_EN_BAJO = false;

const unsigned long PULSO_RELE_MS = 5000;

String comandoPendiente = "";
bool releActivo = false;
unsigned long releApagarEnMs = 0;

void setRele(bool activar)
{
    bool nivelAlto = RELE_ACTIVO_EN_BAJO ? !activar : activar;
    digitalWrite(PIN_RELE, nivelAlto ? HIGH : LOW);
}


// =============================================================================
// LECTOR WIEGAND (pines 2 y 3) — manda "TAG:<id>"
// Cada pulso de bajada en D0 es un 0, y en D1 es un 1.
// =============================================================================
const int PIN_D0 = 2;
const int PIN_D1 = 3;

const unsigned long TIMEOUT_TRAMA_MS = 25;

volatile uint64_t wiegandBuffer = 0;
volatile uint8_t wiegandBits = 0;
volatile unsigned long wiegandUltimoBitMs = 0;
volatile unsigned long diagPulsosD0 = 0;   // [diag] cuenta pulsos que llegan
volatile unsigned long diagPulsosD1 = 0;   // [diag]

void isrD0()
{
    wiegandBuffer <<= 1;
    wiegandBits++;
    wiegandUltimoBitMs = millis();
    diagPulsosD0++;
}

void isrD1()
{
    wiegandBuffer = (wiegandBuffer << 1) | 1ULL;
    wiegandBits++;
    wiegandUltimoBitMs = millis();
    diagPulsosD1++;
}

void procesarTramaWiegand(uint64_t buffer, uint8_t bits)
{
    uint32_t tagId;

    if (bits == 26)
    {
        // 26 bits: 1 paridad + 24 datos (facility+card) + 1 paridad
        tagId = (uint32_t)((buffer >> 1) & 0xFFFFFFUL);
    }
    else if (bits == 34)
    {
        // 34 bits: 1 paridad + 32 datos (facility+card) + 1 paridad
        tagId = (uint32_t)((buffer >> 1) & 0xFFFFFFFFUL);
    }
    else
    {
        return; // longitud inesperada: se descarta como ruido, no se envía nada
    }

    Serial.print("TAG:");
    Serial.println(tagId);
}

void wiegandSetup()
{
    pinMode(PIN_D0, INPUT_PULLUP);
    pinMode(PIN_D1, INPUT_PULLUP);
    attachInterrupt(digitalPinToInterrupt(PIN_D0), isrD0, FALLING);
    attachInterrupt(digitalPinToInterrupt(PIN_D1), isrD1, FALLING);
}

void wiegandLoop()
{
    noInterrupts();
    uint64_t buffer = wiegandBuffer;
    uint8_t bits = wiegandBits;
    unsigned long ultimoBit = wiegandUltimoBitMs;
    interrupts();

    if (bits > 0 && (millis() - ultimoBit) > TIMEOUT_TRAMA_MS)
    {
        procesarTramaWiegand(buffer, bits);
        noInterrupts();
        wiegandBuffer = 0;
        wiegandBits = 0;
        interrupts();
    }
}


// =============================================================================
// LECTOR SERIE (pin 5) — manda "TAG2:<id>"
// Manda el ID como texto por un solo cable (9600 baudios). Trama:
// 0x02 + 10 caracteres hex + 0x0D 0x0A + 0x03.
// Se lee con interrupción por cambio de pin (PCINT2, pin 5 = PCINT21) y se
// decodifica midiendo los tiempos entre cambios.
// =============================================================================
const int PIN_SERIE = 5;

const unsigned long BIT_US = 104;              // 9600 baudios
const unsigned long FIN_TRAMA_US = 5000;       // 5 ms sin cambios = terminó la trama
const unsigned long BLOQUEO_SERIE_MS = 1500;   // ignora relecturas del mismo llavero
const int MAX_CAMBIOS = 150;

volatile unsigned long serieTiempos[MAX_CAMBIOS];
volatile int serieCambios = 0;
volatile unsigned long serieUltimoCambio = 0;
volatile unsigned long diagCambiosSerie = 0;   // [diag] cuenta todos los cambios del pin 5

byte serieBits[176];
unsigned long serieBloqueadaHasta = 0;

// Rutina del grupo de pines 0 a 7. Solo el pin 5 está habilitado en PCMSK2,
// así que solo ella dispara esta rutina.
ISR(PCINT2_vect)
{
    unsigned long ahora = micros();
    serieUltimoCambio = ahora;
    diagCambiosSerie++;
    if (serieCambios < MAX_CAMBIOS) serieTiempos[serieCambios++] = ahora;
}

// Reconstruye los bits a partir de los tiempos entre cambios y arma los bytes
// (8N1, bit menos significativo primero). Devuelve true si la trama es válida.
bool decodificarSerie(int cant, unsigned long &id)
{
    int nb = 0;
    byte nivel = 0;   // el primer tramo es el bit de inicio (nivel bajo)

    for (int i = 1; i < cant && nb < 160; i++)
    {
        unsigned long dur = serieTiempos[i] - serieTiempos[i - 1];
        int k = (dur + BIT_US / 2) / BIT_US;
        for (int j = 0; j < k && nb < 160; j++) serieBits[nb++] = nivel;
        nivel = !nivel;
    }
    for (int j = 0; j < 12; j++) serieBits[nb++] = 1;   // la línea vuelve a alto al final

    char dato[11];
    int nd = 0;
    bool dentro = false;
    int pos = 0;

    while (pos + 10 <= nb)
    {
        if (serieBits[pos] == 0 && serieBits[pos + 9] == 1)
        {
            byte v = 0;
            for (int b = 0; b < 8; b++)
            {
                if (serieBits[pos + 1 + b]) v |= (1 << b);
            }
            pos += 10;

            if (v == 0x02)
            {
                nd = 0;
                dentro = true;
            }
            else if (v == 0x03)
            {
                if (!dentro || nd != 10) return false;

                for (int i = 0; i < 10; i++)
                {
                    if (!isxdigit(dato[i])) return false;
                }

                dato[10] = 0;
                char hex[7];
                memcpy(hex, dato + 4, 6);   // últimos 6 dígitos = ID del tag
                hex[6] = 0;
                id = strtoul(hex, NULL, 16);
                return true;
            }
            else if (dentro && v != 0x0D && v != 0x0A && nd < 10)
            {
                dato[nd++] = (char)v;
            }
        }
        else
        {
            pos++;
        }
    }

    return false;
}

void serieSetup()
{
    pinMode(PIN_SERIE, INPUT_PULLUP);
    PCICR  |= (1 << PCIE2);      // enciende el grupo de pines 0 a 7
    PCMSK2 |= (1 << PCINT21);    // habilita solo el pin 5 dentro del grupo
}

void serieLoop()
{
    noInterrupts();
    int cant = serieCambios;
    unsigned long u = serieUltimoCambio;
    interrupts();

    if (cant > 0 && (micros() - u) > FIN_TRAMA_US)
    {
        unsigned long id;
        if (cant >= 20 && millis() >= serieBloqueadaHasta && decodificarSerie(cant, id))
        {
            Serial.print("TAG2:");
            Serial.println(id);
            serieBloqueadaHasta = millis() + BLOQUEO_SERIE_MS;
        }

        noInterrupts();
        serieCambios = 0;
        interrupts();
    }
}


// =============================================================================
// Setup y loop principales
// =============================================================================
void setup()
{
    Serial.begin(9600);

    pinMode(PIN_RELE, OUTPUT);
    setRele(false);

    wiegandSetup();
    serieSetup();
}

void loop()
{
    wiegandLoop();
    serieLoop();

    // [diag] Cada 2 segundos muestra el estado de los pines y cuántos cambios llegaron.
    // Si "pin5" nunca cambia al pasar el llavero, el problema es el cableado o el lector.
    static unsigned long ultimoDiag = 0;
    if (millis() - ultimoDiag > 2000)
    {
        ultimoDiag = millis();
        noInterrupts();
        unsigned long d0 = diagPulsosD0, d1 = diagPulsosD1, ds = diagCambiosSerie;
        interrupts();
        Serial.print("[diag] pin2=");
        Serial.print(digitalRead(PIN_D0));
        Serial.print(" pin3=");
        Serial.print(digitalRead(PIN_D1));
        Serial.print(" pin5=");
        Serial.print(digitalRead(PIN_SERIE));
        Serial.print(" | pulsos D0=");
        Serial.print(d0);
        Serial.print(" D1=");
        Serial.print(d1);
        Serial.print(" | cambios pin5=");
        Serial.println(ds);
    }

    // Comandos desde la app.
    while (Serial.available() > 0)
    {
        char c = (char)Serial.read();
        if (c == '\n')
        {
            comandoPendiente.trim();
            if (comandoPendiente == "OPEN")
            {
                setRele(true);
                releActivo = true;
                releApagarEnMs = millis() + PULSO_RELE_MS;
            }
            // "DENY" no requiere ninguna acción: el relé ya está desactivado.
            comandoPendiente = "";
        }
        else if (c != '\r')
        {
            comandoPendiente += c;
        }
    }

    // Apagar el relé cuando termina el pulso, sin bloquear el resto.
    if (releActivo && millis() >= releApagarEnMs)
    {
        setRele(false);
        releActivo = false;
    }
}
