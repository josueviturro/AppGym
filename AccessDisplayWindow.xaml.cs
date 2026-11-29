using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace AppGym
{
    public sealed partial class AccessDisplayWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        private static readonly Color ColorConcedido = Color.FromArgb(255, 21, 128, 61);
        private static readonly Color ColorDenegado = Color.FromArgb(255, 185, 28, 28);

        private readonly AppWindow _appWindow;
        private readonly DispatcherQueue _dispatcherQueue;
        private DispatcherQueueTimer? _timerVolverAIdle;

        // Si el ESP32 deja de mandar teclas (se desconectó a mitad de un DNI, o se
        // perdió el aviso de borrado), lo tipeado desaparece solo de la pantalla.
        private readonly DispatcherQueueTimer _timerBorrarTecleo;

        public AccessDisplayWindow()
        {
            InitializeComponent();

            _dispatcherQueue = DispatcherQueue;

            _timerBorrarTecleo = _dispatcherQueue.CreateTimer();
            _timerBorrarTecleo.IsRepeating = false;
            _timerBorrarTecleo.Interval = TimeSpan.FromSeconds(12);
            _timerBorrarTecleo.Tick += (_, _) => MostrarTecleo("");

            var windowHandle = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
            _appWindow = AppWindow.GetFromWindowId(windowId);

            SetWindowIcon(windowHandle);
            ActualizarNombreGimnasio(AppSettings.Instance.NombreGimnasio);
        }

        public void ActualizarNombreGimnasio(string nombre)
        {
            TxtGimnasio.Text = nombre;
        }

        // Muestra lo que el socio va tipeando ("" lo oculta). Mientras se muestra el
        // resultado de un acceso se ignora: puede llegar tarde el aviso de la última
        // tecla y no tiene que tapar el cartel de concedido/denegado.
        public void MostrarTecleo(string tipeado, bool desdeTecladoPc = false)
        {
            if (ContenidoResultado.Visibility == Visibility.Visible) return;

            // Las instrucciones dependen del teclado que se está usando.
            ChipBorrarUno.Text = desdeTecladoPc ? "−" : "B";
            ChipBorrarTodo.Text = desdeTecladoPc ? "*" : "A";
            ChipIngresar.Text = desdeTecladoPc ? "Enter" : "#";

            _timerBorrarTecleo.Stop();
            if (string.IsNullOrEmpty(tipeado))
            {
                PanelTecleo.Visibility = Visibility.Collapsed;
                TxtInstruccion.Visibility = Visibility.Visible;
                TxtTecleo.Text = "";
                return;
            }

            TxtTecleo.Text = ConPuntosDeMiles(tipeado);
            PanelTecleo.Visibility = Visibility.Visible;
            TxtInstruccion.Visibility = Visibility.Collapsed;
            _timerBorrarTecleo.Start();
        }

        // "30111222" -> "30.111.222" (también mientras se escribe: "3011" -> "3.011").
        private static string ConPuntosDeMiles(string digitos)
        {
            var resultado = new System.Text.StringBuilder();
            for (var i = 0; i < digitos.Length; i++)
            {
                if (i > 0 && (digitos.Length - i) % 3 == 0) resultado.Append('.');
                resultado.Append(digitos[i]);
            }
            return resultado.ToString();
        }

        private void SetWindowIcon(IntPtr windowHandle)
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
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
                // ocupa toda la pantalla del único monitor disponible.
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

                RootGrid.Background = (Brush)Application.Current.Resources["BgAppBrush"];
                ContenidoResultado.Visibility = Visibility.Collapsed;
                ContenidoIdle.Visibility = Visibility.Visible;
            });
        }

        public void MostrarResultado(bool concedido, string nombre, string subtitulo)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                _timerBorrarTecleo.Stop();
                PanelTecleo.Visibility = Visibility.Collapsed;
                TxtInstruccion.Visibility = Visibility.Visible;
                TxtTecleo.Text = "";

                ContenidoIdle.Visibility = Visibility.Collapsed;
                ContenidoResultado.Visibility = Visibility.Visible;
                RootGrid.Background = new SolidColorBrush(concedido ? ColorConcedido : ColorDenegado);

                IconoResultado.Text = concedido ? "✅" : "❌";
                TextoResultado.Text = concedido ? "BIENVENIDO/A" : "ACCESO DENEGADO";
                TextoNombre.Text = concedido && !string.IsNullOrWhiteSpace(nombre) ? nombre : "";
                TextoNombre.Visibility = string.IsNullOrEmpty(TextoNombre.Text) ? Visibility.Collapsed : Visibility.Visible;
                TextoSubtitulo.Text = subtitulo;

                EntradaStoryboard.Begin();

                _timerVolverAIdle?.Stop();
                _timerVolverAIdle = _dispatcherQueue.CreateTimer();
                _timerVolverAIdle.IsRepeating = false;
                _timerVolverAIdle.Interval = TimeSpan.FromSeconds(6);
                _timerVolverAIdle.Tick += (_, _) => MostrarIdle();
                _timerVolverAIdle.Start();
            });
        }
    }
}
