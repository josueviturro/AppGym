using System;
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
                line = _port.ReadLine().Trim();
            }
            catch (TimeoutException)
            {
                return;
            }

            if (!line.StartsWith("TAG:", StringComparison.Ordinal)) return;

            var tagId = line.Substring(4).Trim();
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
