using System;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading.Tasks;

namespace AppGym
{
    // Teclado de acceso (ESP32) conectado por cable USB.
    //
    // Protocolo, una línea por mensaje a 115200 baudios:
    //   ESP32 -> PC:  TECLA:<lo tipeado>   DNI:<dni>   PING
    //   PC -> ESP32:  OPEN   o   DENY   (respuesta a un DNI:)
    //                 ABRIR             (DNI ingresado en el teclado numérico de la PC)
    // Cualquier otra línea (mensajes de arranque del ESP32, "# ...") se ignora.
    public sealed class SerialKeypad : IDisposable
    {
        private static readonly TimeSpan TiempoSinContacto = TimeSpan.FromSeconds(30);

        private readonly SerialPort _puerto;
        private readonly Func<string, Task<ResultadoAcceso>> _procesarIngreso;
        private readonly StringBuilder _buffer = new();
        private readonly object _sync = new();
        private DateTime _ultimoContacto = DateTime.MinValue;
        private volatile bool _cerrado;

        // Se dispara (desde otro hilo) con lo que el socio lleva tipeado; "" = se borró.
        public event Action<string>? TecleoRecibido;

        public string NombrePuerto => _puerto.PortName;

        public bool Abierto => !_cerrado && _puerto.IsOpen;

        public bool DispositivoConectado => Abierto && DateTime.Now - _ultimoContacto < TiempoSinContacto;

        public SerialKeypad(string nombrePuerto, Func<string, Task<ResultadoAcceso>> procesarIngreso)
        {
            _procesarIngreso = procesarIngreso;
            _puerto = new SerialPort(nombrePuerto, 115200)
            {
                NewLine = "\n",
                Encoding = Encoding.ASCII,
                // En las placas ESP32, DTR/RTS están conectados al reinicio y al modo de
                // programación: se dejan apagados para que abrir el puerto no la reinicie.
                DtrEnable = false,
                RtsEnable = false,
                WriteTimeout = 1000,
            };
            _puerto.DataReceived += AlRecibirDatos;
            _puerto.Open(); // tira excepción si el puerto no existe o está en uso
            _ultimoContacto = DateTime.Now;

            Logger.Info($"[Teclado USB] Escuchando en {nombrePuerto}.");
        }

        private void AlRecibirDatos(object sender, SerialDataReceivedEventArgs e)
        {
            string recibido;
            try
            {
                if (!_puerto.IsOpen) return;
                recibido = _puerto.ReadExisting();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
                Logger.Aviso($"[Teclado USB] Error al leer {_puerto.PortName}: {ex.Message}");
                return;
            }

            // Se usa ReadExisting y se arman las líneas a mano: con los chips USB-serie
            // de las placas baratas, ReadLine a veces corta las lecturas.
            lock (_sync)
            {
                _buffer.Append(recibido);
                int fin;
                while ((fin = _buffer.ToString().IndexOf('\n')) >= 0)
                {
                    var linea = _buffer.ToString(0, fin).Trim();
                    _buffer.Remove(0, fin + 1);
                    if (linea.Length > 0) ProcesarLinea(linea);
                }

                // Basura sin saltos de línea (por ejemplo, ruido al arrancar): no acumular.
                if (_buffer.Length > 256) _buffer.Clear();
            }
        }

        private void ProcesarLinea(string linea)
        {
            if (linea == "PING")
            {
                _ultimoContacto = DateTime.Now;
            }
            else if (linea.StartsWith("TECLA:", StringComparison.Ordinal))
            {
                _ultimoContacto = DateTime.Now;
                var tipeado = linea.Substring(6).Trim();
                if (tipeado.Length <= 10 && SoloDigitos(tipeado))
                {
                    try { TecleoRecibido?.Invoke(tipeado); }
                    catch (Exception ex) { Logger.Error("[Teclado USB] Error al mostrar lo tipeado", ex); }
                }
            }
            else if (linea.StartsWith("DNI:", StringComparison.Ordinal))
            {
                _ultimoContacto = DateTime.Now;
                var dni = linea.Substring(4).Trim();
                _ = ResponderAccesoAsync(dni);
            }
            // El resto (mensajes de arranque, "# ...") se ignora.
        }

        private async Task ResponderAccesoAsync(string dni)
        {
            var abrir = false;
            if (dni.Length > 0 && dni.Length <= 10 && SoloDigitos(dni))
            {
                try
                {
                    var resultado = await _procesarIngreso(dni).WaitAsync(TimeSpan.FromSeconds(3));
                    abrir = resultado.Concedido;
                }
                catch (Exception ex)
                {
                    // Ante cualquier error la puerta queda cerrada.
                    Logger.Error($"[Teclado USB] Error al procesar el DNI {dni} (la puerta queda cerrada)", ex);
                }
            }

            try
            {
                if (_puerto.IsOpen) _puerto.WriteLine(abrir ? "OPEN" : "DENY");
            }
            catch (Exception ex)
            {
                Logger.Error($"[Teclado USB] No se pudo responder al ESP32", ex);
            }
        }

        // Pide al ESP32 que abra la puerta (el acceso ya lo validó la app).
        public bool Abrir()
        {
            try
            {
                if (!_puerto.IsOpen) return false;
                _puerto.WriteLine("ABRIR");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("[Teclado USB] No se pudo pedir la apertura al ESP32", ex);
                return false;
            }
        }

        private static bool SoloDigitos(string texto)
        {
            foreach (var c in texto)
            {
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        public void Dispose()
        {
            _cerrado = true;
            _puerto.DataReceived -= AlRecibirDatos;
            try { if (_puerto.IsOpen) _puerto.Close(); } catch { }
            _puerto.Dispose();
            Logger.Info("[Teclado USB] Puerto cerrado.");
        }
    }
}
