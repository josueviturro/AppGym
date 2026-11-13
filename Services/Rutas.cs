using System;
using System.IO;

namespace AppGym
{
    // Todas las carpetas de la app, en un solo lugar y fáciles de encontrar:
    //
    //   Documentos\LyonFit\
    //     Datos\                 base de datos (appgym.db) y configuración (config.json)
    //     Copias de seguridad\   copias hechas desde Sistema
    //     Registros\             registro de eventos y errores
    //
    // Se usa Documentos (y no AppData) porque AppData está oculta en Windows y,
    // cuando la app corre empaquetada, Windows la redirige a otra carpeta.
    //
    // Antes de llamarse LyonFit la carpeta era Documentos\AppGym: si existe y la
    // nueva todavía no, se renombra entera la primera vez (es un solo paso, todo o
    // nada). Si no se puede (por ejemplo, un archivo abierto), se sigue usando la
    // vieja para no arrancar con la base vacía, y se reintenta al próximo inicio.
    public static class Rutas
    {
        public const string NombreApp = "LyonFit";

        private const string NombreCarpetaAnterior = "AppGym";

        public static string Raiz { get; }

        // Si se renombró la carpeta en este inicio (para dejarlo en el registro).
        public static bool CarpetaRenombrada { get; }

        // Error al renombrar la carpeta vieja, si lo hubo.
        public static string? ErrorRenombrar { get; }

        static Rutas()
        {
            var documentos = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var nueva = Path.Combine(documentos, NombreApp);
            var anterior = Path.Combine(documentos, NombreCarpetaAnterior);
            Raiz = nueva;

            if (!Directory.Exists(nueva) && Directory.Exists(anterior))
            {
                try
                {
                    Directory.Move(anterior, nueva);
                    CarpetaRenombrada = true;
                }
                catch (Exception ex)
                {
                    Raiz = anterior;
                    ErrorRenombrar = ex.Message;
                }
            }
        }

        public static string Datos => Path.Combine(Raiz, "Datos");

        public static string CopiasDeSeguridad => Path.Combine(Raiz, "Copias de seguridad");

        public static string Registros => Path.Combine(Raiz, "Registros");

        // Donde estaban los datos en las primeras versiones (se migran solos).
        public static string DatosAnteriores { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppGym");
    }
}
