#include <stdint.h>

// =============================================================================
// Control de acceso Godzilla Gym
//
//   - LECTOR WIEGAND (pines 2 y 3): manda "TAG:<id>" hacia la app.
//
// El relé de la puerta (pin 7) lo maneja la app con "OPEN" / "DENY".
// =============================================================================


// -----------------------------------------------------------------------------
// Relé de la puerta
// -----------------------------------------------------------------------------
const int PIN_RELE = 7;

// Confirmado con multímetro en el hardware real: este módulo de relé activa
// con el pin en HIGH (no en LOW, que es lo más común en otros módulos).
const bool RELE_ACTIVO_EN_BAJO = false;

const unsigned long PULSO_RELE_MS = 4000;

String comandoPendiente = "";
bool releActivo = true;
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
// Setup y loop principales
// =============================================================================
void setup()
{
    Serial.begin(9600);

    pinMode(PIN_RELE, OUTPUT);
    setRele(false);

    wiegandSetup();
}

void loop()
{
    wiegandLoop();

    // [diag] Cada 2 segundos muestra el estado de los pines y cuántos pulsos llegaron.
    static unsigned long ultimoDiag = 0;
    if (millis() - ultimoDiag > 2000)
    {
        ultimoDiag = millis();
        noInterrupts();
        unsigned long d0 = diagPulsosD0, d1 = diagPulsosD1;
        interrupts();
        Serial.print("[diag] pin2=");
        Serial.print(digitalRead(PIN_D0));
        Serial.print(" pin3=");
        Serial.print(digitalRead(PIN_D1));
        Serial.print(" | pulsos D0=");
        Serial.print(d0);
        Serial.print(" D1=");
        Serial.println(d1);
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
