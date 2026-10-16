using System;
using System.IO;
using System.Linq;

namespace Godzilla_Gym
{
    // Registro de la app: escribe en "Logs\godzilla-AAAA-MM-DD.log", al lado del
    // ejecutable (o en %LOCALAPPDATA%\GodzillaGym\Logs si esa carpeta no deja
    // escribir). Nunca tira excepciones: si no puede escribir, sigue de largo.
    public static class Logger
    {
        private static readonly object Sync = new();
        private static readonly string CarpetaLogs = ResolverCarpeta();

        public static string Carpeta => CarpetaLogs;

        public static string ArchivoDeHoy => Path.Combine(CarpetaLogs, $"godzilla-{DateTime.Now:yyyy-MM-dd}.log");

        // Se dispara con cada línea nueva (desde cualquier hilo), para la consola en pantalla.
        public static event Action<string>? LineaAgregada;

        public static void Info(string mensaje) => Escribir("INFO ", mensaje);

        public static void Aviso(string mensaje) => Escribir("AVISO", mensaje);

        public static void Error(string mensaje, Exception? ex = null) =>
            Escribir("ERROR", ex == null ? mensaje : $"{mensaje}{Environment.NewLine}{ex}");

        private static void Escribir(string nivel, string mensaje)
        {
            var linea = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{nivel}] {mensaje}";
            try
            {
                lock (Sync) File.AppendAllText(ArchivoDeHoy, linea + Environment.NewLine);
            }
            catch
            {
                // El registro nunca debe hacer fallar la app.
            }

            try { LineaAgregada?.Invoke(linea); } catch { }
        }

        // Borra los registros de más de 30 días para que la carpeta no crezca para siempre.
        public static void LimpiarViejos()
        {
            try
            {
                foreach (var archivo in Directory.GetFiles(CarpetaLogs, "godzilla-*.log")
                             .Where(a => File.GetLastWriteTime(a) < DateTime.Now.AddDays(-30)))
                {
                    File.Delete(archivo);
                }
            }
            catch
            {
                // No es importante si falla.
            }
        }

        private static string ResolverCarpeta()
        {
            try
            {
                var carpeta = Path.Combine(AppContext.BaseDirectory, "Logs");
                Directory.CreateDirectory(carpeta);
                var prueba = Path.Combine(carpeta, ".prueba");
                File.WriteAllText(prueba, "");
                File.Delete(prueba);
                return carpeta;
            }
            catch
            {
                var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GodzillaGym", "Logs");
                try { Directory.CreateDirectory(carpeta); } catch { }
                return carpeta;
            }
        }
    }
}
