using System;

namespace Godzilla_Gym
{
    public class Socio
    {
        public string Dni { get; set; }
        public string Nombres { get; set; }
        public string Apellido { get; set; }
        public DateTime? FechaNacimiento { get; set; }
        public string Telefono { get; set; }
        public string ContactoEmergenciaNombre { get; set; }
        public string ContactoEmergenciaTelefono { get; set; }
        public string Tag { get; set; }
        public string Actividad { get; set; }
        public DateTime? FechaVencimiento { get; set; }
        public string Arancel { get; set; }
        public DateTime? FechaAlta { get; set; }
    }
}
