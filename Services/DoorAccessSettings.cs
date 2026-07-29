using System;
using System.IO;
using System.Text.Json;

namespace Godzilla_Gym
{
    public class DoorAccessSettings
    {
        public string ComPort { get; set; }
        public int BaudRate { get; set; }

        private static DoorAccessSettings _instance;

        public static DoorAccessSettings Instance => _instance ??= Load();

        private static DoorAccessSettings Load()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Services", "door.settings.json");

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "Falta 'Services/door.settings.json' en la carpeta de salida. Completá el puerto COM del Arduino y recompilá.",
                    path);
            }

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DoorAccessSettings>(json)
                   ?? throw new InvalidOperationException("door.settings.json está vacío o mal formado.");
        }
    }
}
