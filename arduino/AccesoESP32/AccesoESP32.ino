// =====================================================================
// AppGym - Teclado de acceso con ESP32
// =====================================================================
//
// El socio tipea su DNI en el teclado matricial y aprieta # para enviarlo.
// Mientras tipea, el número aparece en la pantalla de acceso de la PC.
// El ESP32 le pregunta a la app de la PC (por Wi-Fi) si puede pasar y, si la
// respuesta es OPEN, activa el relé que abre la cerradura.
//
//   #  -> enviar el DNI
//   *  -> borrar lo tipeado
//   A-D (teclado 4x4) -> se ignoran
//
// Si no se toca ninguna tecla durante 10 segundos, lo tipeado se borra solo.
// Si la PC no responde, la puerta NO se abre.
//
// LED de la placa (GPIO 2):
//   parpadeo corto        tecla registrada
//   encendido fijo        puerta abierta
//   3 parpadeos rápidos   acceso denegado
//   5 parpadeos rápidos   no hay conexión con la PC o el Wi-Fi
//
// Librería necesaria (Arduino IDE -> Gestor de librerías):
//   "Keypad" de Mark Stanley y Alexander Brevig
// Placa: "ESP32 Dev Module" (paquete esp32 de Espressif).
// =====================================================================

#include <WiFi.h>
#include <HTTPClient.h>
#include <Keypad.h>

// ---------------------------------------------------------------------
// CONFIGURACIÓN: completar con los datos de la pantalla Sistema de la app
// ---------------------------------------------------------------------
const char* WIFI_NOMBRE     = "NOMBRE_DEL_WIFI";
const char* WIFI_CLAVE      = "CLAVE_DEL_WIFI";
const char* PC_IP           = "192.168.0.10";   // "Dirección de esta PC" (sin el :puerto)
const int   PC_PUERTO       = 8080;             // "Puerto"
const char* CLAVE_TECLADO   = "CLAVE_DE_LA_APP"; // "Clave del teclado"

// ---------------------------------------------------------------------
// HARDWARE
// ---------------------------------------------------------------------
const int  PIN_RELE              = 23;
const bool RELE_ACTIVO_EN_BAJO   = true;   // la mayoría de los módulos de relé se activan con LOW
const unsigned long TIEMPO_APERTURA_MS = 3000;  // cuánto tiempo queda abierta la cerradura

const int  PIN_LED               = 2;      // LED de la placa

// Teclado: dejar en 3 para un 4x3, o cambiar a 4 para un 4x4.
#define COLUMNAS 3

const byte FILAS = 4;
#if COLUMNAS == 4
char teclas[FILAS][4] = {
  {'1', '2', '3', 'A'},
  {'4', '5', '6', 'B'},
  {'7', '8', '9', 'C'},
  {'*', '0', '#', 'D'}
};
byte pinesColumnas[4] = {27, 14, 13, 21};
#else
char teclas[FILAS][3] = {
  {'1', '2', '3'},
  {'4', '5', '6'},
  {'7', '8', '9'},
  {'*', '0', '#'}
};
byte pinesColumnas[3] = {27, 14, 13};
#endif
byte pinesFilas[FILAS] = {32, 33, 25, 26};

Keypad teclado = Keypad(makeKeymap(teclas), pinesFilas, pinesColumnas, FILAS, COLUMNAS);

// ---------------------------------------------------------------------
const int  LARGO_MINIMO_DNI = 6;
const int  LARGO_MAXIMO_DNI = 10;
const unsigned long BORRAR_TRAS_MS   = 10000;  // inactividad que borra lo tipeado
const unsigned long PING_CADA_MS     = 10000;  // aviso periódico a la app ("estoy conectado")
const unsigned long TIEMPO_ESPERA_MS = 4000;   // espera máxima de respuesta de la PC

String dni = "";
unsigned long ultimaTecla = 0;
unsigned long ultimoPing = 0;

// ---------------------------------------------------------------------
// Envío de lo tipeado a la pantalla de acceso, en segundo plano.
// Corre en otra tarea (núcleo 0) para que el teclado nunca se frene esperando
// a la red: si se tipea rápido, se manda solo el último estado.
// ---------------------------------------------------------------------
portMUX_TYPE muxTecleo = portMUX_INITIALIZER_UNLOCKED;
char tecleoPendiente[LARGO_MAXIMO_DNI + 1] = "";
volatile bool hayTecleoPendiente = false;

void avisarTecleo(const String& texto) {
  portENTER_CRITICAL(&muxTecleo);
  strncpy(tecleoPendiente, texto.c_str(), LARGO_MAXIMO_DNI);
  tecleoPendiente[LARGO_MAXIMO_DNI] = '\0';
  hayTecleoPendiente = true;
  portEXIT_CRITICAL(&muxTecleo);
}

void descartarTecleoPendiente() {
  portENTER_CRITICAL(&muxTecleo);
  hayTecleoPendiente = false;
  portEXIT_CRITICAL(&muxTecleo);
}

void tareaTecleo(void* parametro) {
  for (;;) {
    if (hayTecleoPendiente && WiFi.status() == WL_CONNECTED) {
      char copia[LARGO_MAXIMO_DNI + 1];
      portENTER_CRITICAL(&muxTecleo);
      strcpy(copia, tecleoPendiente);
      hayTecleoPendiente = false;
      portEXIT_CRITICAL(&muxTecleo);

      HTTPClient http;
      http.begin(String("http://") + PC_IP + ":" + PC_PUERTO + "/tecla?dni=" + copia + "&clave=" + CLAVE_TECLADO);
      http.setConnectTimeout(800);
      http.setTimeout(800);
      http.GET();
      http.end();
    }
    vTaskDelay(pdMS_TO_TICKS(20));
  }
}

// ---------------------------------------------------------------------
void setRele(bool abierto) {
  bool nivel = abierto ? !RELE_ACTIVO_EN_BAJO : RELE_ACTIVO_EN_BAJO;
  digitalWrite(PIN_RELE, nivel ? HIGH : LOW);
}

void parpadear(int veces, int ms) {
  for (int i = 0; i < veces; i++) {
    digitalWrite(PIN_LED, HIGH);
    delay(ms);
    digitalWrite(PIN_LED, LOW);
    delay(ms);
  }
}

bool conectarWifi() {
  if (WiFi.status() == WL_CONNECTED) return true;

  // No reintentar en cada vuelta del loop: bloquearía el teclado.
  static unsigned long ultimoIntento = 0;
  if (ultimoIntento != 0 && millis() - ultimoIntento < 15000) return false;
  ultimoIntento = millis();

  Serial.printf("Conectando a %s", WIFI_NOMBRE);
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_NOMBRE, WIFI_CLAVE);
  for (int i = 0; i < 40 && WiFi.status() != WL_CONNECTED; i++) {
    delay(250);
    Serial.print(".");
  }
  Serial.println();

  if (WiFi.status() == WL_CONNECTED) {
    Serial.print("Wi-Fi conectado. IP del ESP32: ");
    Serial.println(WiFi.localIP());
    return true;
  }
  Serial.println("No se pudo conectar al Wi-Fi.");
  return false;
}

// Hace un GET a la app. Devuelve el código HTTP (o negativo si falló) y la
// primera línea de la respuesta en "primeraLinea".
int pedir(const String& ruta, String& primeraLinea, unsigned long espera) {
  primeraLinea = "";
  if (!conectarWifi()) return -1;

  HTTPClient http;
  String url = String("http://") + PC_IP + ":" + PC_PUERTO + ruta;
  http.begin(url);
  http.setConnectTimeout(espera);
  http.setTimeout(espera);
  int codigo = http.GET();
  if (codigo > 0) {
    String cuerpo = http.getString();
    int salto = cuerpo.indexOf('\n');
    primeraLinea = salto >= 0 ? cuerpo.substring(0, salto) : cuerpo;
    primeraLinea.trim();
  }
  http.end();
  return codigo;
}

void enviarDni() {
  Serial.printf("Enviando DNI %s\n", dni.c_str());

  String respuesta;
  int codigo = pedir("/acceso?dni=" + dni + "&clave=" + CLAVE_TECLADO, respuesta, TIEMPO_ESPERA_MS);

  if (codigo == 200 && respuesta == "OPEN") {
    Serial.println("Acceso concedido: abriendo.");
    digitalWrite(PIN_LED, HIGH);
    setRele(true);
    delay(TIEMPO_APERTURA_MS);
    setRele(false);
    digitalWrite(PIN_LED, LOW);
  } else if (codigo == 200 || codigo == 403) {
    // 403 = la clave del teclado no coincide con la de la app
    Serial.printf("Acceso denegado (HTTP %d, %s)\n", codigo, respuesta.c_str());
    parpadear(3, 120);
  } else {
    Serial.printf("Sin respuesta de la PC (codigo %d). La puerta queda cerrada.\n", codigo);
    parpadear(5, 80);
  }

  ultimoPing = millis();  // el pedido ya cuenta como "estoy conectado"
}

// ---------------------------------------------------------------------
void setup() {
  Serial.begin(115200);

  pinMode(PIN_RELE, OUTPUT);
  setRele(false);  // la cerradura arranca cerrada

  pinMode(PIN_LED, OUTPUT);
  digitalWrite(PIN_LED, LOW);

  teclado.setDebounceTime(30);
  conectarWifi();

  // El loop() corre en el núcleo 1; el envío de teclas va en el 0.
  xTaskCreatePinnedToCore(tareaTecleo, "tecleo", 6144, NULL, 1, NULL, 0);
}

void loop() {
  char tecla = teclado.getKey();

  if (tecla) {
    ultimaTecla = millis();

    if (tecla >= '0' && tecla <= '9') {
      if (dni.length() < LARGO_MAXIMO_DNI) {
        dni += tecla;
        avisarTecleo(dni);
        parpadear(1, 30);
      }
    } else if (tecla == '*') {
      dni = "";
      avisarTecleo(dni);
      parpadear(2, 30);
    } else if (tecla == '#') {
      if (dni.length() >= LARGO_MINIMO_DNI) {
        // La pantalla pasa directo al cartel de concedido/denegado.
        descartarTecleoPendiente();
        enviarDni();
      } else {
        avisarTecleo("");
        parpadear(3, 120);  // DNI demasiado corto
      }
      dni = "";
    }
    // A, B, C, D: sin uso
  }

  // Borrar lo tipeado si se dejó a medias.
  if (dni.length() > 0 && millis() - ultimaTecla > BORRAR_TRAS_MS) {
    dni = "";
    avisarTecleo(dni);
  }

  // Aviso periódico para que la app muestre el teclado como conectado.
  if (millis() - ultimoPing > PING_CADA_MS && dni.length() == 0) {
    ultimoPing = millis();
    String respuesta;
    // Espera corta: si la PC está apagada, no queremos bloquear el teclado.
    int codigo = pedir(String("/ping?clave=") + CLAVE_TECLADO, respuesta, 800);
    if (codigo != 200) {
      Serial.printf("Ping sin respuesta (codigo %d)\n", codigo);
    }
  }
}
