using System;
using System.IO;
using System.Text.Json;

namespace Godzilla_Gym
{
    public class SupabaseSettings
    {
        public string Url { get; set; }
        public string AnonKey { get; set; }

        private static SupabaseSettings _instance;

        public static SupabaseSettings Instance => _instance ??= Load();

        private static SupabaseSettings Load()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Services", "supabase.settings.json");

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "Falta 'Services/supabase.settings.json' en la carpeta de salida. Completá Url/AnonKey en Services/supabase.settings.json y recompilá.",
                    path);
            }

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<SupabaseSettings>(json)
                   ?? throw new InvalidOperationException("supabase.settings.json está vacío o mal formado.");
        }
    }
}
