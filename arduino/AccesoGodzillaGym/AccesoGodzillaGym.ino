// Control de acceso Godzilla Gym: lector RFID 125kHz Wiegand 26/34-bit + relé de puerta.
//
// Cableado:
//   Lector D0  -> Arduino pin 2 (INT0)
//   Lector D1  -> Arduino pin 3 (INT1)
//   Lector GND -> GND común con el Arduino
//   Lector +12V -> fuente aparte de 12V (NO desde el Arduino)
//   Relé señal -> Arduino pin 7
//   Relé alimentación -> según el módulo (5V desde Arduino o fuente aparte)
//
// Protocolo por USB Serial (9600 baud):
//   Arduino -> PC: "TAG:<numero>"   al leer un tag
//   PC -> Arduino: "OPEN"           abre el relé ~3s
//                  "DENY"           no hace nada (la puerta ya está cerrada)
//
// Regla de seguridad: ante cualquier duda (trama Wiegand inválida, sin
// respuesta de la PC) el relé se queda desactivado. Nunca abre "por defecto".

#include <stdint.h>

const int PIN_D0 = 2;
const int PIN_D1 = 3;
const int PIN_RELE = 7;

// Confirmado con multímetro en el hardware real: este módulo de relé activa
// con el pin en HIGH (no en LOW, que es lo más común en otros módulos).
const bool RELE_ACTIVO_EN_BAJO = false;

const unsigned long PULSO_RELE_MS = 5000;
const unsigned long TIMEOUT_TRAMA_MS = 25;

volatile uint64_t wiegandBuffer = 0;
volatile uint8_t wiegandBits = 0;
volatile unsigned long wiegandUltimoBitMs = 0;

String comandoPendiente = "";
bool releActivo = false;
unsigned long releApagarEnMs = 0;

void isrD0()
{
    wiegandBuffer <<= 1;
    wiegandBits++;
    wiegandUltimoBitMs = millis();
}

void isrD1()
{
    wiegandBuffer = (wiegandBuffer << 1) | 1ULL;
    wiegandBits++;
    wiegandUltimoBitMs = millis();
}

void setRele(bool activar)
{
    bool nivelAlto = RELE_ACTIVO_EN_BAJO ? !activar : activar;
    digitalWrite(PIN_RELE, nivelAlto ? HIGH : LOW);
}

void setup()
{
    Serial.begin(9600);

    pinMode(PIN_D0, INPUT_PULLUP);
    pinMode(PIN_D1, INPUT_PULLUP);
    pinMode(PIN_RELE, OUTPUT);
    setRele(false);

    attachInterrupt(digitalPinToInterrupt(PIN_D0), isrD0, FALLING);
    attachInterrupt(digitalPinToInterrupt(PIN_D1), isrD1, FALLING);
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

void loop()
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

    if (releActivo && millis() >= releApagarEnMs)
    {
        setRele(false);
        releActivo = false;
    }
}
