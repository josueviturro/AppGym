using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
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

        private readonly SerialPort _port;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly Timer _reintentarTimer;
        private volatile bool _conectado;
        private volatile bool _disposed;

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

            // Reintenta solo, cada 5 segundos, si el puerto no está abierto: cubre el
            // Arduino que todavía no estaba enchufado al abrir la app, un corte de USB,
            // o que Windows haya suspendido el puerto. Así no hace falta reiniciar la
            // app ni desconectar/reconectar el cable a mano.
            _reintentarTimer = new Timer(_ => IntentarConectar(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }

        private void IntentarConectar()
        {
            if (_disposed || _port.IsOpen) return;

            try
            {
                _port.Open();
                CambiarEstado(true);
            }
            catch (Exception ex)
            {
                // Puerto no disponible todavía (Arduino desconectado, en uso por otro
                // programa, etc.). No se relanza: el timer vuelve a intentar solo.
                Debug.WriteLine($"DoorAccessService: no se pudo abrir {_port.PortName}: {ex.Message}");
                CambiarEstado(false);
            }
        }

        private void CambiarEstado(bool conectado)
        {
            if (_conectado == conectado) return;
            _conectado = conectado;
            _dispatcherQueue.TryEnqueue(() => ConnectionChanged?.Invoke(conectado));
        }

        private void Port_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            string line;
            try
            {
                if (!_port.IsOpen) return;
                line = _port.ReadLine().Trim();
            }
            catch (TimeoutException)
            {
                return;
            }
            catch (IOException)
            {
                // El Arduino se desconectó o el puerto se cerró mientras se leía.
                CerrarParaReconectar();
                return;
            }
            catch (InvalidOperationException)
            {
                CerrarParaReconectar();
                return;
            }

            // "TAG:" viene del lector Wiegand y "TAG2:" del lector serie. Por ahora los dos
            // pasan por el mismo control de acceso.
            string tagId;
            if (line.StartsWith("TAG:", StringComparison.Ordinal)) tagId = line.Substring(4).Trim();
            else if (line.StartsWith("TAG2:", StringComparison.Ordinal)) tagId = line.Substring(5).Trim();
            else return;
            if (tagId.Length == 0) return;

            _dispatcherQueue.TryEnqueue(() => TagScanned?.Invoke(tagId));
        }

        // Cierra el puerto tras un error de lectura/escritura para que el timer de
        // reintento lo vuelva a abrir solo, en vez de quedar roto hasta reiniciar la app.
        private void CerrarParaReconectar()
        {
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
                    if (!_port.IsOpen) return;
                    _port.WriteLine(comando);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    CerrarParaReconectar();
                }
            });
        }

        public void Dispose()
        {
            _disposed = true;
            _reintentarTimer.Dispose();
            _port.DataReceived -= Port_DataReceived;
            try { if (_port.IsOpen) _port.Close(); } catch { /* ya estaba cerrado */ }
            _port.Dispose();
        }
    }
}
