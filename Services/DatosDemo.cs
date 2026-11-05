using System;
using System.Collections.Generic;
using System.Linq;

namespace AppGym
{
    // Carga planes, productos y socios ficticios para probar la app o mostrarla.
    // Los socios que ya existen (mismo DNI) se saltean, así que se puede usar más de una vez.
    public static class DatosDemo
    {
        private static readonly (string Nombres, string Apellido, string Actividad)[] Personas =
        {
            ("Lucía", "Fernández", "Musculación"),
            ("Martín", "Rodríguez", "Musculación"),
            ("Sofía", "González", "Funcional"),
            ("Mateo", "López", "Crossfit"),
            ("Valentina", "Martínez", "Funcional"),
            ("Tomás", "García", "Musculación"),
            ("Camila", "Sánchez", "Pilates"),
            ("Joaquín", "Romero", "Musculación"),
            ("Martina", "Díaz", "Funcional"),
            ("Benjamín", "Álvarez", "Crossfit"),
            ("Julieta", "Torres", "Pilates"),
            ("Facundo", "Ruiz", "Musculación"),
            ("Agustina", "Ramírez", "Funcional"),
            ("Nicolás", "Flores", "Musculación"),
            ("Florencia", "Acosta", "Pilates"),
            ("Santiago", "Benítez", "Crossfit"),
            ("Micaela", "Medina", "Funcional"),
            ("Lautaro", "Herrera", "Musculación"),
        };

        private static readonly string[] Contactos = { "Madre", "Padre", "Pareja", "Hermano/a" };

        // Devuelve cuántos socios nuevos se cargaron.
        public static int Cargar()
        {
            var planService = new PlanService();
            var productoService = new ProductoService();
            var socioService = new SocioService();
            var pagoService = new PagoService();
            var accesoService = new AccesoService();

            var planes = planService.GetAll();
            if (planes.Count == 0)
            {
                foreach (var (nombre, precio) in new[] { ("Musculación mensual", 25000m), ("Funcional 3x semana", 28000m), ("Pase libre", 35000m) })
                {
                    planService.Create(new Plan { Nombre = nombre, Precio = precio });
                }
                planes = planService.GetAll();
            }

            if (productoService.GetAll().Count == 0)
            {
                foreach (var (nombre, precio) in new[] { ("Agua mineral 500 ml", 1500m), ("Bebida isotónica", 2500m), ("Barra de proteína", 3000m) })
                {
                    productoService.Create(new Producto { Nombre = nombre, Precio = precio });
                }
            }

            // Semilla fija: siempre se generan los mismos DNI, así no se duplican socios.
            var azar = new Random(2026);
            var cargados = 0;

            for (var i = 0; i < Personas.Length; i++)
            {
                var (nombres, apellido, actividad) = Personas[i];
                var dni = (25_000_000 + azar.Next(0, 20_000_000)).ToString();
                var plan = planes[azar.Next(planes.Count)];

                // Dos de cada tres al día; el resto vencidos hace hasta 40 días.
                var vencimiento = i % 3 == 2
                    ? DateTime.Today.AddDays(-azar.Next(1, 40))
                    : DateTime.Today.AddDays(azar.Next(0, 29));

                var socio = new Socio
                {
                    Dni = dni,
                    Nombres = nombres,
                    Apellido = apellido,
                    FechaNacimiento = new DateTime(1975, 1, 1).AddDays(azar.Next(0, 365 * 30)),
                    Telefono = $"11 {azar.Next(4000, 6999)}-{azar.Next(1000, 9999)}",
                    ContactoEmergenciaNombre = $"{Contactos[azar.Next(Contactos.Length)]} ({apellido})",
                    ContactoEmergenciaTelefono = $"11 {azar.Next(4000, 6999)}-{azar.Next(1000, 9999)}",
                    Actividad = actividad,
                    Arancel = plan.Nombre,
                    FechaVencimiento = vencimiento,
                };
                var mesesPagados = azar.Next(1, 13);
                socio.FechaAlta = vencimiento.AddMonths(-mesesPagados);

                try
                {
                    socioService.Create(socio);
                }
                catch (InvalidOperationException)
                {
                    continue; // ya existía: se saltea
                }
                cargados++;

                // Un pago por mes. Se calcula hacia atrás desde el vencimiento actual para
                // que el último pago coincida exactamente con él (sumar meses desde el alta
                // corre los días 29-31 al pasar por febrero).
                for (var k = mesesPagados - 1; k >= 0; k--)
                {
                    var venc = vencimiento.AddMonths(-k);
                    var fechaPago = venc.AddMonths(-1).AddHours(azar.Next(8, 21)).AddMinutes(azar.Next(0, 60));
                    if (fechaPago > DateTime.Now) fechaPago = DateTime.Now;

                    pagoService.Registrar(new Pago
                    {
                        SocioDni = dni,
                        SocioNombre = socio.NombreCompleto,
                        Arancel = plan.Nombre,
                        Monto = plan.Precio,
                        FechaPago = fechaPago,
                        FechaVencimientoNueva = venc,
                        Transferencia = azar.Next(3) == 0,
                    });
                }

                // Algunos accesos recientes.
                var cantidadAccesos = azar.Next(0, 6);
                for (var a = 0; a < cantidadAccesos; a++)
                {
                    var fecha = DateTime.Today.AddDays(-azar.Next(0, 14)).AddHours(azar.Next(7, 22)).AddMinutes(azar.Next(0, 60));
                    if (fecha > DateTime.Now) fecha = DateTime.Now.AddMinutes(-azar.Next(5, 120));
                    var alDia = vencimiento.Date >= fecha.Date;

                    accesoService.Registrar(new Acceso
                    {
                        SocioDni = dni,
                        SocioNombre = socio.NombreCompleto,
                        DniIngresado = dni,
                        Fecha = fecha,
                        Concedido = alDia,
                        Motivo = alDia ? $"Vence el {vencimiento:dd/MM/yyyy}" : "Cuota vencida",
                    });
                }
            }

            Logger.Info($"[Datos] Datos de ejemplo cargados: {cargados} socio(s) nuevo(s).");
            return cargados;
        }
    }
}
