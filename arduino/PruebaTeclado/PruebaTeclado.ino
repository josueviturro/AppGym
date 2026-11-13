// =====================================================================
// AppGym - Prueba del teclado matricial 4x4
// =====================================================================
//
// Muestra en el Monitor serie (115200) cada tecla que se aprieta y el
// número que se va armando. Sirve para comprobar el teclado y los cables
// antes de cargar el programa de acceso (AccesoESP32).
//
// Usa los mismos pines que AccesoESP32, así el cableado queda definitivo.
//
// Librería: "Keypad" de Mark Stanley y Alexander Brevig.
// Placa: "ESP32 Dev Module".
// =====================================================================

#include <Keypad.h>

const byte FILAS = 4;
const byte COLUMNAS = 4;

char teclas[FILAS][COLUMNAS] = {
  {'1', '2', '3', 'A'},
  {'4', '5', '6', 'B'},
  {'7', '8', '9', 'C'},
  {'*', '0', '#', 'D'}
};

// Cables del teclado, de izquierda a derecha mirándolo de frente:
//   1  2  3  4  |  5  6  7  8
//   filas       |  columnas
// Fila 1 en GPIO 21: GPIO 34, 35, 36 y 39 no sirven para el teclado (son solo
// de entrada y no tienen resistencia interna: marcan teclas fantasma).
byte pinesFilas[FILAS] = {21, 32, 33, 25};
byte pinesColumnas[COLUMNAS] = {26, 27, 14, 13};

Keypad teclado = Keypad(makeKeymap(teclas), pinesFilas, pinesColumnas, FILAS, COLUMNAS);

const int PIN_LED = 2;
String numero = "";

void setup() {
  Serial.begin(115200);
  pinMode(PIN_LED, OUTPUT);
  teclado.setDebounceTime(30);

  delay(500);
  Serial.println();
  Serial.println("=== Prueba del teclado 4x4 ===");
  Serial.println("Apreta las teclas. # muestra el numero completo, * lo borra.");
}

void loop() {
  char tecla = teclado.getKey();
  if (!tecla) return;

  digitalWrite(PIN_LED, HIGH);
  delay(40);
  digitalWrite(PIN_LED, LOW);

  Serial.print("Tecla: ");
  Serial.print(tecla);

  if (tecla >= '0' && tecla <= '9') {
    numero += tecla;
    Serial.print("   -> numero: ");
    Serial.println(numero);
  } else if (tecla == '*') {
    numero = "";
    Serial.println("   -> borrado");
  } else if (tecla == '#') {
    Serial.print("   -> ENVIAR: ");
    Serial.println(numero.length() > 0 ? numero : "(vacio)");
    numero = "";
  } else {
    Serial.println("   (letra, el sistema de acceso la ignora)");
  }
}
