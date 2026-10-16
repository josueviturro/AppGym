using System;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace Godzilla_Gym
{
    public class DoorAccessService : IDisposable
    {
        public event Action<string>? TagScanned;

        // Avisa cuando se conecta o se desconecta el Arduino, para que la UI
        // pueda actualizar el indicador sin reiniciar la app.
        public event Action<bool>? ConnectionChanged;

        // El sketch manda una línea "[diag]" cada 2 segundos. Si pasa este tiempo sin
        // recibir nada, se anota en el log (solo se anota: no se reconecta ni se cierra).
        private static readonly TimeSpan SilencioParaAvisar = TimeSpan.FromSeconds(10);

        private readonly SerialPort _port;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly Timer _vigilanteSilencio;
        private volatile bool _conectado;
        private volatile bool _disposed;

        private readonly object _sync = new();
        private DateTime _ultimoDato = DateTime.Now;
        private string _ultimaLinea = "(ninguna)";
        private bool _avisoSilencioDado;

        public bool Conectado => _conectado;

        public DoorAccessService(DispatcherQueue dispatcherQueue)
        {
            _dispatcherQueue = dispatcherQueue;

            // Esto sí puede tirar (falta Services/door.settings.json): ahí no hay
            // nada que reintentar, es un problema de configuración.
            var settings = DoorAccessSettings.Instance;
            _port = new SerialPort(settings.ComPort, settings.BaudRate)
            {
                NewLine = "\n",
            };
            _port.DataReceived += Port_DataReceived;

            IntentarConectar();

            _vigilanteSilencio = new Timer(_ => RevisarSilencio(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }

        private void IntentarConectar()
        {
            if (_disposed || _port.IsOpen) return;

            try
            {
                Log($"Abriendo {_port.PortName} a {_port.BaudRate}...");
                _port.Open();
                Log("Puerto abierto OK");
                lock (_sync) _ultimoDato = DateTime.Now;
                CambiarEstado(true);
            }
            catch (Exception ex)
            {
                // Puerto no disponible todavía (Arduino desconectado, en uso por otro
                // programa, etc.). No se relanza.
                Logger.Error($"[Arduino] No se pudo abrir {_port.PortName}", ex);
                CambiarEstado(false);
            }
        }

        private static void Log(string msg) => Logger.Info($"[Arduino] {msg}");

        private void CambiarEstado(bool conectado)
        {
            if (_conectado == conectado) return;
            _conectado = conectado;
            _dispatcherQueue.TryEnqueue(() => ConnectionChanged?.Invoke(conectado));
        }

        // Anota en el log si el Arduino deja de mandar datos, y cuándo vuelve. Sirve para
        // saber, cuando el lector "deja de leer", si el Arduino se calló (USB colgado o
        // Arduino trabado) o si los datos siguen llegando y el problema está en otro lado.
        private void RevisarSilencio()
        {
            if (_disposed || !_port.IsOpen) return;

            lock (_sync)
            {
                var silencio = DateTime.Now - _ultimoDato;
                if (silencio > SilencioParaAvisar && !_avisoSilencioDado)
                {
                    _avisoSilencioDado = true;
                    Logger.Aviso($"[Arduino] No llegan datos hace {silencio.TotalSeconds:F0} s. Último dato a las {_ultimoDato:HH:mm:ss}: \"{_ultimaLinea}\"");
                }
            }
        }

        // Acumula lo recibido hasta completar una línea. Se usa ReadExisting (lee solo
        // lo que ya llegó) en vez de ReadLine, porque con el CH340 la lectura bloqueante
        // de ReadLine se aborta y se perdían los datos.
        private readonly StringBuilder _buffer = new();

        private void Port_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                string recibido;
                try
                {
                    if (!_port.IsOpen) return;
                    recibido = _port.ReadExisting();
                }
                catch (TimeoutException)
                {
                    return;
                }
                catch (IOException ex)
                {
                    // El CH340 aborta lecturas sueltas (p. ej. cuando el Arduino se reinicia
                    // al abrir el puerto). Si el COM sigue existiendo es un error pasajero:
                    // se ignora y se sigue leyendo. Solo se cierra si el Arduino desapareció.
                    if (Array.IndexOf(SerialPort.GetPortNames(), _port.PortName) >= 0)
                    {
                        Logger.Aviso($"[Arduino] Lectura abortada (se ignora): {ex.Message}");
                        return;
                    }
                    Logger.Error($"[Arduino] El puerto {_port.PortName} ya no existe", ex);
                    CerrarParaReconectar();
                    return;
                }
                catch (InvalidOperationException ex)
                {
                    Logger.Error("[Arduino] Error al leer el puerto", ex);
                    CerrarParaReconectar();
                    return;
                }

                // DataReceived puede dispararse en paralelo: la traba evita que dos
                // lecturas mezclen el buffer.
                lock (_sync)
                {
                    _ultimoDato = DateTime.Now;
                    if (_avisoSilencioDado)
                    {
                        _avisoSilencioDado = false;
                        Log("Volvieron a llegar datos del Arduino.");
                    }

                    _buffer.Append(recibido);

                    int fin;
                    while ((fin = _buffer.ToString().IndexOf('\n')) >= 0)
                    {
                        var line = _buffer.ToString(0, fin).Trim();
                        _buffer.Remove(0, fin + 1);
                        if (line.Length > 0) _ultimaLinea = line;
                        ProcesarLinea(line);
                    }
                }
            }
            catch (Exception ex)
            {
                // Que un error al procesar una línea no corte la lectura de las siguientes.
                Logger.Error("[Arduino] Error al procesar lo recibido", ex);
            }
        }

        private void ProcesarLinea(string line)
        {
            // "TAG:" viene del lector Wiegand y "TAG2:" del lector serie. Por ahora los dos
            // pasan por el mismo control de acceso.
            string tagId;
            if (line.StartsWith("TAG:", StringComparison.Ordinal)) tagId = line.Substring(4).Trim();
            else if (line.StartsWith("TAG2:", StringComparison.Ordinal)) tagId = line.Substring(5).Trim();
            else return;
            if (tagId.Length == 0) return;

            Log($"Tag recibido: {tagId}");
            _dispatcherQueue.TryEnqueue(() => TagScanned?.Invoke(tagId));
        }

        // Cierra el puerto tras un error de lectura/escritura. Ya no hay reintento
        // automático: hay que reiniciar la app para volver a conectar.
        private void CerrarParaReconectar()
        {
            Logger.Aviso("[Arduino] Cerrando puerto por error. Hay que reiniciar la app para volver a conectar.");
            try { if (_port.IsOpen) _port.Close(); } catch { /* ya estaba cerrado */ }
            CambiarEstado(false);
        }

        public Task SendOpenAsync() => SendAsync("OPEN");

        public Task SendDenyAsync() => SendAsync("DENY");

        private Task SendAsync(string comando)
        {
            return Task.Run(() =>
            {
                try
                {
                    if (!_port.IsOpen)
                    {
                        Logger.Aviso($"[Arduino] No se mandó {comando}: el puerto está cerrado.");
                        return;
                    }
                    _port.WriteLine(comando);
                    Log($"Enviado: {comando}");
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
                {
                    Logger.Error($"[Arduino] Error al enviar {comando}", ex);
                    CerrarParaReconectar();
                }
            });
        }

        public void Dispose()
        {
            _disposed = true;
            _vigilanteSilencio.Dispose();
            _port.DataReceived -= Port_DataReceived;
            try { if (_port.IsOpen) _port.Close(); } catch { /* ya estaba cerrado */ }
            _port.Dispose();
            Log("Puerto cerrado (la app se cerró).");
        }
    }
}
