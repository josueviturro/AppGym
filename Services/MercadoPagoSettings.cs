using System;
using System.IO;
using System.Text.Json;

namespace Godzilla_Gym
{
    public class MercadoPagoSettings
    {
        public string AccessToken { get; set; }

        private static MercadoPagoSettings _instance;

        public static MercadoPagoSettings Instance => _instance ??= Load();

        private static MercadoPagoSettings Load()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Services", "mercadopago.settings.json");

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "Falta 'Services/mercadopago.settings.json' en la carpeta de salida. Completá AccessToken en Services/mercadopago.settings.json y recompilá.",
                    path);
            }

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MercadoPagoSettings>(json)
                   ?? throw new InvalidOperationException("mercadopago.settings.json está vacío o mal formado.");
        }
    }
}
