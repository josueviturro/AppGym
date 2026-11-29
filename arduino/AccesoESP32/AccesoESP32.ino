// =====================================================================
// AppGym - Teclado de acceso con ESP32
// =====================================================================
//
// El socio tipea su DNI en el teclado matricial y aprieta # para enviarlo.
// Mientras tipea, el número aparece en la pantalla de acceso de la PC.
// El ESP32 le pregunta a la app de la PC si puede pasar y, si la respuesta
// es OPEN, activa el relé que abre la cerradura.
//
// La conexión con la PC puede ser por cable USB o por Wi-Fi. NO se configura
// acá: la app la manda por el cable USB al programar la placa (Sistema →
// Teclado de acceso) y el ESP32 la guarda en su memoria interna. Sin
// configuración, arranca en modo USB.
//
//   #  -> enviar el DNI
//   B  -> borrar el último número
//   A  -> borrar todo (el * también)
//   C, D -> sin uso por ahora
//
// Si no se toca ninguna tecla durante 10 segundos, lo tipeado se borra solo.
// Si la PC no responde, la puerta NO se abre.
//
// LED de la placa (GPIO 2):
//   parpadeo corto        tecla registrada
//   encendido fijo        puerta abierta
//   3 parpadeos rápidos   acceso denegado
//   5 parpadeos rápidos   no hay conexión con la PC
//
// Mensajes por el cable USB (115200 baudios, una línea por mensaje):
//   ESP32 -> PC:  TECLA:<lo tipeado>   DNI:<dni>   PING   CONFIG_OK   CONFIG_ERROR
//                 "# ..." = informativo (la app lo ignora)
//   PC -> ESP32:  OPEN   DENY    (respuesta a un DNI:)
//                 ABRIR          (abrir sin tipear acá: el DNI se ingresó en el
//                                 teclado numérico de la PC y la app ya lo validó)
//                 CONFIG:usb
//                 CONFIG:wifi<TAB>red<TAB>clave red<TAB>ip pc<TAB>puerto<TAB>clave teclado
//
// No necesita librerías extra (el teclado se lee con código propio).
// Placa: "ESP32 Dev Module" (paquete esp32 de Espressif).
// =====================================================================

#include <Preferences.h>
#include <WiFi.h>
#include <HTTPClient.h>

// ---------------------------------------------------------------------
// HARDWARE
// ---------------------------------------------------------------------
const int  PIN_RELE              = 23;
const bool RELE_ACTIVO_EN_BAJO   = true;   // la mayoría de los módulos de relé se activan con LOW
// Cerradura magnética: traba mientras tiene corriente. El relé queda activado
// todo el tiempo (cerradura en NO) y se suelta al dar acceso para cortarle la
// corriente. Si el ESP32 se queda sin alimentación, la puerta queda libre.
// false = cerradura común (eléctrica): el relé se activa solo para abrir.
const bool CERRADURA_MAGNETICA   = true;
const unsigned long TIEMPO_APERTURA_MS = 3000;  // cuánto tiempo queda abierta la cerradura

const int  PIN_LED               = 2;      // LED de la placa

// Teclado: 4 para un 4x4 (con A B C D), o 3 para un 4x3.
#define COLUMNAS 4

const byte FILAS = 4;
#if COLUMNAS == 4
char teclas[FILAS][4] = {
  {'1', '2', '3', 'A'},
  {'4', '5', '6', 'B'},
  {'7', '8', '9', 'C'},
  {'*', '0', '#', 'D'}
};
byte pinesColumnas[4] = {26, 27, 14, 13};
#else
char teclas[FILAS][3] = {
  {'1', '2', '3'},
  {'4', '5', '6'},
  {'7', '8', '9'},
  {'*', '0', '#'}
};
byte pinesColumnas[3] = {26, 27, 14};
#endif
// Fila 1 en GPIO 21: GPIO 34, 35, 36 y 39 no sirven para el teclado (son solo
// de entrada y no tienen resistencia interna: marcan teclas fantasma).
byte pinesFilas[FILAS] = {21, 32, 33, 25};

// Lectura del teclado (propia, sin la librería Keypad).
// La librería Keypad leía las filas en el mismo instante en que activaba la
// columna y aceptaba una tecla con UNA sola lectura: con cables largos, al
// apretar una tecla el cable de la fila vecina recibe un "pico" y a veces se
// leía la tecla de arriba (apretar 6 marcaba 3). Acá:
//   - se espera a que la señal se asiente antes de leer,
//   - la tecla tiene que leerse igual varias veces seguidas,
//   - si aparecen dos teclas a la vez, esa lectura no cuenta.
const unsigned long ESCANEO_CADA_MS  = 5;   // cada cuánto se lee el teclado
const byte          LECTURAS_IGUALES = 5;   // 5 x 5 ms = 25 ms firme para aceptar
const unsigned int  ASENTAR_US       = 40;  // espera tras activar cada columna
const char          VARIAS_TECLAS    = '?';

// Lee la matriz una vez: devuelve la tecla apretada, 0 si no hay ninguna o
// VARIAS_TECLAS si hay más de una.
char escanearMatriz() {
  char encontrada = 0;
  byte cuantas = 0;
  for (byte c = 0; c < COLUMNAS; c++) {
    pinMode(pinesColumnas[c], OUTPUT);
    digitalWrite(pinesColumnas[c], LOW);
    delayMicroseconds(ASENTAR_US);
    for (byte f = 0; f < FILAS; f++) {
      if (digitalRead(pinesFilas[f]) == LOW) {
        encontrada = teclas[f][c];
        cuantas++;
      }
    }
    // Columna en reposo: entrada con resistencia (no queda "al aire").
    digitalWrite(pinesColumnas[c], HIGH);
    pinMode(pinesColumnas[c], INPUT_PULLUP);
  }
  return cuantas > 1 ? VARIAS_TECLAS : encontrada;
}

char teclaCandidata = 0;   // lo último leído
byte vecesIgual = 0;       // cuántas lecturas seguidas dio lo mismo
char teclaFirme = 0;       // la tecla aceptada (0 = ninguna apretada)
unsigned long ultimoEscaneo = 0;

// Devuelve una tecla recién apretada (una sola vez por pulsación) o 0.
char leerTeclado() {
  if (millis() - ultimoEscaneo < ESCANEO_CADA_MS) return 0;
  ultimoEscaneo = millis();

  char leida = escanearMatriz();
  if (leida == teclaCandidata) {
    if (vecesIgual < 255) vecesIgual++;
  } else {
    teclaCandidata = leida;
    vecesIgual = 1;
  }
  if (vecesIgual != LECTURAS_IGUALES) return 0;  // todavía no está firme (o ya se procesó)

  if (leida == 0) {             // se soltó
    teclaFirme = 0;
    return 0;
  }
  if (leida == VARIAS_TECLAS) { // dos teclas a la vez: no se adivina
    Serial.println("# varias teclas a la vez (ignorado)");
    return 0;
  }
  if (leida != teclaFirme) {
    teclaFirme = leida;
    return leida;
  }
  return 0;
}

void iniciarTeclado() {
  for (byte f = 0; f < FILAS; f++) pinMode(pinesFilas[f], INPUT_PULLUP);
  for (byte c = 0; c < COLUMNAS; c++) pinMode(pinesColumnas[c], INPUT_PULLUP);
}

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
// Configuración guardada en la memoria interna (la manda la app)
// ---------------------------------------------------------------------
Preferences memoria;
bool modoWifi = false;
String wifiNombre, wifiClave, pcIp, claveTeclado;
int pcPuerto = 8080;

void cargarConfiguracion() {
  memoria.begin("appgym", true);
  modoWifi     = memoria.getBool("wifi", false);
  wifiNombre   = memoria.getString("red", "");
  wifiClave    = memoria.getString("redclave", "");
  pcIp         = memoria.getString("ip", "");
  pcPuerto     = memoria.getInt("puerto", 8080);
  claveTeclado = memoria.getString("clave", "");
  memoria.end();

  // Wi-Fi sin datos completos: se vuelve a USB para no quedar incomunicado.
  if (modoWifi && (wifiNombre.length() == 0 || pcIp.length() == 0)) modoWifi = false;
}

// Separa "a<TAB>b<TAB>c" en partes.
int separar(const String& texto, String partes[], int maximo) {
  int cantidad = 0, desde = 0;
  while (cantidad < maximo) {
    int tab = texto.indexOf('\t', desde);
    if (tab < 0) { partes[cantidad++] = texto.substring(desde); break; }
    partes[cantidad++] = texto.substring(desde, tab);
    desde = tab + 1;
  }
  return cantidad;
}

// Procesa "CONFIG:..." recibido por USB. Si es válida, la guarda y reinicia.
void aplicarConfiguracion(const String& datos) {
  memoria.begin("appgym", false);
  if (datos == "usb") {
    memoria.putBool("wifi", false);
  } else if (datos.startsWith("wifi\t")) {
    String p[6];
    if (separar(datos, p, 6) < 6 || p[1].length() == 0 || p[3].length() == 0) {
      memoria.end();
      Serial.println("CONFIG_ERROR");
      return;
    }
    memoria.putBool("wifi", true);
    memoria.putString("red", p[1]);
    memoria.putString("redclave", p[2]);
    memoria.putString("ip", p[3]);
    memoria.putInt("puerto", p[4].toInt() > 0 ? p[4].toInt() : 8080);
    memoria.putString("clave", p[5]);
  } else {
    memoria.end();
    Serial.println("CONFIG_ERROR");
    return;
  }
  memoria.end();

  Serial.println("CONFIG_OK");
  Serial.flush();
  delay(300);
  ESP.restart();
}

// ---------------------------------------------------------------------
void setRele(bool abierto) {
  // Magnética: relé activado = cerrada. Común: relé activado = abierta.
  bool activar = CERRADURA_MAGNETICA ? !abierto : abierto;
  bool nivel = activar ? !RELE_ACTIVO_EN_BAJO : RELE_ACTIVO_EN_BAJO;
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

// ---------------------------------------------------------------------
// Lectura de líneas por el cable USB (en los dos modos: así la app siempre
// puede reconfigurar la placa enchufándola).
// ---------------------------------------------------------------------
String lineaSerie = "";

// Lee lo que llegó. Devuelve la línea completa si hay una (sin procesar), o "".
String leerLineaSerie() {
  while (Serial.available()) {
    char c = Serial.read();
    if (c == '\n') {
      String linea = lineaSerie;
      lineaSerie = "";
      linea.trim();
      if (linea.startsWith("CONFIG:")) {
        aplicarConfiguracion(linea.substring(7));
        continue;
      }
      return linea;
    }
    if (c != '\r' && lineaSerie.length() < 300) lineaSerie += c;
  }
  return "";
}

// =====================================================================
// Conexión por USB
// =====================================================================

void avisarTecleoUsb(const String& texto) {
  Serial.print("TECLA:");
  Serial.println(texto);
}

// Manda el DNI y espera la respuesta. Devuelve 1 = OPEN, 0 = DENY, -1 = sin respuesta.
int consultarAccesoUsb(const String& numero) {
  Serial.print("DNI:");
  Serial.println(numero);

  unsigned long inicio = millis();
  while (millis() - inicio < TIEMPO_ESPERA_MS) {
    String linea = leerLineaSerie();
    if (linea == "OPEN") return 1;
    if (linea == "DENY") return 0;
    delay(5);
  }
  return -1;
}

// =====================================================================
// Conexión por Wi-Fi
// =====================================================================

// Envío de lo tipeado a la pantalla de acceso, en segundo plano.
// Corre en otra tarea (núcleo 0) para que el teclado nunca se frene esperando
// a la red: si se tipea rápido, se manda solo el último estado.
portMUX_TYPE muxTecleo = portMUX_INITIALIZER_UNLOCKED;
char tecleoPendiente[LARGO_MAXIMO_DNI + 1] = "";
volatile bool hayTecleoPendiente = false;

String urlBase() {
  return String("http://") + pcIp + ":" + pcPuerto;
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
      http.begin(urlBase() + "/tecla?dni=" + copia + "&clave=" + claveTeclado);
      http.setConnectTimeout(800);
      http.setTimeout(800);
      http.GET();
      http.end();
    }
    vTaskDelay(pdMS_TO_TICKS(20));
  }
}

void avisarTecleoWifi(const String& texto) {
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

bool conectarWifi() {
  if (WiFi.status() == WL_CONNECTED) return true;

  // No reintentar en cada vuelta del loop: bloquearía el teclado.
  static unsigned long ultimoIntento = 0;
  if (ultimoIntento != 0 && millis() - ultimoIntento < 15000) return false;
  ultimoIntento = millis();

  Serial.printf("# Conectando a %s\n", wifiNombre.c_str());
  WiFi.mode(WIFI_STA);
  WiFi.begin(wifiNombre.c_str(), wifiClave.c_str());
  for (int i = 0; i < 40 && WiFi.status() != WL_CONNECTED; i++) {
    delay(250);
    leerLineaSerie();  // permite reconfigurar aunque el Wi-Fi no conecte
  }

  if (WiFi.status() == WL_CONNECTED) {
    Serial.print("# Wi-Fi conectado. IP del ESP32: ");
    Serial.println(WiFi.localIP());
    return true;
  }
  Serial.println("# No se pudo conectar al Wi-Fi.");
  return false;
}

// Hace un GET a la app. Devuelve el código HTTP (o negativo si falló) y la
// primera línea de la respuesta en "primeraLinea".
int pedir(const String& ruta, String& primeraLinea, unsigned long espera) {
  primeraLinea = "";
  if (!conectarWifi()) return -1;

  HTTPClient http;
  http.begin(urlBase() + ruta);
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

// Devuelve 1 = OPEN, 0 = DENY, -1 = sin respuesta.
int consultarAccesoWifi(const String& numero) {
  String respuesta;
  int codigo = pedir("/acceso?dni=" + numero + "&clave=" + claveTeclado, respuesta, TIEMPO_ESPERA_MS);
  if (codigo == 200 && respuesta == "OPEN") return 1;
  if (codigo == 200 || codigo == 403) {
    // 403 = la clave del teclado no coincide con la de la app
    Serial.printf("# Acceso denegado (HTTP %d, %s)\n", codigo, respuesta.c_str());
    return 0;
  }
  Serial.printf("# Sin respuesta de la PC (codigo %d)\n", codigo);
  return -1;
}

// =====================================================================
// Comunes a los dos modos
// =====================================================================

void avisarTecleo(const String& texto) {
  if (modoWifi) avisarTecleoWifi(texto);
  else avisarTecleoUsb(texto);
}

void enviarPing() {
  if (modoWifi) {
    String respuesta;
    // Espera corta: si la PC está apagada, no queremos bloquear el teclado.
    int codigo = pedir(String("/ping?clave=") + claveTeclado, respuesta, 800);
    if (codigo != 200) Serial.printf("# Ping sin respuesta (codigo %d)\n", codigo);
  } else {
    Serial.println("PING");
  }
}

void abrirPuerta() {
  digitalWrite(PIN_LED, HIGH);
  setRele(true);
  delay(TIEMPO_APERTURA_MS);
  setRele(false);
  digitalWrite(PIN_LED, LOW);
}

void enviarDni() {
  if (modoWifi) descartarTecleoPendiente();  // la pantalla pasa directo al cartel
  int resultado = modoWifi ? consultarAccesoWifi(dni) : consultarAccesoUsb(dni);

  if (resultado == 1) {
    abrirPuerta();
  } else if (resultado == 0) {
    parpadear(3, 120);
  } else {
    parpadear(5, 80);  // sin respuesta de la PC: la puerta queda cerrada
  }

  ultimoPing = millis();  // la consulta ya cuenta como "estoy conectado"
}

void setup() {
  Serial.begin(115200);

  pinMode(PIN_RELE, OUTPUT);
  setRele(false);  // la cerradura arranca cerrada

  pinMode(PIN_LED, OUTPUT);
  digitalWrite(PIN_LED, LOW);

  iniciarTeclado();
  cargarConfiguracion();

  if (modoWifi) {
    Serial.printf("# AppGym teclado listo (Wi-Fi %s -> %s:%d)\n", wifiNombre.c_str(), pcIp.c_str(), pcPuerto);
    conectarWifi();
    // El loop() corre en el núcleo 1; el envío de teclas va en el 0.
    xTaskCreatePinnedToCore(tareaTecleo, "tecleo", 6144, NULL, 1, NULL, 0);
  } else {
    Serial.println("# AppGym teclado listo (USB)");
  }
}

void loop() {
  // Atiende CONFIG:... en cualquier momento, y ABRIR cuando el DNI se ingresó
  // en el teclado numérico de la PC.
  if (leerLineaSerie() == "ABRIR") {
    Serial.println("# Apertura pedida por la PC");
    abrirPuerta();
    ultimoPing = millis();
  }

  char tecla = leerTeclado();

  if (tecla) {
    ultimaTecla = millis();
    // Diagnóstico: qué tecla leyó la placa (la app ignora las líneas "# ").
    Serial.print("# tecla ");
    Serial.println(tecla);

    if (tecla >= '0' && tecla <= '9') {
      if (dni.length() < LARGO_MAXIMO_DNI) {
        dni += tecla;
        avisarTecleo(dni);
        parpadear(1, 30);
      }
    } else if (tecla == 'B') {
      // Borrar el último número
      if (dni.length() > 0) {
        dni.remove(dni.length() - 1);
        avisarTecleo(dni);
        parpadear(1, 30);
      }
    } else if (tecla == 'A' || tecla == '*') {
      // Borrar todo
      dni = "";
      avisarTecleo(dni);
      parpadear(2, 30);
    } else if (tecla == '#') {
      if (dni.length() >= LARGO_MINIMO_DNI) {
        enviarDni();
      } else {
        avisarTecleo("");
        parpadear(3, 120);  // DNI demasiado corto
      }
      dni = "";
    }
    // C y D: sin uso por ahora
  }

  // Borrar lo tipeado si se dejó a medias.
  if (dni.length() > 0 && millis() - ultimaTecla > BORRAR_TRAS_MS) {
    dni = "";
    avisarTecleo(dni);
  }

  // Aviso periódico para que la app muestre el teclado como conectado.
  // Por Wi-Fi solo con nada tipeado (el pedido puede demorar el teclado).
  if (millis() - ultimoPing > PING_CADA_MS && (!modoWifi || dni.length() == 0)) {
    ultimoPing = millis();
    enviarPing();
  }
}
