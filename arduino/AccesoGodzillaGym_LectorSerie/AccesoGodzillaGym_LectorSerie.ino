// Diagnóstico del lector SERIE (125 kHz, 9600 baudios).
//
// Muestra TODO lo que llega por el pin de datos, aunque no sea una trama válida:
//   - cuántos cambios de señal llegaron en cada ráfaga
//   - los primeros tiempos entre cambios (en microsegundos)
//   - los bytes que se logran decodificar, en hexadecimal
//   - el tag, solo si la trama es válida
//
// Conexión:
//   TX del lector -> pin 2
//   GND del lector -> GND del Arduino
//   Alimentación del lector: 5 V (o lo que indique su etiqueta)

#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#include <ctype.h>

const int PIN_DATOS = 2;                       // pin 2 = PCINT18 (grupo PCINT2)

const unsigned long BIT_US = 104;              // 9600 baudios
const unsigned long FIN_TRAMA_US = 5000;       // 5 ms sin cambios = terminó la ráfaga
const int MAX_CAMBIOS = 150;

volatile unsigned long tiempos[MAX_CAMBIOS];
volatile int cambios = 0;
volatile unsigned long ultimoCambio = 0;
volatile unsigned long totalCambios = 0;       // cuenta todo desde que arranca

byte bitsTrama[176];

// Rutina del grupo de pines 0 a 7. Solo el pin 2 está habilitado en PCMSK2.
ISR(PCINT2_vect)
{
    unsigned long ahora = micros();
    ultimoCambio = ahora;
    totalCambios++;
    if (cambios < MAX_CAMBIOS) tiempos[cambios++] = ahora;
}

// Convierte los tiempos entre cambios en bits (sin validar nada).
int armarBits(int cant)
{
    int nb = 0;
    byte nivel = 0;

    for (int i = 1; i < cant && nb < 160; i++)
    {
        unsigned long dur = tiempos[i] - tiempos[i - 1];
        int k = (dur + BIT_US / 2) / BIT_US;
        for (int j = 0; j < k && nb < 160; j++) bitsTrama[nb++] = nivel;
        nivel = !nivel;
    }
    for (int j = 0; j < 12; j++) bitsTrama[nb++] = 1;
    return nb;
}

// Muestra cada byte que se logra armar (inicio 0, 8 bits, stop 1), sin validar.
void mostrarBytes(int nb)
{
    Serial.print("   bytes (hex): ");
    int pos = 0;
    while (pos + 10 <= nb)
    {
        if (bitsTrama[pos] == 0 && bitsTrama[pos + 9] == 1)
        {
            byte v = 0;
            for (int b = 0; b < 8; b++)
            {
                if (bitsTrama[pos + 1 + b]) v |= (1 << b);
            }
            if (v < 0x10) Serial.print('0');
            Serial.print(v, HEX);
            Serial.print(' ');
            pos += 10;
        }
        else
        {
            pos++;
        }
    }
    Serial.println();
}

// Intenta armar un tag válido (02 + 10 hex + 03). Devuelve true si lo logra.
bool decodificarTag(int nb, unsigned long &id)
{
    char dato[11];
    int nd = 0;
    bool dentro = false;
    int pos = 0;

    while (pos + 10 <= nb)
    {
        if (bitsTrama[pos] == 0 && bitsTrama[pos + 9] == 1)
        {
            byte v = 0;
            for (int b = 0; b < 8; b++)
            {
                if (bitsTrama[pos + 1 + b]) v |= (1 << b);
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
                memcpy(hex, dato + 4, 6);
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

void setup()
{
    Serial.begin(9600);
    pinMode(PIN_DATOS, INPUT_PULLUP);

    PCICR  |= (1 << PCIE2);      // enciende el grupo de pines 0 a 7
    PCMSK2 |= (1 << PCINT18);    // habilita solo el pin 2 dentro del grupo

    Serial.println("Diagnostico lector serie listo. Pasa un tag...");
}

void loop()
{
    noInterrupts();
    int cant = cambios;
    unsigned long u = ultimoCambio;
    interrupts();

    if (cant > 0 && (micros() - u) > FIN_TRAMA_US)
    {
        Serial.print("Rafaga: ");
        Serial.print(cant);
        Serial.println(" cambios");

        Serial.print("   tiempos (us): ");
        for (int i = 1; i < cant && i <= 12; i++)
        {
            Serial.print(tiempos[i] - tiempos[i - 1]);
            Serial.print(' ');
        }
        Serial.println();

        int nb = armarBits(cant);
        mostrarBytes(nb);

        unsigned long id;
        if (decodificarTag(nb, id))
        {
            Serial.print("TAG2 valido: ");
            Serial.println(id);
        }

        noInterrupts();
        cambios = 0;
        interrupts();
    }
}
