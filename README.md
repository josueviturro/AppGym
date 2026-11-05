# AppGym

Sistema de gestión de escritorio para gimnasios: control de acceso por hardware, cobro de cuotas, venta de productos y administración de socios, todo desde una sola aplicación.

## Funcionalidades

- **Socios (lista + ficha):** búsqueda instantánea por nombre o DNI; filtros por estado; ficha con datos personales, membresía, historial de pagos y últimos accesos; alta, edición, baja y exportación a CSV.
- **Cobro de cuotas:** plan, medio de pago (efectivo o transferencia) y nuevo vencimiento. Si el socio está al día, la cuota nueva arranca cuando termina la actual.
- **Caja:** totales del día, del mes y del año (separando efectivo y transferencia), con detalle de cada cobro y filtro por día.
- **Planes y productos:** catálogo con alta, edición y baja; venta de productos registrada en la caja.
- **Control de acceso:** el socio tipea su DNI en un teclado matricial conectado a un ESP32; el ESP32 consulta a la app por Wi-Fi y abre la cerradura con un relé si la cuota está al día. Cada acceso queda registrado y se muestra en la pantalla de acceso (en un segundo monitor si está disponible). Conexiones y puesta en marcha: [arduino/AccesoESP32/CONEXIONES.md](arduino/AccesoESP32/CONEXIONES.md).
- **Sistema:** nombre del gimnasio, configuración del teclado (dirección, puerto y clave), prueba de ingreso sin hardware, copia de seguridad de los datos y registro de eventos.

## Datos

Todo se guarda en una base SQLite local en `%LOCALAPPDATA%\AppGym\appgym.db` (la configuración en `config.json`, en la misma carpeta). Cada registro lleva un id único, fecha de modificación, borrado lógico y una marca de pendiente de sincronizar, preparados para la sincronización con la nube.

## Tecnologías

`C#` `.NET 8` `WinUI 3` `SQLite` `ESP32`

## Compilar

```powershell
dotnet build AppGym.csproj -c Release -p:Platform=x64 -r win-x64
```
