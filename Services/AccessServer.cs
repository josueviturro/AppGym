using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AppGym
{
    public sealed record ResultadoAcceso(bool Concedido, string Nombre, string Mensaje);

    // Servidor HTTP mínimo en la red local para el teclado de acceso (ESP32).
    //
    //   GET /acceso?dni=12345678&clave=XXXX  ->  "OPEN\n<mensaje>" o "DENY\n<mensaje>"
    //   GET /tecla?dni=301&clave=XXXX        ->  "OK"   (lo tipeado hasta ahora, para mostrarlo en pantalla)
    //   GET /ping?clave=XXXX                 ->  "OK"   (el ESP32 lo manda cada 10 s)
    //
    // La primera línea de la respuesta es lo único que el ESP32 necesita leer.
    // Se usa un TcpListener (y no HttpListener) para no necesitar permisos de
    // administrador en la PC del gimnasio.
    public sealed class AccessServer : IDisposable
    {
        // Si el ESP32 no se comunica en este tiempo, se lo considera desconectado.
        private static readonly TimeSpan TiempoSinContacto = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan TiempoMaximoPedido = TimeSpan.FromSeconds(5);

        private readonly TcpListener _listener;
        private readonly string _clave;
        private readonly Func<string, Task<ResultadoAcceso>> _procesarIngreso;
        private readonly CancellationTokenSource _cancelacion = new();

        private DateTime _ultimoContacto = DateTime.MinValue;
        private string? _ipDispositivo;

        // Se dispara (desde otro hilo) con lo que el socio lleva tipeado; "" = se borró.
        public event Action<string>? TecleoRecibido;

        public int Puerto { get; }

        public bool DispositivoConectado => DateTime.Now - _ultimoContacto < TiempoSinContacto;

        public string? IpDispositivo => _ipDispositivo;

        public AccessServer(int puerto, string clave, Func<string, Task<ResultadoAcceso>> procesarIngreso)
        {
            Puerto = puerto;
            _clave = clave;
            _procesarIngreso = procesarIngreso;

            _listener = new TcpListener(IPAddress.Any, puerto);
            _listener.Start(); // tira SocketException si el puerto está ocupado
            _ = AceptarConexionesAsync();

            Logger.Info($"[Teclado] Esperando pedidos en el puerto {puerto} ({string.Join(", ", IpsLocales())}).");
        }

        // Direcciones IPv4 de esta PC en la red local, para configurar el ESP32.
        public static List<string> IpsLocales()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString())
                    .Where(ip => !ip.StartsWith("169.254.", StringComparison.Ordinal))
                    .Distinct()
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        private async Task AceptarConexionesAsync()
        {
            while (!_cancelacion.IsCancellationRequested)
            {
                TcpClient cliente;
                try
                {
                    cliente = await _listener.AcceptTcpClientAsync(_cancelacion.Token);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException ex)
                {
                    if (_cancelacion.IsCancellationRequested) break;
                    Logger.Error("[Teclado] Error al aceptar una conexión", ex);
                    continue;
                }

                _ = Task.Run(() => AtenderAsync(cliente));
            }
        }

        private async Task AtenderAsync(TcpClient cliente)
        {
            using (cliente)
            {
                try
                {
                    var ip = (cliente.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
                    var stream = cliente.GetStream();
                    using var lector = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

                    var pedido = await lector.ReadLineAsync().WaitAsync(TiempoMaximoPedido) ?? "";
                    // El resto de los encabezados no se usa, pero hay que leerlos.
                    string? encabezado;
                    do
                    {
                        encabezado = await lector.ReadLineAsync().WaitAsync(TiempoMaximoPedido);
                    } while (!string.IsNullOrEmpty(encabezado));

                    var (estado, cuerpo) = await ResponderAsync(pedido, ip);

                    var bytes = Encoding.UTF8.GetBytes(cuerpo);
                    var cabecera = $"HTTP/1.1 {estado}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(cabecera));
                    await stream.WriteAsync(bytes);
                }
                catch (Exception ex)
                {
                    Logger.Aviso($"[Teclado] Pedido incompleto o inválido: {ex.Message}");
                }
            }
        }

        private async Task<(string Estado, string Cuerpo)> ResponderAsync(string lineaPedido, string ip)
        {
            // "GET /acceso?dni=123&clave=abc HTTP/1.1"
            var partes = lineaPedido.Split(' ');
            if (partes.Length < 2 || partes[0] != "GET") return ("400 Bad Request", "DENY\nPedido inválido");

            var url = partes[1];
            var signo = url.IndexOf('?');
            var ruta = signo >= 0 ? url[..signo] : url;
            var parametros = LeerParametros(signo >= 0 ? url[(signo + 1)..] : "");

            if (!parametros.TryGetValue("clave", out var clave) || !ClaveCorrecta(clave))
            {
                Logger.Aviso($"[Teclado] Pedido rechazado desde {ip}: clave incorrecta.");
                return ("403 Forbidden", "DENY\nClave incorrecta");
            }

            _ultimoContacto = DateTime.Now;
            if (_ipDispositivo != ip)
            {
                _ipDispositivo = ip;
                Logger.Info($"[Teclado] Teclado conectado desde {ip}.");
            }

            switch (ruta)
            {
                case "/ping":
                    return ("200 OK", "OK");

                case "/tecla":
                    parametros.TryGetValue("dni", out var tipeado);
                    tipeado = (tipeado ?? "").Trim();
                    if (tipeado.Length <= 10 && tipeado.All(char.IsDigit))
                    {
                        try { TecleoRecibido?.Invoke(tipeado); }
                        catch (Exception ex) { Logger.Error("[Teclado] Error al mostrar lo tipeado", ex); }
                    }
                    return ("200 OK", "OK");

                case "/acceso":
                    parametros.TryGetValue("dni", out var dni);
                    dni = (dni ?? "").Trim();
                    if (dni.Length == 0 || dni.Length > 10 || !dni.All(char.IsDigit))
                    {
                        return ("200 OK", "DENY\nDNI inválido");
                    }

                    try
                    {
                        var resultado = await _procesarIngreso(dni).WaitAsync(TiempoMaximoPedido);
                        return ("200 OK", $"{(resultado.Concedido ? "OPEN" : "DENY")}\n{resultado.Mensaje}");
                    }
                    catch (Exception ex)
                    {
                        // Ante cualquier error la puerta queda cerrada.
                        Logger.Error($"[Teclado] Error al procesar el DNI {dni} (la puerta queda cerrada)", ex);
                        return ("200 OK", "DENY\nError interno");
                    }

                default:
                    return ("404 Not Found", "DENY\nRuta desconocida");
            }
        }

        // Comparación en tiempo constante, para no dar pistas sobre la clave.
        private bool ClaveCorrecta(string recibida)
        {
            var a = Encoding.UTF8.GetBytes(recibida);
            var b = Encoding.UTF8.GetBytes(_clave);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
        }

        private static Dictionary<string, string> LeerParametros(string consulta)
        {
            var resultado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var par in consulta.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var igual = par.IndexOf('=');
                var clave = Uri.UnescapeDataString(igual >= 0 ? par[..igual] : par);
                var valor = igual >= 0 ? Uri.UnescapeDataString(par[(igual + 1)..].Replace('+', ' ')) : "";
                resultado[clave] = valor;
            }
            return resultado;
        }

        public void Dispose()
        {
            _cancelacion.Cancel();
            try { _listener.Stop(); } catch { }
            Logger.Info("[Teclado] Servidor detenido.");
        }
    }
}
