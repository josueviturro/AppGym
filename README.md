# Godzilla Gym

Sistema de gestión de escritorio para un gimnasio: control de acceso por hardware, cobro de cuotas y venta de productos, y administración de socios, todo desde una sola aplicación.

## Descripción

Desarrollé una aplicación de escritorio para automatizar la gestión diaria de un gimnasio: alta y edición de socios, control de vencimientos y cuotas, venta de productos, y un reporte de ganancias diario/mensual/anual. Integré un lector de tags con Arduino para el control de acceso físico a las instalaciones y Mercado Pago para los cobros, con Supabase como base de datos en la nube. Soy el único desarrollador del proyecto, con mantenimiento y actualizaciones activas cada 1-2 semanas desde que entró en producción.

## Tecnologías

`C#` `.NET` `WinUI 3` `Supabase` `Arduino` `Mercado Pago`

## Capturas

### Alta y edición de socios
Formulario de perfil del socio (DNI, tag del llavero, datos de contacto y de emergencia) junto al estado de cuenta, con selección de plan, método de pago (efectivo o QR) y actualización de vencimiento. A la derecha, el panel de Control de Acceso permite probar la apertura del molinete, simular un acceso denegado y abrir la pantalla de acceso en standby, con el estado de la conexión Arduino siempre visible abajo.

<img width="1349" height="751" alt="Formulario" src="docs/screenshots/Formulario.png" />

### Listado de socios
Vista general de socios con totales de socios activos, cuotas al día y vencidos, filtros rápidos por estado y exportación a CSV.

<img width="1349" height="751" alt="Socios" src="docs/screenshots/Socios.png" />

### Historial de pagos
Búsqueda de un socio puntual para revisar todos sus pagos registrados: fecha, plan abonado, monto y si fue por transferencia, con el nuevo vencimiento calculado automáticamente en cada pago.

<img width="1349" height="751" alt="Historial de pagos" src="docs/screenshots/HistorialPagos.png" />

### Reporte de ganancias
Totales de ingresos del día, del mes y del año, con el detalle de cada cobro (cuotas y venta de productos) y filtro por día puntual o por año completo.

<img width="1349" height="751" alt="Ganancias" src="docs/screenshots/Ganancias.png" />

### Catálogo de productos
Gestión del kiosco del gimnasio: alta de productos con nombre y precio, y listado con acciones para vender, editar o eliminar cada uno.

<img width="1349" height="751" alt="Productos" src="docs/screenshots/Productos.png" />

---

Desarrollado por [Josué Viturro](https://github.com/josueviturro) · [Portfolio](https://josueviturro.com)
