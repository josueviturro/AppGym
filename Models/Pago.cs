using System;

namespace Godzilla_Gym
{
    public class Pago
    {
        public long? Id { get; set; }
        public string SocioDni { get; set; }
        public string SocioNombre { get; set; }
        public string Arancel { get; set; }
        public decimal Monto { get; set; }
        public DateTime FechaPago { get; set; }
        public DateTime? FechaVencimientoNueva { get; set; }
        public bool Transferencia { get; set; }
    }
}
