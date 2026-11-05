# Teclado de acceso con ESP32: conexiones y puesta en marcha

## Cómo funciona

1. El socio tipea su DNI y aprieta `#` (`*` borra).
2. El ESP32 le pregunta a la app de la PC por Wi-Fi si ese DNI tiene la cuota al día.
3. Si la app responde que sí, el ESP32 activa el relé 3 segundos y la cerradura se abre.
4. La app registra el acceso y lo muestra en la pantalla de acceso.

Si la PC está apagada o no responde, **la puerta no se abre**.

## Conexiones

### Teclado matricial → ESP32

Mirando el teclado de frente, los pines suelen ir de izquierda a derecha: primero las filas y después las columnas. Si al probar las teclas salen cambiadas, invertí el orden de los pines en el sketch.

| Teclado | ESP32 |
|---|---|
| Fila 1 (1 2 3) | GPIO 32 |
| Fila 2 (4 5 6) | GPIO 33 |
| Fila 3 (7 8 9) | GPIO 25 |
| Fila 4 (* 0 #) | GPIO 26 |
| Columna 1 | GPIO 27 |
| Columna 2 | GPIO 14 |
| Columna 3 | GPIO 13 |
| Columna 4 (solo 4x4) | GPIO 21 |

Para un teclado 4x4, cambiá `#define COLUMNAS 3` por `4` en el sketch.

### Módulo de relé → ESP32 y fuente

| Relé | Conexión |
|---|---|
| VCC | 5V de la fuente |
| GND | GND común (fuente y ESP32) |
| IN | GPIO 23 |

La mayoría de los módulos de relé se activan con nivel bajo (`RELE_ACTIVO_EN_BAJO = true`). Si al arrancar la cerradura queda abierta y se cierra al tipear un DNI válido, poné `false`.

Algunos módulos de 5V no se activan bien con los 3,3V del ESP32. Usá uno con optoacoplador o uno que diga "compatible con 3,3V".

### Cerradura → relé

Conectá la cerradura en los bornes **COM** y **NO** (normalmente abierto) del relé, con su propia fuente (las electrocerraduras suelen ser de 12V). Así, sin señal del ESP32 queda sin corriente.

> Si la cerradura es de tipo "falla segura" (se abre cuando se corta la corriente), usá **COM** y **NC** y revisá la lógica con quien la instale.

### Alimentación

- Fuente de 5V → pin **5V/VIN** y **GND** del ESP32, y VCC/GND del relé.
- Todas las masas (GND) tienen que estar unidas.

## Puesta en marcha

1. **En la PC**, abrí la app → **Sistema → Teclado de acceso** y anotá la *dirección de esta PC*, el *puerto* y la *clave del teclado*.
2. Configurá el router para que la PC tenga **IP fija** (reserva DHCP). Si la IP cambia, el teclado deja de encontrar la app.
3. Instalá en el Arduino IDE el soporte para **ESP32** (Espressif) y la librería **Keypad** (Mark Stanley, Alexander Brevig).
4. Abrí `AccesoESP32.ino` y completá `WIFI_NOMBRE`, `WIFI_CLAVE`, `PC_IP`, `PC_PUERTO` y `CLAVE_TECLADO`.
5. Subí el sketch eligiendo la placa **ESP32 Dev Module**.
6. Abrí el **Monitor serie** (115200) para ver si se conecta al Wi-Fi y qué responde la PC.
7. En la app, el indicador de arriba a la derecha tiene que pasar a **"Teclado conectado"** en menos de 10 segundos.

### Si el teclado no se conecta

- **Firewall de Windows:** la primera vez que se abre la app, Windows pregunta si se le permite usar la red. Hay que aceptar para **redes privadas**. Si no apareció, agregá una regla de entrada para el puerto (por ejemplo 8080) en *Firewall de Windows Defender → Configuración avanzada → Reglas de entrada*.
- La red del gimnasio tiene que estar marcada como **privada** en Windows, no como pública.
- El ESP32 y la PC tienen que estar en la **misma red**.
- Si el Monitor serie muestra "HTTP 403", la clave del sketch no coincide con la de la app.

## LED de la placa

| LED | Significado |
|---|---|
| Parpadeo corto | Tecla registrada |
| Encendido fijo | Puerta abierta |
| 3 parpadeos rápidos | Acceso denegado o DNI demasiado corto |
| 5 parpadeos rápidos | Sin conexión con la PC o el Wi-Fi |
