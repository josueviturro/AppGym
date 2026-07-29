using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Media.Playback;
using Windows.Media.Core;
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

        private readonly AppWindow _appWindow;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly bool _hayVideoIdle;
        private bool _videoListo;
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
            var areas = DisplayArea.FindAll();

            var actual = DisplayArea.GetFromWindowId(
                Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)),
                DisplayAreaFallback.Primary);

            var diagnostico = $"Monitores detectados: {areas.Count}\n" +
                string.Join("\n", areas.Select(a =>
                    $"  DisplayId {a.DisplayId.Value}: {a.OuterBounds.Width}x{a.OuterBounds.Height} en ({a.OuterBounds.X},{a.OuterBounds.Y}){(a.DisplayId.Value == actual.DisplayId.Value ? "  <- ventana actual" : "")}"));
            TxtDiagnostico.Text = diagnostico;

            if (areas.Count < 2) return;

            var otra = areas.FirstOrDefault(a => a.DisplayId.Value != actual.DisplayId.Value) ?? areas[0];

            _appWindow.Move(new PointInt32(otra.OuterBounds.X, otra.OuterBounds.Y));
            _appWindow.Resize(new SizeInt32(otra.OuterBounds.Width, otra.OuterBounds.Height));

            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.SetBorderAndTitleBar(false, false);
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
            }
        }

        public void MostrarIdle()
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                _timerVolverAIdle?.Stop();
                ContenidoResultado.Visibility = Visibility.Collapsed;

                RootGrid.Background = new SolidColorBrush(ColorIdle);
                IconoResultado.Glyph = "";
                TextoResultado.Text = "";
                TextoSubtitulo.Text = "Acercá tu tag";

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
                ContenidoResultado.Visibility = Visibility.Visible;
                RootGrid.Background = new SolidColorBrush(concedido ? ColorConcedido : ColorDenegado);
                IconoResultado.Glyph = concedido ? "" : "";
                TextoResultado.Text = concedido
                    ? (string.IsNullOrWhiteSpace(nombre) ? "BIENVENIDO/A" : $"BIENVENIDO/A\n{nombre}")
                    : "ACCESO DENEGADO";
                TextoSubtitulo.Text = subtitulo;

                EntradaStoryboard.Begin();

                _timerVolverAIdle?.Stop();
                _timerVolverAIdle = _dispatcherQueue.CreateTimer();
                _timerVolverAIdle.Interval = TimeSpan.FromSeconds(6);
                _timerVolverAIdle.IsRepeating = false;
                _timerVolverAIdle.Tick += (_, _) => MostrarIdle();
                _timerVolverAIdle.Start();
            });
        }
    }
}
