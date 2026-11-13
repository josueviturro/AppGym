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
| Fila 1 (1 2 3 A) | GPIO 21 (D21) |
| Fila 2 (4 5 6 B) | GPIO 32 (D32) |
| Fila 3 (7 8 9 C) | GPIO 33 (D33) |
| Fila 4 (* 0 # D) | GPIO 25 (D25) |
| Columna 1 (1 4 7 *) | GPIO 26 (D26) |
| Columna 2 (2 5 8 0) | GPIO 27 (D27) |
| Columna 3 (3 6 9 #) | GPIO 14 (D14) |
| Columna 4 (A B C D, solo 4x4) | GPIO 13 (D13) |

**No uses los pines D34, D35, VP (36) ni VN (39) para el teclado:** son solo de entrada y no tienen resistencia interna, así que marcan teclas fantasma. Tampoco el D12: si queda en alto al encender, la placa no arranca.

El sketch viene configurado para teclado 4x4. Para un 4x3, cambiá `#define COLUMNAS 4` por `3`.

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

## Puesta en marcha por cable USB (lo más simple)

No hace falta el Arduino IDE: la app trae el programa del teclado ya compilado.

1. Enchufá el ESP32 a la PC por USB, con un cable de datos.
2. En la app, andá a **Sistema → Teclado de acceso → Por cable USB**, tocá el botón de actualizar y elegí el puerto (por ejemplo COM3).
3. Tocá **"Programar teclado por USB"** y confirmá. Tarda unos 10 segundos. No desenchufes la placa mientras graba.
4. Al terminar, la app queda escuchando el teclado sola: el indicador de arriba a la derecha pasa a **"Teclado conectado (USB COM3)"**.

Si dice que la placa no respondió: mantené apretado el botón **BOOT** de la placa, tocá "Programar teclado" y soltalo cuando la barra empiece a avanzar.

**Para desarrolladores:** si cambiás `AccesoESP32.ino`, corré `arduino\compilar-firmware.ps1` para actualizar el programa que trae la app (en la carpeta `Firmware`).

## Puesta en marcha por Wi-Fi

Para dejar el teclado en la puerta sin cable a la PC. Tampoco hace falta el Arduino IDE.

1. Configurá el router para que la PC tenga **IP fija** (reserva DHCP). Si la IP cambia, el teclado deja de encontrar la app.
2. Enchufá el ESP32 a la PC por USB y elegí su puerto en **Sistema → Teclado de acceso → Por cable USB**.
3. En **Por Wi-Fi**, completá la **red** y la **contraseña del Wi-Fi**, y revisá que la **dirección de esta PC** sea la de la red del gimnasio.
4. Tocá **"Programar teclado por Wi-Fi"**. La app graba el programa, le pasa la configuración por el cable y espera a que el teclado se conecte por la red.
5. Cuando diga "Listo", desenchufá la placa de la PC y alimentala con la fuente de 5V en la puerta.

La contraseña del Wi-Fi no se guarda en la PC: queda solo en la placa. Para cambiar de red (o volver a USB), enchufá la placa a la PC y programala de nuevo.

### Si el teclado no se conecta

- **Firewall de Windows:** la primera vez que se abre la app, Windows pregunta si se le permite usar la red. Hay que aceptar para **redes privadas**. Si no apareció, agregá una regla de entrada para el puerto (por ejemplo 8080) en *Firewall de Windows Defender → Configuración avanzada → Reglas de entrada*.
- La red del gimnasio tiene que estar marcada como **privada** en Windows, no como pública.
- El ESP32 y la PC tienen que estar en la **misma red**.
- Si tocaste "Nueva clave" en la app, hay que volver a programar el teclado para que tenga la clave nueva.

## LED de la placa

| LED | Significado |
|---|---|
| Parpadeo corto | Tecla registrada |
| Encendido fijo | Puerta abierta |
| 3 parpadeos rápidos | Acceso denegado o DNI demasiado corto |
| 5 parpadeos rápidos | Sin conexión con la PC o el Wi-Fi |
