using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AppGym
{
    // Graba el programa del teclado (ESP32) por USB, sin necesitar el Arduino IDE.
    //
    // Usa los archivos de la carpeta Firmware\ que viaja con la app (los genera
    // arduino\compilar-firmware.ps1) y esptool.exe, la misma herramienta que usa
    // el Arduino IDE por dentro.
    public static class ProgramadorTeclado
    {
        public static string Carpeta => Path.Combine(AppContext.BaseDirectory, "Firmware");

        private static readonly string[] Archivos = { "esptool.exe", "bootloader.bin", "partitions.bin", "boot_app0.bin", "acceso.bin" };

        private static readonly Regex Porcentaje = new(@"(\d+(?:\.\d+)?)%", RegexOptions.Compiled);

        // Fecha en que se compiló el firmware incluido (o null si falta).
        public static string? Version
        {
            get
            {
                try
                {
                    var archivo = Path.Combine(Carpeta, "version.txt");
                    return File.Exists(archivo) ? File.ReadAllText(archivo).Trim() : null;
                }
                catch { return null; }
            }
        }

        public static string? ArchivoFaltante()
        {
            foreach (var archivo in Archivos)
            {
                if (!File.Exists(Path.Combine(Carpeta, archivo))) return archivo;
            }
            return null;
        }

        // Graba la placa. "progreso" recibe (porcentaje 0-100 o null si no se sabe, texto).
        // Devuelve null si salió bien, o un mensaje de error para mostrar.
        public static async Task<string?> GrabarAsync(string puerto, IProgress<(double? Porcentaje, string Texto)> progreso)
        {
            var faltante = ArchivoFaltante();
            if (faltante != null)
            {
                return $"Falta el archivo {faltante} en {Carpeta}. Volvé a instalar la app.";
            }

            // Primero rápido; si falla (por ejemplo, un cable regular), se reintenta más lento.
            var (exito, salida) = await EjecutarAsync(puerto, 460800, progreso);
            if (!exito && !EsErrorDePuerto(salida) && !EsErrorDeConexion(salida))
            {
                progreso.Report((null, "Reintentando a menor velocidad..."));
                (exito, salida) = await EjecutarAsync(puerto, 115200, progreso);
            }

            if (exito) return null;

            Logger.Error($"[Programar teclado] esptool falló en {puerto}:{Environment.NewLine}{salida}");

            if (EsErrorDePuerto(salida))
                return $"No se pudo abrir {puerto}. Cerrá el Monitor serie del Arduino IDE (o cualquier programa que lo esté usando) y revisá que sea el puerto correcto.";
            if (EsErrorDeConexion(salida))
                return "La placa no respondió. Probá así: mantené apretado el botón BOOT de la placa, tocá \"Programar teclado\" y soltalo cuando la barra empiece a avanzar. Si sigue igual, probá con otro cable USB.";
            return "No se pudo grabar la placa. El detalle quedó en el registro de eventos (Sistema → Registro).";
        }

        // Le manda a la placa (ya programada) su configuración por el cable USB:
        //   "CONFIG:usb"  o  "CONFIG:wifi\tred\tclave red\tip pc\tpuerto\tclave teclado"
        // La placa la guarda en su memoria interna, responde CONFIG_OK y se reinicia.
        // Devuelve null si salió bien, o un mensaje de error para mostrar.
        public static async Task<string?> EnviarConfiguracionAsync(string puerto, string configuracion)
        {
            var linea = "CONFIG:" + configuracion;
            try
            {
                using var serie = new System.IO.Ports.SerialPort(puerto, 115200)
                {
                    NewLine = "\n",
                    Encoding = Encoding.UTF8,
                    DtrEnable = false,   // no reiniciar la placa al abrir el puerto
                    RtsEnable = false,
                    ReadTimeout = 200,
                    WriteTimeout = 1000,
                };
                serie.Open();

                // La placa puede estar terminando de arrancar: se reintenta durante unos segundos.
                var recibido = new StringBuilder();
                var limite = DateTime.Now.AddSeconds(12);
                var proximoEnvio = DateTime.MinValue;
                while (DateTime.Now < limite)
                {
                    if (DateTime.Now >= proximoEnvio)
                    {
                        serie.WriteLine(linea);
                        proximoEnvio = DateTime.Now.AddSeconds(1.5);
                    }

                    await Task.Delay(100);
                    recibido.Append(serie.ReadExisting());
                    var texto = recibido.ToString();
                    if (texto.Contains("CONFIG_OK", StringComparison.Ordinal)) return null;
                    if (texto.Contains("CONFIG_ERROR", StringComparison.Ordinal))
                        return "La placa rechazó la configuración (faltan datos).";
                }

                Logger.Error($"[Programar teclado] La placa no confirmó la configuración. Recibido:{Environment.NewLine}{recibido}");
                return "La placa no confirmó la configuración. Desenchufala, volvé a enchufarla y probá de nuevo.";
            }
            catch (Exception ex)
            {
                Logger.Error($"[Programar teclado] No se pudo enviar la configuración por {puerto}", ex);
                return $"No se pudo enviar la configuración por {puerto}: {ex.Message}";
            }
        }

        private static bool EsErrorDePuerto(string salida) =>
            salida.Contains("could not open port", StringComparison.OrdinalIgnoreCase) ||
            salida.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
            salida.Contains("Acceso denegado", StringComparison.OrdinalIgnoreCase) ||
            salida.Contains("does not exist", StringComparison.OrdinalIgnoreCase);

        private static bool EsErrorDeConexion(string salida) =>
            salida.Contains("Failed to connect", StringComparison.OrdinalIgnoreCase) ||
            salida.Contains("No serial data received", StringComparison.OrdinalIgnoreCase);

        private static async Task<(bool Exito, string Salida)> EjecutarAsync(string puerto, int baudios, IProgress<(double?, string)> progreso)
        {
            string Ruta(string archivo) => $"\"{Path.Combine(Carpeta, archivo)}\"";

            var argumentos =
                $"--chip esp32 --port {puerto} --baud {baudios} --before default-reset --after hard-reset " +
                "write-flash -z --flash-mode keep --flash-freq keep --flash-size keep " +
                $"0x1000 {Ruta("bootloader.bin")} 0x8000 {Ruta("partitions.bin")} " +
                $"0xe000 {Ruta("boot_app0.bin")} 0x10000 {Ruta("acceso.bin")}";

            var info = new ProcessStartInfo(Path.Combine(Carpeta, "esptool.exe"), argumentos)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.Environment["PYTHONIOENCODING"] = "utf-8";

            Logger.Info($"[Programar teclado] Grabando en {puerto} a {baudios} baudios...");
            progreso.Report((null, "Conectando con la placa..."));

            using var proceso = new Process { StartInfo = info };
            var todo = new StringBuilder();
            proceso.Start();

            var leerErrores = proceso.StandardError.ReadToEndAsync();
            var grabandoPrograma = false;
            var linea = new StringBuilder();
            var buffer = new char[256];
            int leidos;

            // esptool actualiza el progreso con "\r" en la misma línea: se separa a mano.
            while ((leidos = await proceso.StandardOutput.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < leidos; i++)
                {
                    var c = buffer[i];
                    if (c != '\r' && c != '\n')
                    {
                        linea.Append(c);
                        continue;
                    }
                    if (linea.Length == 0) continue;

                    var texto = linea.ToString().Trim();
                    linea.Clear();
                    todo.AppendLine(texto);
                    InterpretarLinea(texto, ref grabandoPrograma, progreso);
                }
            }
            if (linea.Length > 0) todo.AppendLine(linea.ToString());

            await proceso.WaitForExitAsync();
            todo.AppendLine(await leerErrores);

            return (proceso.ExitCode == 0, todo.ToString());
        }

        // Escala del progreso: conectar 0-10 %, partes chicas 10-15 %, programa 15-100 %.
        private static void InterpretarLinea(string texto, ref bool grabandoPrograma, IProgress<(double?, string)> progreso)
        {
            if (texto.StartsWith("Connected to", StringComparison.Ordinal))
            {
                progreso.Report((8, "Placa encontrada. Preparando..."));
            }
            else if (texto.StartsWith("Writing '", StringComparison.Ordinal))
            {
                grabandoPrograma = texto.Contains("acceso.bin", StringComparison.OrdinalIgnoreCase);
                progreso.Report((grabandoPrograma ? 15 : 10, grabandoPrograma ? "Grabando el programa..." : "Grabando el arranque..."));
            }
            else if (grabandoPrograma && texto.StartsWith("Writing at", StringComparison.Ordinal))
            {
                var m = Porcentaje.Match(texto);
                if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var pct))
                {
                    progreso.Report((15 + pct * 0.83, $"Grabando el programa... {pct:0}%"));
                }
            }
            else if (texto.StartsWith("Hard resetting", StringComparison.Ordinal))
            {
                progreso.Report((100, "Reiniciando la placa..."));
            }
        }
    }
}
