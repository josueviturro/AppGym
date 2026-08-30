using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Media.Playback;
using Windows.Media.Core;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace Godzilla_Gym
{
    public sealed partial class AccessDisplayWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        private static readonly Color ColorIdle = Color.FromArgb(255, 20, 20, 24);
        private static readonly Color ColorConcedido = Color.FromArgb(255, 20, 130, 60);
        private static readonly Color ColorDenegado = Color.FromArgb(255, 170, 30, 30);
        private static readonly SolidColorBrush BrushConcedido = new(Color.FromArgb(255, 16, 185, 129));
        private static readonly SolidColorBrush BrushDenegado = new(Color.FromArgb(255, 239, 68, 68));

        private readonly AppWindow _appWindow;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly bool _hayVideoIdle;
        private bool _videoListo;
        private readonly bool _hayVideoConcedido;
        private bool _videoConcedidoListo;
        private readonly bool _hayVideoDenegado;
        private bool _videoDenegadoListo;
        private DispatcherQueueTimer? _timerVolverAIdle;

        public AccessDisplayWindow()
        {
            InitializeComponent();

            _dispatcherQueue = DispatcherQueue;

            var windowHandle = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
            _appWindow = AppWindow.GetFromWindowId(windowId);

            SetWindowIcon(windowHandle);

            var rutaVideo = Path.Combine(AppContext.BaseDirectory, "Assets", "idle-loop.mp4");
            _hayVideoIdle = File.Exists(rutaVideo);
            if (_hayVideoIdle)
            {
                // Establece Source para que WinUI inicialice MediaPlayer automáticamente
                VideoIdle.Loaded += (_, _) =>
                {
                    VideoIdle.Source = MediaSource.CreateFromUri(new Uri(rutaVideo));
                    VideoIdle.AutoPlay = false;
                    if (VideoIdle.MediaPlayer != null)
                    {
                        VideoIdle.MediaPlayer.IsLoopingEnabled = true;
                        VideoIdle.MediaPlayer.IsMuted = true;
                        _videoListo = true;

                        // Si en este momento seguimos en estado de espera (nadie escaneó
                        // todavía un tag), el video tiene que quedar visible ya mismo —
                        // si no, recién se vería después del primer ciclo de acceso.
                        if (ContenidoResultado.Visibility == Visibility.Collapsed)
                        {
                            VideoIdle.Visibility = Visibility.Visible;
                        }

                        VideoIdle.MediaPlayer.Play();
                    }
                };
            }

            var rutaConcedido = Path.Combine(AppContext.BaseDirectory, "Assets", "acceso-concedido.mp4");
            _hayVideoConcedido = File.Exists(rutaConcedido);
            if (_hayVideoConcedido)
            {
                VideoConcedido.Loaded += (_, _) =>
                {
                    VideoConcedido.Source = MediaSource.CreateFromUri(new Uri(rutaConcedido));
                    VideoConcedido.AutoPlay = false;
                    if (VideoConcedido.MediaPlayer != null)
                    {
                        // Se reproduce una sola vez y se queda en el último cuadro hasta
                        // que MostrarIdle() lo oculte de nuevo.
                        VideoConcedido.MediaPlayer.IsLoopingEnabled = false;
                        _videoConcedidoListo = true;
                    }
                };
            }

            var rutaDenegado = Path.Combine(AppContext.BaseDirectory, "Assets", "acceso-denegado.mp4");
            _hayVideoDenegado = File.Exists(rutaDenegado);
            if (_hayVideoDenegado)
            {
                VideoDenegado.Loaded += (_, _) =>
                {
                    VideoDenegado.Source = MediaSource.CreateFromUri(new Uri(rutaDenegado));
                    VideoDenegado.AutoPlay = false;
                    if (VideoDenegado.MediaPlayer != null)
                    {
                        VideoDenegado.MediaPlayer.IsLoopingEnabled = false;
                        _videoDenegadoListo = true;
                    }
                };
            }
        }

        private void SetWindowIcon(IntPtr windowHandle)
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Godzilla gym.png");
            if (!File.Exists(iconPath)) return;

            using var original = new System.Drawing.Bitmap(iconPath);
            using var big = new System.Drawing.Bitmap(original, new System.Drawing.Size(256, 256));
            using var small = new System.Drawing.Bitmap(original, new System.Drawing.Size(32, 32));

            var bigIcon = big.GetHicon();
            var smallIcon = small.GetHicon();

            SendMessage(windowHandle, WM_SETICON, (IntPtr)ICON_BIG, bigIcon);
            SendMessage(windowHandle, WM_SETICON, (IntPtr)ICON_SMALL, smallIcon);

            _appWindow.SetIcon(Win32Interop.GetIconIdFromIcon(bigIcon));
        }

        public void PosicionarEnSegundoMonitor()
        {
            try
            {
                var areas = DisplayArea.FindAll();

                var actual = DisplayArea.GetFromWindowId(
                    Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)),
                    DisplayAreaFallback.Primary);

                // OJO: no usar LINQ/foreach sobre "areas" — enumerar este IReadOnlyList
                // proyectado por WinRT tira InvalidCastException en tiempo de ejecución
                // (bug conocido de CsWinRT). Acceder por índice lo evita.
                DisplayArea? otraArea = null;
                for (int i = 0; i < areas.Count; i++)
                {
                    var a = areas[i];
                    if (a.DisplayId.Value != actual.DisplayId.Value)
                    {
                        otraArea = a;
                        break;
                    }
                }

                // Si hay un segundo monitor, la pantalla de acceso se muda ahí; si no,
                // ocupa toda la pantalla del único monitor disponible (antes se quedaba
                // con el tamaño chico por defecto de la ventana y el video no llenaba nada).
                var destino = areas.Count >= 2 ? (otraArea ?? areas[0]) : actual;

                _appWindow.Move(new PointInt32(destino.OuterBounds.X, destino.OuterBounds.Y));
                _appWindow.Resize(new SizeInt32(destino.OuterBounds.Width, destino.OuterBounds.Height));

                if (_appWindow.Presenter is OverlappedPresenter presenter)
                {
                    presenter.SetBorderAndTitleBar(false, false);
                    presenter.IsResizable = false;
                    presenter.IsMaximizable = false;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Error en PosicionarEnSegundoMonitor: " + ex);
            }
        }

        public void MostrarIdle()
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                _timerVolverAIdle?.Stop();
                ContenidoResultado.Visibility = Visibility.Collapsed;
                ContenidoQR.Visibility = Visibility.Collapsed;

                RootGrid.Background = new SolidColorBrush(ColorIdle);
                IconoResultado.Text = "";
                TextoResultado.Text = "";
                TextoSubtitulo.Text = "Acercá tu tag";

                if (_hayVideoConcedido && _videoConcedidoListo)
                {
                    VideoConcedido.MediaPlayer.Pause();
                    VideoConcedido.Visibility = Visibility.Collapsed;
                }
                if (_hayVideoDenegado && _videoDenegadoListo)
                {
                    VideoDenegado.MediaPlayer.Pause();
                    VideoDenegado.Visibility = Visibility.Collapsed;
                }

                if (_hayVideoIdle && _videoListo)
                {
                    VideoIdle.Visibility = Visibility.Visible;
                    VideoIdle.MediaPlayer.Play();
                }
            });
        }

        public void MostrarResultado(bool concedido, string nombre, string subtitulo)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                if (_hayVideoIdle && _videoListo)
                {
                    VideoIdle.MediaPlayer.Pause();
                    VideoIdle.Visibility = Visibility.Collapsed;
                }

                var videoDeResultado = concedido
                    ? (_hayVideoConcedido && _videoConcedidoListo ? VideoConcedido : null)
                    : (_hayVideoDenegado && _videoDenegadoListo ? VideoDenegado : null);
                var otroVideoResultado = concedido ? VideoDenegado : VideoConcedido;

                otroVideoResultado.Visibility = Visibility.Collapsed;
                if (otroVideoResultado.MediaPlayer != null)
                {
                    otroVideoResultado.MediaPlayer.Pause();
                }

                ContenidoResultado.Visibility = Visibility.Visible;
                // Ancla el cartel abajo como "zócalo" sobre el video de acceso — MostrarMensaje()
                // lo centra para su propio caso de uso y hay que restaurarlo acá.
                ContenidoResultado.VerticalAlignment = VerticalAlignment.Bottom;
                RootGrid.Background = new SolidColorBrush(concedido ? ColorConcedido : ColorDenegado);

                // Si hay video para este resultado, reemplaza al ícono animado — el
                // texto (nombre, bienvenida/motivo, subtítulo) se mantiene arriba del video.
                IconoResultado.Visibility = videoDeResultado == null ? Visibility.Visible : Visibility.Collapsed;
                IconoResultado.Text = concedido ? "✅" : "❌";

                var colorResultado = concedido ? BrushConcedido : BrushDenegado;
                TextoResultado.Foreground = colorResultado;
                TextoSubtitulo.Foreground = colorResultado;

                TextoResultado.Text = concedido
                    ? (string.IsNullOrWhiteSpace(nombre) ? "BIENVENIDO/A" : $"BIENVENIDO/A\n{nombre}")
                    : "ACCESO DENEGADO";
                TextoSubtitulo.Text = subtitulo;

                if (videoDeResultado != null)
                {
                    videoDeResultado.MediaPlayer.PlaybackSession.Position = TimeSpan.Zero;
                    videoDeResultado.Visibility = Visibility.Visible;
                    videoDeResultado.MediaPlayer.Play();
                }

                EntradaStoryboard.Begin();

                _timerVolverAIdle?.Stop();
                _timerVolverAIdle = _dispatcherQueue.CreateTimer();
                _timerVolverAIdle.Interval = TimeSpan.FromSeconds(6);
                _timerVolverAIdle.IsRepeating = false;
                _timerVolverAIdle.Tick += (_, _) => MostrarIdle();
                _timerVolverAIdle.Start();
            });
        }

        // Muestra el QR de cobro (PNG en bytes) en el centro de la pantalla y se queda
        // ahí hasta que MostrarMensaje() o MostrarIdle() lo reemplacen.
        public void MostrarQR(byte[] qrPng, string monto)
        {
            _dispatcherQueue.TryEnqueue(async () =>
            {
                _timerVolverAIdle?.Stop();
                ContenidoResultado.Visibility = Visibility.Collapsed;

                if (_hayVideoIdle && _videoListo)
                {
                    VideoIdle.MediaPlayer.Pause();
                    VideoIdle.Visibility = Visibility.Collapsed;
                }
                if (_hayVideoConcedido && _videoConcedidoListo)
                {
                    VideoConcedido.MediaPlayer.Pause();
                    VideoConcedido.Visibility = Visibility.Collapsed;
                }
                if (_hayVideoDenegado && _videoDenegadoListo)
                {
                    VideoDenegado.MediaPlayer.Pause();
                    VideoDenegado.Visibility = Visibility.Collapsed;
                }

                RootGrid.Background = new SolidColorBrush(ColorIdle);
                TextoQRMonto.Text = monto;

                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(qrPng);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);

                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                ImagenQR.Source = bitmap;

                ContenidoQR.Visibility = Visibility.Visible;
            });
        }

        // Pantalla de resultado genérica (pago confirmado / cancelado), independiente
        // de MostrarResultado() que es específico del acceso por tag.
        public void MostrarMensaje(bool positivo, string titulo, string subtitulo, int segundosAntesDeIdle = 6)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                _timerVolverAIdle?.Stop();
                ContenidoQR.Visibility = Visibility.Collapsed;

                if (_hayVideoIdle && _videoListo)
                {
                    VideoIdle.MediaPlayer.Pause();
                    VideoIdle.Visibility = Visibility.Collapsed;
                }
                VideoConcedido.Visibility = Visibility.Collapsed;
                VideoDenegado.Visibility = Visibility.Collapsed;

                ContenidoResultado.Visibility = Visibility.Visible;
                ContenidoResultado.VerticalAlignment = VerticalAlignment.Center;
                RootGrid.Background = new SolidColorBrush(positivo ? ColorConcedido : ColorDenegado);

                IconoResultado.Visibility = Visibility.Visible;
                IconoResultado.Text = positivo ? "✅" : "⏱️";

                var color = positivo ? BrushConcedido : BrushDenegado;
                TextoResultado.Foreground = color;
                TextoSubtitulo.Foreground = color;
                TextoResultado.Text = titulo;
                TextoSubtitulo.Text = subtitulo;

                EntradaStoryboard.Begin();

                _timerVolverAIdle = _dispatcherQueue.CreateTimer();
                _timerVolverAIdle.Interval = TimeSpan.FromSeconds(segundosAntesDeIdle);
                _timerVolverAIdle.IsRepeating = false;
                _timerVolverAIdle.Tick += (_, _) => MostrarIdle();
                _timerVolverAIdle.Start();
            });
        }
    }
}
