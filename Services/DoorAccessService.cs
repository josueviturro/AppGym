using System;
using System.IO;
using System.IO.Ports;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace Godzilla_Gym
{
    public class DoorAccessService : IDisposable
    {
        public event Action<string>? TagScanned;

        private readonly SerialPort _port;
        private readonly DispatcherQueue _dispatcherQueue;

        public DoorAccessService(DispatcherQueue dispatcherQueue)
        {
            _dispatcherQueue = dispatcherQueue;

            var settings = DoorAccessSettings.Instance;
            _port = new SerialPort(settings.ComPort, settings.BaudRate)
            {
                NewLine = "\n",
            };
            _port.DataReceived += Port_DataReceived;
            _port.Open();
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
                // El puerto se cerró mientras se leía (al cerrar la app o desconectar el Arduino).
                return;
            }
            catch (InvalidOperationException)
            {
                // El puerto ya estaba cerrado.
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

        public Task SendOpenAsync() => SendAsync("OPEN");

        public Task SendDenyAsync() => SendAsync("DENY");

        private Task SendAsync(string comando)
        {
            return Task.Run(() => _port.WriteLine(comando));
        }

        public void Dispose()
        {
            _port.DataReceived -= Port_DataReceived;
            if (_port.IsOpen) _port.Close();
            _port.Dispose();
        }
    }
}
