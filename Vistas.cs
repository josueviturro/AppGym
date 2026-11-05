using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Globalization;
using Windows.UI;

namespace AppGym
{
    // Formatos compartidos por todas las pantallas.
    public static class Formato
    {
        private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

        public static string Monto(decimal monto) => "$" + monto.ToString("N0", Ar);

        public static string Fecha(DateTime? fecha) => fecha?.ToString("dd/MM/yyyy") ?? "—";

        public static string FechaHora(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm");

        public static string Texto(string? texto) => string.IsNullOrWhiteSpace(texto) ? "—" : texto.Trim();

        public static string Iniciales(Socio socio)
        {
            var n = string.IsNullOrWhiteSpace(socio.Nombres) ? "" : socio.Nombres.Trim()[0].ToString();
            var a = string.IsNullOrWhiteSpace(socio.Apellido) ? "" : socio.Apellido.Trim()[0].ToString();
            var iniciales = (n + a).ToUpperInvariant();
            return iniciales.Length > 0 ? iniciales : "?";
        }

        public static string Edad(DateTime? nacimiento)
        {
            if (!nacimiento.HasValue) return "";
            var hoy = DateTime.Today;
            var edad = hoy.Year - nacimiento.Value.Year;
            if (nacimiento.Value.Date > hoy.AddYears(-edad)) edad--;
            return edad >= 0 ? $" ({edad} años)" : "";
        }

        public static string EstadoVencimiento(DateTime? vencimiento)
        {
            if (!vencimiento.HasValue) return "Sin vencimiento cargado";
            var dias = (vencimiento.Value.Date - DateTime.Today).Days;
            return dias switch
            {
                0 => "Vence hoy",
                1 => "Vence mañana",
                > 1 => $"Vence en {dias} días",
                -1 => "Venció ayer",
                _ => $"Venció hace {-dias} días",
            };
        }

        public static SolidColorBrush Pincel(string clave) => (SolidColorBrush)Application.Current.Resources[clave];

        // "Pastilla" de estado: fondo tenue, borde y texto del mismo color.
        public static void Pastilla(Border borde, TextBlock texto, bool positivo, string contenido)
        {
            var color = Pincel(positivo ? "AccentGreenBrush" : "AccentRedBrush").Color;
            borde.Background = new SolidColorBrush(Color.FromArgb(35, color.R, color.G, color.B));
            borde.BorderBrush = new SolidColorBrush(color);
            texto.Foreground = new SolidColorBrush(color);
            texto.Text = contenido;
        }
    }

    public sealed class SocioItem
    {
        public SocioItem(Socio socio)
        {
            Socio = socio;
            Iniciales = Formato.Iniciales(socio);
            NombreCompleto = string.IsNullOrWhiteSpace(socio.NombreCompleto) ? "(sin nombre)" : socio.NombreCompleto;
            Detalle = $"DNI {socio.Dni}  ·  {(socio.AlDia ? "Vence" : "Venció")} {Formato.Fecha(socio.FechaVencimiento)}";
            EstadoBrush = Formato.Pincel(socio.AlDia ? "AccentGreenBrush" : "AccentRedBrush");
        }

        public Socio Socio { get; }
        public string Iniciales { get; }
        public string NombreCompleto { get; }
        public string Detalle { get; }
        public SolidColorBrush EstadoBrush { get; }
    }

    public sealed class PagoItem
    {
        public PagoItem(Pago pago)
        {
            Fecha = Formato.FechaHora(pago.FechaPago);
            Concepto = pago.EsVentaProducto ? "Venta de producto" : Formato.Texto(pago.SocioNombre);
            Detalle = Formato.Texto(pago.Arancel);
            Medio = pago.Transferencia ? "Transferencia" : "Efectivo";
            Monto = Formato.Monto(pago.Monto);
            Vence = pago.FechaVencimientoNueva.HasValue ? Formato.Fecha(pago.FechaVencimientoNueva) : "—";
        }

        public string Fecha { get; }
        public string Concepto { get; }
        public string Detalle { get; }
        public string Medio { get; }
        public string Monto { get; }
        public string Vence { get; }
    }

    public sealed class AccesoItem
    {
        public AccesoItem(Acceso acceso)
        {
            Fecha = Formato.FechaHora(acceso.Fecha);
            Resultado = acceso.Concedido ? "Concedido" : "Denegado";
            Motivo = Formato.Texto(acceso.Motivo);
            ResultadoBrush = Formato.Pincel(acceso.Concedido ? "AccentGreenBrush" : "AccentRedBrush");
        }

        public string Fecha { get; }
        public string Resultado { get; }
        public string Motivo { get; }
        public SolidColorBrush ResultadoBrush { get; }
    }

    // Ítem de la lista de "Planes y productos" (los dos tienen nombre y precio).
    public sealed class CatalogoItem
    {
        public CatalogoItem(string id, string nombre, decimal precio)
        {
            Id = id;
            Nombre = nombre;
            Precio = precio;
            PrecioTexto = Formato.Monto(precio);
        }

        public string Id { get; }
        public string Nombre { get; }
        public decimal Precio { get; }
        public string PrecioTexto { get; }
    }
}
