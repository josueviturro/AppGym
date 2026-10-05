using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;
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
        private TypedEventHandler<MediaPlayer, object>? _finVideoResultado;

        public AccessDisplayWindow()
        {
            InitializeComponent();

            _dispatcherQueue = DispatcherQueue;

            var windowHandle = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
            _appWindow = AppWindow.GetFromWindowId(windowId);

            SetWindowIcon(windowHandle);

            var rutaVideo = Path.Combine(AppContext.BaseDirectory, "Assets", "LS_Protagonista_Idle.mp4");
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

            var rutaConcedido = Path.Combine(AppContext.BaseDirectory, "Assets", "LS_Acceso_Autorizado.mp4");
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

            var rutaDenegado = Path.Combine(AppContext.BaseDirectory, "Assets", "LS_Acceso_Denegado.mp4");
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
                    // Siempre desde el principio: si no, retoma donde se había pausado.
                    VideoIdle.MediaPlayer.PlaybackSession.Position = TimeSpan.Zero;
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
                RootGrid.Background = new SolidColorBrush(concedido ? ColorConcedido : ColorDenegado);

                // Si hay video para este resultado, reemplaza al ícono animado — el
                // texto (nombre, bienvenida/motivo, subtítulo) se mantiene arriba del video.
                IconoResultado.Visibility = videoDeResultado == null ? Visibility.Visible : Visibility.Collapsed;
                IconoResultado.Text = concedido ? "✅" : "❌";

                var colorResultado = concedido ? BrushConcedido : BrushDenegado;
                TextoResultado.Foreground = colorResultado;
                TextoSubtitulo.Foreground = colorResultado;

                TextoResultado.Text = concedido ? "BIENVENIDO/A" : "ACCESO DENEGADO";
                TextoNombre.Text = concedido && !string.IsNullOrWhiteSpace(nombre) ? nombre : "";
                TextoNombre.Visibility = string.IsNullOrEmpty(TextoNombre.Text) ? Visibility.Collapsed : Visibility.Visible;
                TextoSubtitulo.Text = subtitulo;

                EntradaStoryboard.Begin();

                _timerVolverAIdle?.Stop();
                _timerVolverAIdle = _dispatcherQueue.CreateTimer();
                _timerVolverAIdle.IsRepeating = false;

                if (videoDeResultado != null)
                {
                    // El cartel vuelve a idle cuando termina el video (respeta su duración).
                    // El timer de abajo es solo una red de seguridad por si el video no termina.
                    var reproductor = videoDeResultado.MediaPlayer;
                    if (_finVideoResultado != null) reproductor.MediaEnded -= _finVideoResultado;
                    _finVideoResultado = (_, _) => _dispatcherQueue.TryEnqueue(MostrarIdle);
                    reproductor.MediaEnded += _finVideoResultado;

                    reproductor.PlaybackSession.Position = TimeSpan.Zero;
                    videoDeResultado.Visibility = Visibility.Visible;
                    reproductor.Play();

                    _timerVolverAIdle.Interval = TimeSpan.FromSeconds(15);
                }
                else
                {
                    _timerVolverAIdle.Interval = TimeSpan.FromSeconds(6);
                }

                _timerVolverAIdle.Tick += (_, _) => MostrarIdle();
                _timerVolverAIdle.Start();
            });
        }
    }
}
