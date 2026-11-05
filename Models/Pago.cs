using System;

namespace AppGym
{
    public class Pago
    {
        // Valor de SocioDni para las ventas de productos (no están asociadas a un socio).
        public const string DniVentaProducto = "PRODUCTO";

        public string? Id { get; set; }
        public string SocioDni { get; set; } = "";
        public string SocioNombre { get; set; } = "";
        public string Arancel { get; set; } = "";
        public decimal Monto { get; set; }
        public DateTime FechaPago { get; set; }
        public DateTime? FechaVencimientoNueva { get; set; }
        public bool Transferencia { get; set; }

        public bool EsVentaProducto => SocioDni == DniVentaProducto;
    }
}
