using System;

namespace AppGym
{
    // Cada vez que alguien ingresa un DNI en el teclado queda un registro, concedido o no.
    public class Acceso
    {
        public string? Id { get; set; }

        // Socio encontrado (null si el DNI no corresponde a ningún socio).
        public string? SocioDni { get; set; }
        public string? SocioNombre { get; set; }

        // Lo que se tipeó en el teclado.
        public string DniIngresado { get; set; } = "";

        public DateTime Fecha { get; set; }
        public bool Concedido { get; set; }
        public string Motivo { get; set; } = "";
    }
}
