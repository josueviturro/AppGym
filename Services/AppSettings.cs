using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace AppGym
{
    // Configuración de la instalación, editable desde la pantalla "Sistema".
    // Se guarda en Documentos\LyonFit\Datos\config.json, al lado de la base de datos.
    public class AppSettings
    {
        public string NombreGimnasio { get; set; } = "Mi gimnasio";

        // Puerto de red donde la app escucha los pedidos del teclado (ESP32).
        public int PuertoTeclado { get; set; } = 8080;

        // Clave compartida con el ESP32: sin ella nadie de la red puede abrir la puerta.
        public string ClaveTeclado { get; set; } = "";

        // Puerto COM del teclado cuando está conectado por cable USB (ej. "COM3").
        // Vacío = solo por Wi-Fi.
        public string? PuertoUsbTeclado { get; set; }

        // Últimos datos usados para programar el teclado por Wi-Fi (para no volver a
        // escribirlos). La contraseña del Wi-Fi NO se guarda: queda solo en la placa.
        public string? WifiNombre { get; set; }
        public string? WifiIpPc { get; set; }

        // Usar el bloque numérico de esta PC (o un numpad USB) como teclado de la puerta.
        public bool TecladoNumericoPc { get; set; }

        // Meses de cuota que suma cada pago.
        public int MesesPorPago { get; set; } = 1;

        private static readonly JsonSerializerOptions Opciones = new() { WriteIndented = true };

        private static string Ruta => Path.Combine(Database.Carpeta, "config.json");

        private static AppSettings? _instance;

        public static AppSettings Instance => _instance ??= Cargar();

        private static AppSettings Cargar()
        {
            AppSettings config;
            try
            {
                config = File.Exists(Ruta)
                    ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Ruta)) ?? new AppSettings()
                    : new AppSettings();
            }
            catch (Exception ex)
            {
                Logger.Error("[Config] No se pudo leer config.json, se usan valores por defecto", ex);
                config = new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(config.ClaveTeclado))
            {
                config.ClaveTeclado = GenerarClave();
                try { config.Guardar(); }
                catch (Exception ex) { Logger.Error("[Config] No se pudo guardar config.json", ex); }
            }

            return config;
        }

        // 10 caracteres sin letras ni números que se confunden (0/O, 1/I/l).
        public static string GenerarClave()
        {
            const string caracteres = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
            var clave = new char[10];
            for (var i = 0; i < clave.Length; i++)
            {
                clave[i] = caracteres[RandomNumberGenerator.GetInt32(caracteres.Length)];
            }
            return new string(clave);
        }

        public void Guardar()
        {
            Directory.CreateDirectory(Database.Carpeta);
            File.WriteAllText(Ruta, JsonSerializer.Serialize(this, Opciones));
        }
    }
}
