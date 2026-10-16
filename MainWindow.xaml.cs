using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;


namespace Godzilla_Gym
{

    public sealed partial class MainWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        private readonly AppWindow _appWindow;

        private readonly SemaphoreSlim _dialogoSemaphore = new(1, 1);

        private readonly SocioService? _socioService;
        private readonly PagoService? _pagoService;
        private readonly PlanService? _planService;
        private readonly ProductoService? _productoService;
        private readonly string? _configError;
        private string? _dniCargado;

        private readonly DoorAccessService? _doorAccessService;
        private bool _esperandoTagParaFormulario;
        private bool _esperandoTagParaBuscar;
        private List<Socio> _sociosCache = new();

        private AccessDisplayWindow? _accessDisplayWindow;

        public MainWindow()
        {
            InitializeComponent();

            var windowHandle = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
            _appWindow = AppWindow.GetFromWindowId(windowId);
            _appWindow.Resize(new SizeInt32(1280, 720)); // tamaño inicial cómodo; la ventana es redimensionable y el contenido escala solo

            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.PreferredMinimumWidth = 1280;
                presenter.PreferredMinimumHeight = 720;
            }

            SetWindowIcon(windowHandle);

            try
            {
                _socioService = new SocioService();
                _pagoService = new PagoService();
                _planService = new PlanService();
                _productoService = new ProductoService();
            }
            catch (Exception ex)
            {
                _configError = ex.Message;
            }

            try
            {
                _doorAccessService = new DoorAccessService(DispatcherQueue);
                _doorAccessService.TagScanned += DoorAccessService_TagScanned;
                _doorAccessService.ConnectionChanged += ActualizarEstadoArduino;
                Closed += (_, _) => _doorAccessService?.Dispose();
            }
            catch (Exception ex)
            {
                // Esto solo pasa si falta Services/door.settings.json: ahí sí es un
                // problema de configuración, no de conexión, y no hay nada que reintentar.
                _doorAccessService = null;
                Logger.Error("[Arduino] No se pudo crear el servicio de acceso (¿falta door.settings.json?)", ex);
            }

            ActualizarEstadoArduino(_doorAccessService?.Conectado ?? false);

            AbrirPantallaAcceso();
            Closed += (_, _) => _accessDisplayWindow?.Close();

            BtnNuevoSocio.Click += BtnNuevoSocio_Click;
            BtnEditarDatos.Click += BtnEditarDatos_Click;
            BtnEliminarSocio.Click += BtnEliminarSocio_Click;
            BtnBuscar.Click += BtnBuscar_Click;
            BtnBuscarPorTag.Click += BtnBuscarPorTag_Click;
            AutoBuscar.QuerySubmitted += AutoBuscar_QuerySubmitted;
            AutoBuscar.SuggestionChosen += AutoBuscar_SuggestionChosen;
            AutoHistorial.QuerySubmitted += AutoHistorial_QuerySubmitted;
            AutoHistorial.SuggestionChosen += AutoHistorial_SuggestionChosen;
            BtnCargarConTag.Click += BtnCargarConTag_Click;
            BtnLimpiarFormulario.Click += BtnLimpiarFormulario_Click;
            BtnActualizarPago.Click += BtnActualizarPago_Click;
            BtnProbarAccesoConcedido.Click += BtnProbarAccesoConcedido_Click;
            BtnProbarAccesoDenegado.Click += BtnProbarAccesoDenegado_Click;
            BtnAbrirPantallaAcceso.Click += BtnAbrirPantallaAcceso_Click;
            DpFiltroGanancias.DateChanged += DpFiltroGanancias_DateChanged;
            BtnQuitarFiltroGanancias.Click += BtnQuitarFiltroGanancias_Click;
            BtnEliminarPlan.Click += BtnEliminarPlan_Click;
            BtnAgregarPlan.Click += BtnAgregarPlan_Click;
            BtnCrearProducto.Click += BtnCrearProducto_Click;

            _ = RefreshPlanesAsync();
            BtnExportarSocios.Click += BtnExportarSocios_Click;

            MostrarVacio(HistorialRows, "🔍", "Buscá un socio arriba para ver su historial de pagos.");

            TabFormulario.IsChecked = true;
        }

        // Se llama al arrancar (con el estado actual) y cada vez que el Arduino se
        // conecta o se desconecta, para que el indicador de la barra lateral y el de
        // la columna "Estado del Sistema" siempre reflejen la conexión real.
        private void ActualizarEstadoArduino(bool conectado)
        {
            var color = (SolidColorBrush)Application.Current.Resources[conectado ? "AccentGreenBrush" : "AccentRedBrush"];
            var texto = conectado ? "ARDUINO: CONECTADO" : "ARDUINO: SIN CONEXIÓN";

            DotEstadoArduino.Fill = color;
            TxtEstadoArduino.Text = texto;
            DotEstadoArduino2.Fill = color;
            TxtEstadoArduino2.Text = texto;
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

            // API propia de WinAppSDK: es la que efectivamente actualiza el ícono en la barra de tareas.
            _appWindow.SetIcon(Win32Interop.GetIconIdFromIcon(bigIcon));
        }

        private async void Tab_Checked(object sender, RoutedEventArgs e)
        {
            var checkedTab = (RadioButton)sender;

            FormularioTab.Visibility = checkedTab == TabFormulario ? Visibility.Visible : Visibility.Collapsed;
            SociosTab.Visibility = checkedTab == TabSocios ? Visibility.Visible : Visibility.Collapsed;
            HistorialTab.Visibility = checkedTab == TabHistorial ? Visibility.Visible : Visibility.Collapsed;
            GananciasTab.Visibility = checkedTab == TabGanancias ? Visibility.Visible : Visibility.Collapsed;
            ProductosTab.Visibility = checkedTab == TabProductos ? Visibility.Visible : Visibility.Collapsed;
            RegistroTab.Visibility = checkedTab == TabRegistro ? Visibility.Visible : Visibility.Collapsed;

            if (checkedTab == TabFormulario)
            {
                TxtViewTitle.Text = "FORMULARIO";
                TxtViewSubtitle.Text = "Alta y edición de socios";
            }
            else if (checkedTab == TabSocios)
            {
                TxtViewTitle.Text = "SOCIOS";
                TxtViewSubtitle.Text = "Listado completo de socios registrados";
            }
            else if (checkedTab == TabHistorial)
            {
                TxtViewTitle.Text = "HISTORIAL DE PAGOS";
                TxtViewSubtitle.Text = "Consultá los pagos registrados por socio";
            }
            else if (checkedTab == TabGanancias)
            {
                TxtViewTitle.Text = "GANANCIAS";
                TxtViewSubtitle.Text = "Reporte de ingresos del gimnasio";
            }
            else if (checkedTab == TabProductos)
            {
                TxtViewTitle.Text = "PRODUCTOS";
                TxtViewSubtitle.Text = "Catálogo y venta de productos";
            }
            else if (checkedTab == TabRegistro)
            {
                TxtViewTitle.Text = "REGISTRO";
                TxtViewSubtitle.Text = "Consola de eventos y errores del sistema (se actualiza en vivo)";
                CargarRegistro();
            }

            HeaderSearchPanel.Visibility = (checkedTab == TabFormulario || checkedTab == TabSocios)
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (checkedTab == TabSocios)
            {
                await RefreshSociosAsync();
            }
            else if (checkedTab == TabGanancias)
            {
                await RefreshGananciasAsync();
            }
            else if (checkedTab == TabProductos)
            {
                await RefreshProductosAsync();
            }
        }

        // ---------------------------------------------------------------------
        // Consola de registro (pestaña REGISTRO)
        // ---------------------------------------------------------------------
        private const int MaxEntradasRegistro = 1500;
        private readonly List<string> _entradasRegistro = new();
        private bool _registroSuscripto;

        // Cada entrada empieza con la fecha; las líneas siguientes (por ejemplo el
        // detalle de una excepción) pertenecen a la entrada anterior.
        private static bool EsErrorOAviso(string entrada) =>
            entrada.Contains("[ERROR]", StringComparison.Ordinal) || entrada.Contains("[AVISO]", StringComparison.Ordinal);

        private void CargarRegistro()
        {
            TxtRegistroRuta.Text = $"Archivo: {Logger.ArchivoDeHoy}";
            _entradasRegistro.Clear();

            try
            {
                if (File.Exists(Logger.ArchivoDeHoy))
                {
                    using var stream = new FileStream(Logger.ArchivoDeHoy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream);
                    string? linea;
                    while ((linea = reader.ReadLine()) != null)
                    {
                        var empiezaEntrada = linea.Length > 10 && char.IsDigit(linea[0]) && linea[4] == '-' && linea[7] == '-';
                        if (empiezaEntrada || _entradasRegistro.Count == 0) _entradasRegistro.Add(linea);
                        else _entradasRegistro[^1] += Environment.NewLine + linea;
                    }
                }
            }
            catch (Exception ex)
            {
                _entradasRegistro.Add($"(No se pudo leer el archivo de registro: {ex.Message})");
            }

            if (_entradasRegistro.Count > MaxEntradasRegistro)
                _entradasRegistro.RemoveRange(0, _entradasRegistro.Count - MaxEntradasRegistro);

            if (!_registroSuscripto)
            {
                _registroSuscripto = true;
                Logger.LineaAgregada += linea => DispatcherQueue.TryEnqueue(() => AgregarAlRegistro(linea));
            }

            MostrarRegistro();
        }

        private void AgregarAlRegistro(string entrada)
        {
            _entradasRegistro.Add(entrada);
            if (_entradasRegistro.Count > MaxEntradasRegistro) _entradasRegistro.RemoveAt(0);

            if (RegistroTab.Visibility == Visibility.Visible) MostrarRegistro();
        }

        private void MostrarRegistro()
        {
            var soloErrores = ChkRegistroSoloErrores.IsChecked == true;
            var visibles = soloErrores ? _entradasRegistro.Where(EsErrorOAviso) : _entradasRegistro;
            var texto = string.Join(Environment.NewLine, visibles);

            TxtRegistro.Text = texto.Length > 0
                ? texto
                : (soloErrores ? "Sin errores ni avisos hoy. 👍" : "Todavía no hay eventos registrados hoy.");

            // Bajar al final para ver lo último.
            ScrollRegistro.UpdateLayout();
            ScrollRegistro.ChangeView(null, ScrollRegistro.ScrollableHeight, null, true);
        }

        private void ChkRegistroSoloErrores_Changed(object sender, RoutedEventArgs e)
        {
            if (RegistroTab != null && TxtRegistro != null) MostrarRegistro();
        }

        private void BtnRegistroActualizar_Click(object sender, RoutedEventArgs e) => CargarRegistro();

        private void BtnRegistroCopiar_Click(object sender, RoutedEventArgs e)
        {
            var paquete = new Windows.ApplicationModel.DataTransfer.DataPackage();
            paquete.SetText(TxtRegistro.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(paquete);
        }

        private void BtnRegistroAbrirCarpeta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Logger.Carpeta}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("No se pudo abrir la carpeta de registros", ex);
            }
        }

        private void TxtSoloNumeros_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsDigit(c));
        }

        private void TxtSoloLetras_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsLetter(c) && !char.IsWhiteSpace(c) && c != '-' && c != '\'');
        }

        private void TxtSoloTelefono_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsDigit(c) && c != '+' && c != '-' && c != ' ' && c != '(' && c != ')');
        }

        private void TxtMayusculas_TextChanged(object sender, TextChangedEventArgs e)
        {
            var box = (TextBox)sender;
            var mayuscula = box.Text.ToUpperInvariant();
            if (box.Text == mayuscula) return;

            var seleccion = box.SelectionStart;
            box.Text = mayuscula;
            box.SelectionStart = seleccion;
        }

        private async Task<bool> EnsureServiceReadyAsync()
        {
            if (_socioService != null) return true;

            await ShowErrorAsync(
                "Configuración de Supabase faltante",
                _configError ?? "No se pudo inicializar la conexión con la base de datos.");
            return false;
        }

        private Task ShowErrorAsync(string title, string message)
        {
            Logger.Error($"Mensaje de error mostrado: {title} — {message}");
            return MostrarDialogoAsync(title, message);
        }

        private Task ShowExitoAsync(string mensaje) => MostrarDialogoAsync("Listo", mensaje);

        private async Task MostrarDialogoAsync(string titulo, string mensaje)
        {
            // Solo un ContentDialog puede estar abierto a la vez en WinUI — si dos
            // llamadas se disparan casi juntas (doble click, dos eventos seguidos),
            // este semáforo hace que la segunda espere a que cierre la primera en
            // vez de tirar una excepción.
            await _dialogoSemaphore.WaitAsync();
            try
            {
                var dialog = new ContentDialog
                {
                    Title = titulo,
                    Content = mensaje,
                    CloseButtonText = "Cerrar",
                    XamlRoot = Content.XamlRoot,
                };
                await dialog.ShowAsync();
            }
            finally
            {
                _dialogoSemaphore.Release();
            }
        }

        private async Task MostrarCartelAccesoAsync(string titulo, string mensaje)
        {
            // A diferencia de MostrarDialogoAsync, este cartel es solo para el aviso de
            // acceso (tag no registrado / cuota vencida / concedido): se cierra solo a
            // los 3 segundos si nadie apretó "Cerrar" antes.
            await _dialogoSemaphore.WaitAsync();
            try
            {
                var dialog = new ContentDialog
                {
                    Title = titulo,
                    Content = mensaje,
                    CloseButtonText = "Cerrar",
                    XamlRoot = Content.XamlRoot,
                };

                var timer = DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromSeconds(3);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => dialog.Hide();
                timer.Start();

                try
                {
                    await dialog.ShowAsync();
                }
                finally
                {
                    timer.Stop();
                }
            }
            finally
            {
                _dialogoSemaphore.Release();
            }
        }

        private async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirmar")
        {
            await _dialogoSemaphore.WaitAsync();
            try
            {
                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = message,
                    PrimaryButtonText = primaryButtonText,
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot,
                };
                var result = await dialog.ShowAsync();
                return result == ContentDialogResult.Primary;
            }
            finally
            {
                _dialogoSemaphore.Release();
            }
        }

        // Devuelve null si se canceló, false si eligieron efectivo, true si eligieron transferencia.
        private async Task<bool?> PedirMetodoPagoAsync(string title, string message)
        {
            await _dialogoSemaphore.WaitAsync();
            try
            {
                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = message,
                    PrimaryButtonText = "💵 Efectivo",
                    SecondaryButtonText = "🏦 Transferencia",
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                var result = await dialog.ShowAsync();
                return result switch
                {
                    ContentDialogResult.Primary => false,
                    ContentDialogResult.Secondary => true,
                    _ => null,
                };
            }
            finally
            {
                _dialogoSemaphore.Release();
            }
        }

        private Socio ReadFormToSocio()
        {
            return new Socio
            {
                Dni = TxtDni.Text.Trim(),
                Nombres = TxtNombres.Text.Trim(),
                Apellido = TxtApellido.Text.Trim(),
                FechaNacimiento = DpFechaNacimiento.Date?.DateTime,
                Telefono = TxtTelefono.Text.Trim(),
                ContactoEmergenciaNombre = TxtContactoNombre.Text.Trim(),
                ContactoEmergenciaTelefono = TxtContactoTelefono.Text.Trim(),
                Tag = TxtTag.Text.Trim(),
                Actividad = TxtActividad.Text.Trim(),
                FechaVencimiento = DpVencimiento.Date?.DateTime,
                Arancel = (CmbArancel.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                FechaAlta = DpFechaAlta.Date?.DateTime,
            };
        }

        private void PopulateForm(Socio socio)
        {
            _dniCargado = socio.Dni;
            TxtDni.Text = socio.Dni ?? "";
            TxtNombres.Text = socio.Nombres ?? "";
            TxtApellido.Text = socio.Apellido ?? "";
            DpFechaNacimiento.Date = socio.FechaNacimiento.HasValue ? new DateTimeOffset(socio.FechaNacimiento.Value) : null;
            TxtTelefono.Text = socio.Telefono ?? "";
            TxtContactoNombre.Text = socio.ContactoEmergenciaNombre ?? "";
            TxtContactoTelefono.Text = socio.ContactoEmergenciaTelefono ?? "";
            TxtTag.Text = socio.Tag ?? "";
            TxtActividad.Text = socio.Actividad ?? "";
            DpVencimiento.Date = socio.FechaVencimiento.HasValue ? new DateTimeOffset(socio.FechaVencimiento.Value) : null;

            CmbArancel.SelectedItem = CmbArancel.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Content?.ToString(), socio.Arancel, StringComparison.Ordinal));

            DpFechaAlta.Date = socio.FechaAlta.HasValue ? new DateTimeOffset(socio.FechaAlta.Value) : null;
        }

        private void ClearForm()
        {
            _dniCargado = null;
            TxtDni.Text = "";
            TxtNombres.Text = "";
            TxtApellido.Text = "";
            DpFechaNacimiento.Date = null;
            TxtTelefono.Text = "";
            TxtContactoNombre.Text = "";
            TxtContactoTelefono.Text = "";
            TxtTag.Text = "";
            TxtActividad.Text = "";
            DpVencimiento.Date = null;
            CmbArancel.SelectedItem = null;
            DpFechaAlta.Date = null;
            RbPagoEfectivo.IsChecked = true;
        }

        private async Task RefreshSociosAsync()
        {
            if (!await EnsureServiceReadyAsync()) return;

            MostrarCargando(SociosRows);
            try
            {
                _sociosCache = await _socioService!.GetAllAsync();
                AplicarFiltroSocios();

                var vencidos = _sociosCache.Count(s => !s.FechaVencimiento.HasValue || s.FechaVencimiento.Value.Date < DateTime.Today);
                TxtKpiTotalSocios.Text = _sociosCache.Count.ToString();
                TxtKpiAlDia.Text = (_sociosCache.Count - vencidos).ToString();
                TxtKpiVencidos.Text = vencidos.ToString();
            }
            catch (Exception ex)
            {
                MostrarVacio(SociosRows, "⚠️", "No se pudieron cargar los socios.");
                await ShowErrorAsync("Error al cargar socios", ex.Message);
            }
        }

        private void AplicarFiltroSocios()
        {
            // Evitar ejecución si los controles aún no están inicializados
            if (SociosRows == null || FiltroSociosActivos == null || FiltroSociosNoActivos == null)
                return;

            IEnumerable<Socio> filtrados = _sociosCache;

            if (FiltroSociosActivos?.IsChecked == true)
            {
                filtrados = _sociosCache.Where(s => s.FechaVencimiento.HasValue && s.FechaVencimiento.Value.Date >= DateTime.Today);
            }
            else if (FiltroSociosNoActivos?.IsChecked == true)
            {
                filtrados = _sociosCache.Where(s => !s.FechaVencimiento.HasValue || s.FechaVencimiento.Value.Date < DateTime.Today);
            }

            RenderSociosRows(filtrados.ToList());
        }

        private void FiltroSocios_Checked(object sender, RoutedEventArgs e)
        {
            AplicarFiltroSocios();
        }


        // ---------------------------------------------------------------------
        // Detalles visuales de las tablas: filas alternadas, resaltado al pasar
        // el mouse, mensaje cuando no hay datos e indicador de carga.
        // ---------------------------------------------------------------------
        private static readonly SolidColorBrush FondoFilaAlterna = new(Color.FromArgb(10, 255, 255, 255));
        private static readonly SolidColorBrush FondoFilaHover = new(Color.FromArgb(30, 255, 59, 0));
        private static readonly SolidColorBrush FondoFilaVencida = new(Color.FromArgb(40, 232, 17, 35));

        // fondoFijo (por ejemplo el rojo de los socios vencidos) tiene prioridad sobre
        // el alternado. El fondo transparente hace que toda la fila reaccione al mouse.
        private static void DecorarFila(Panel fila, int indice, Brush? fondoFijo = null)
        {
            Brush fondoBase = fondoFijo ?? (indice % 2 == 1 ? FondoFilaAlterna : new SolidColorBrush(Colors.Transparent));
            fila.Background = fondoBase;
            fila.PointerEntered += (_, _) => fila.Background = FondoFilaHover;
            fila.PointerExited += (_, _) => fila.Background = fondoBase;
        }

        private static void MostrarVacio(Panel contenedor, string icono, string mensaje)
        {
            contenedor.Children.Clear();
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 48, 24, 48), Spacing = 10 };
            panel.Children.Add(new TextBlock { Text = icono, FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.85 });
            panel.Children.Add(new TextBlock
            {
                Text = mensaje,
                FontSize = 15,
                Foreground = (SolidColorBrush)Application.Current.Resources["TextMutedBrush"],
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            });
            contenedor.Children.Add(panel);
        }

        private static void MostrarCargando(Panel contenedor)
        {
            contenedor.Children.Clear();
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 48, 24, 48), Spacing = 12 };
            panel.Children.Add(new ProgressRing
            {
                IsActive = true,
                Width = 36,
                Height = 36,
                Foreground = (SolidColorBrush)Application.Current.Resources["BrandOrangeBrush"],
            });
            panel.Children.Add(new TextBlock
            {
                Text = "Cargando...",
                FontSize = 14,
                Foreground = (SolidColorBrush)Application.Current.Resources["TextMutedBrush"],
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            contenedor.Children.Add(panel);
        }

        private void RenderSociosRows(List<Socio> socios)
        {
            if (SociosRows == null)
                return;

            SociosRows.Children.Clear();

            if (socios.Count == 0)
            {
                var hayFiltro = FiltroSociosActivos?.IsChecked == true || FiltroSociosNoActivos?.IsChecked == true;
                MostrarVacio(SociosRows, "👥", hayFiltro && _sociosCache.Count > 0
                    ? "No hay socios con este filtro."
                    : "Todavía no hay socios cargados.");
                return;
            }

            var indice = 0;
            foreach (var socio in socios)
            {
                var vencido = !socio.FechaVencimiento.HasValue || socio.FechaVencimiento.Value.Date < DateTime.Today;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                DecorarFila(row, indice++, vencido ? FondoFilaVencida : null);
                row.Children.Add(BuildMemberCell(socio, 300));
                row.Children.Add(BuildCell(socio.Dni, 130));
                row.Children.Add(BuildPlanPillCell(socio.Arancel, 170));
                row.Children.Add(BuildPillCell(vencido ? "VENCIDO" : "VIGENTE", positivo: !vencido, 120));
                row.Children.Add(BuildCell(socio.FechaVencimiento?.ToString("dd/MM/yyyy"), 150));
                row.Children.Add(BuildCell(socio.Tag, 120));
                row.Children.Add(BuildEditActionCell(socio, 60));
                SociosRows.Children.Add(row);
            }
        }

        private Border BuildMemberCell(Socio socio, double width)
        {
            var iniciales = string.Concat(
                string.IsNullOrWhiteSpace(socio.Nombres) ? "" : socio.Nombres.Trim()[0].ToString(),
                string.IsNullOrWhiteSpace(socio.Apellido) ? "" : socio.Apellido.Trim()[0].ToString()
            ).ToUpperInvariant();

            var avatar = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(35, 255, 59, 0)),
                BorderBrush = (SolidColorBrush)Application.Current.Resources["BrandOrangeBrush"],
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = iniciales,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (SolidColorBrush)Application.Current.Resources["BrandOrangeBrush"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };

            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(new TextBlock
            {
                Text = $"{socio.Nombres} {socio.Apellido}".Trim(),
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = (SolidColorBrush)Application.Current.Resources["TextPrimaryBrush"],
                TextWrapping = TextWrapping.Wrap,
            });
            if (!string.IsNullOrWhiteSpace(socio.Actividad))
            {
                textos.Children.Add(new TextBlock
                {
                    Text = socio.Actividad,
                    FontSize = 11,
                    Foreground = (SolidColorBrush)Application.Current.Resources["TextMutedBrush"],
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            var contenido = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11 };
            contenido.Children.Add(avatar);
            contenido.Children.Add(textos);

            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = contenido,
            };
        }

        private static Border BuildPlanPillCell(string? plan, double width)
        {
            var pill = new Border
            {
                Background = (SolidColorBrush)Application.Current.Resources["BgInputBrush"],
                BorderBrush = (SolidColorBrush)Application.Current.Resources["BorderColorBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3, 10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(plan) ? "—" : plan,
                    FontSize = 10,
                    Foreground = (SolidColorBrush)Application.Current.Resources["TextMutedBrush"],
                    TextWrapping = TextWrapping.Wrap,
                },
            };

            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = pill,
            };
        }

        private Border BuildEditActionCell(Socio socio, double width)
        {
            var boton = new Button
            {
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                Content = new TextBlock { Text = "🖋️", FontSize = 13 },
            };
            boton.Click += (_, _) =>
            {
                PopulateForm(socio);
                TabFormulario.IsChecked = true;
            };

            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = boton,
            };
        }

        private static Border BuildCell(string? text, double width)
        {
            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = new TextBlock
                {
                    Text = text ?? "",
                    Style = (Style)Application.Current.Resources["TableRowTextStyle"],
                    TextWrapping = TextWrapping.Wrap,
                },
            };
        }

        private static Border BuildBoolCell(bool valor, double width)
        {
            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = new TextBlock
                {
                    Text = valor ? "✅" : "❌",
                    FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            };
        }

        private static Border BuildPillCell(string texto, bool positivo, double width)
        {
            var color = (SolidColorBrush)Application.Current.Resources[positivo ? "AccentGreenBrush" : "AccentRedBrush"];
            var pill = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(35, color.Color.R, color.Color.G, color.Color.B)),
                BorderBrush = color,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3, 10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = texto,
                    FontSize = 10,
                    Foreground = color,
                },
            };

            return new Border
            {
                Width = width,
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = pill,
            };
        }

        private async void BtnNuevoSocio_Click(object sender, RoutedEventArgs e)
        {
            if (!await EnsureServiceReadyAsync()) return;

            var socio = ReadFormToSocio();
            var camposFaltantes = new List<string>();

            if (string.IsNullOrWhiteSpace(socio.Dni)) camposFaltantes.Add("DNI / Documento");
            if (string.IsNullOrWhiteSpace(socio.Nombres)) camposFaltantes.Add("Nombres");
            if (string.IsNullOrWhiteSpace(socio.Apellido)) camposFaltantes.Add("Apellido");
            if (socio.FechaNacimiento is null) camposFaltantes.Add("Fecha de nacimiento");
            if (string.IsNullOrWhiteSpace(socio.Telefono)) camposFaltantes.Add("Teléfono principal");
            if (string.IsNullOrWhiteSpace(socio.ContactoEmergenciaNombre)) camposFaltantes.Add("Contacto de emergencia (nombre)");
            if (string.IsNullOrWhiteSpace(socio.Tag)) camposFaltantes.Add("Tag / Llavero");
            if (string.IsNullOrWhiteSpace(socio.Actividad)) camposFaltantes.Add("Actividad principal");
            if (string.IsNullOrWhiteSpace(socio.Arancel)) camposFaltantes.Add("Plan / Arancel");

            if (camposFaltantes.Count > 0)
            {
                await ShowErrorAsync("Datos incompletos", "Completá los siguientes campos:\n- " + string.Join("\n- ", camposFaltantes));
                return;
            }

            if (!socio.Dni.All(char.IsDigit))
            {
                await ShowErrorAsync("DNI inválido", "El DNI debe contener solo números.");
                return;
            }

            // ---> INICIO DE LA VALIDACIÓN NUEVA <---
            try
            {
                // Buscamos si ya existe un socio con este DNI en la base de datos
                var socioExistente = await _socioService!.GetByDniAsync(socio.Dni);
                if (socioExistente != null)
                {
                    // Si existe, mostramos el error y cortamos la ejecución (return)
                    // Esto evita que se cree el socio y que se envíe el pago.
                    await ShowErrorAsync("Socio ya registrado", $"Ya existe un socio con el DNI {socio.Dni}. Si querés cobrarle una nueva cuota, usá el botón 'Actualizar pago'.");
                    return;
                }
            }
            catch (Exception ex)
            {
                // Si falla la consulta por problemas de conexión, cortamos también
                await ShowErrorAsync("Error al verificar el socio", ex.Message);
                return;
            }
            // ---> FIN DE LA VALIDACIÓN NUEVA <---

            socio.FechaVencimiento ??= DateTime.Today.AddMonths(1);
            socio.FechaAlta = DateTime.Today;

            try
            {
                await _socioService!.CreateAsync(socio);
                await RegistrarPagoSiCorrespondeAsync(socio); // Ahora esto solo se ejecuta si el socio es realmente nuevo
                await ShowExitoAsync($"{socio.Nombres} {socio.Apellido} se guardó correctamente.");
                ClearForm();

                if (TabSocios.IsChecked == true)
                {
                    await RefreshSociosAsync();
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al guardar", ex.Message);
            }
        }

        private async Task RegistrarPagoSiCorrespondeAsync(Socio socio)
        {
            if (_pagoService == null)
            {
                await ShowErrorAsync("Aviso: pago no registrado", "No hay conexión con Supabase, así que este pago no quedó guardado en el historial ni en las ganancias.");
                return;
            }

            var planSeleccionado = (CmbArancel.SelectedItem as ComboBoxItem)?.Tag as Plan;
            if (planSeleccionado == null)
            {
                await ShowErrorAsync("Aviso: pago no registrado", "No se pudo determinar el precio del plan seleccionado. El socio se guardó igual, pero este pago no quedó en el historial ni en las ganancias.");
                return;
            }

            try
            {
                await _pagoService.RegistrarPagoAsync(new Pago
                {
                    SocioDni = socio.Dni,
                    SocioNombre = $"{socio.Nombres} {socio.Apellido}",
                    Arancel = socio.Arancel,
                    Monto = planSeleccionado.Precio,
                    FechaPago = DateTime.Now,
                    FechaVencimientoNueva = socio.FechaVencimiento,
                    Transferencia = RbPagoTransferencia.IsChecked == true,
                });
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Aviso: pago no registrado", $"El socio se guardó, pero no se pudo registrar el pago en el historial: {ex.Message}");
            }
        }

        private async void BtnEditarDatos_Click(object sender, RoutedEventArgs e)
        {
            if (!await EnsureServiceReadyAsync()) return;

            var socio = ReadFormToSocio();
            if (string.IsNullOrWhiteSpace(socio.Dni))
            {
                await ShowErrorAsync("Falta el DNI", "Cargá el DNI del socio que querés editar.");
                return;
            }

            if (!socio.Dni.All(char.IsDigit))
            {
                await ShowErrorAsync("DNI inválido", "El DNI debe contener solo números.");
                return;
            }

            var dniOriginal = _dniCargado ?? socio.Dni;

            try
            {
                await _socioService!.UpdateAsync(dniOriginal, socio);
                _dniCargado = socio.Dni;
                await ShowExitoAsync($"Los datos de {socio.Nombres} {socio.Apellido} se actualizaron correctamente.");
                if (TabSocios.IsChecked == true)
                {
                    await RefreshSociosAsync();
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al editar", ex.Message);
            }
        }

        private async void BtnEliminarSocio_Click(object sender, RoutedEventArgs e)
        {
            if (!await EnsureServiceReadyAsync()) return;

            var dni = _dniCargado ?? TxtDni.Text.Trim();
            if (string.IsNullOrWhiteSpace(dni))
            {
                await ShowErrorAsync("Falta el DNI", "Cargá el DNI del socio que querés eliminar.");
                return;
            }

            var confirmado = await ConfirmAsync("Eliminar socio", $"¿Seguro que querés eliminar al socio con DNI {dni}? Esta acción no se puede deshacer.", "Eliminar");
            if (!confirmado) return;

            try
            {
                await _socioService!.DeleteAsync(dni);
                ClearForm();
                if (TabSocios.IsChecked == true)
                {
                    await RefreshSociosAsync();
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al eliminar", ex.Message);
            }
        }

        private async void BtnBuscar_Click(object sender, RoutedEventArgs e)
        {
            await ActualizarSugerenciasAsync(AutoBuscar.Text, abrirLista: true);
        }

        private async void AutoBuscar_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            if (args.ChosenSuggestion is SocioSuggestion elegido)
            {
                PopulateForm(elegido.Socio);
                return;
            }

            await ActualizarSugerenciasAsync(args.QueryText, abrirLista: true);
        }

        private void AutoBuscar_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is SocioSuggestion elegido)
            {
                PopulateForm(elegido.Socio);
            }
        }

        private async void BtnBuscarPorTag_Click(object sender, RoutedEventArgs e)
        {
            if (_esperandoTagParaBuscar)
            {
                _esperandoTagParaBuscar = false;
                TxtBtnBuscarPorTag.Text = "BUSCAR CON TAG";
                return;
            }

            if (_doorAccessService == null)
            {
                await ShowErrorAsync("Lector no disponible", "El Arduino no está conectado. Conectalo y reiniciá la app para poder buscar con tag.");
                return;
            }

            _esperandoTagParaBuscar = true;
            TxtBtnBuscarPorTag.Text = "ESPERANDO TAG... (TOCAR PARA CANCELAR)";
        }

        private async Task ActualizarSugerenciasAsync(string query, bool abrirLista = false)
        {
            if (!await EnsureServiceReadyAsync()) return;

            query = query?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(query))
            {
                AutoBuscar.ItemsSource = null;
                return;
            }

            try
            {
                var resultados = await _socioService!.SearchAsync(query);
                AutoBuscar.ItemsSource = resultados.Select(s => new SocioSuggestion(s)).ToList();

                if (abrirLista)
                {
                    if (resultados.Count == 0)
                    {
                        await ShowErrorAsync("Sin resultados", $"No se encontró ningún socio para \"{query}\".");
                    }
                    else
                    {
                        AutoBuscar.IsSuggestionListOpen = true;
                    }
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al buscar", ex.Message);
            }
        }

        private async void AutoHistorial_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            if (args.ChosenSuggestion is SocioSuggestion elegido)
            {
                await CargarHistorialAsync(elegido.Socio);
                return;
            }

            await ActualizarSugerenciasHistorialAsync(args.QueryText, abrirLista: true);
        }

        private async void AutoHistorial_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is SocioSuggestion elegido)
            {
                await CargarHistorialAsync(elegido.Socio);
            }
        }

        private async Task ActualizarSugerenciasHistorialAsync(string query, bool abrirLista = false)
        {
            if (!await EnsureServiceReadyAsync()) return;

            query = query?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(query))
            {
                AutoHistorial.ItemsSource = null;
                return;
            }

            try
            {
                var resultados = await _socioService!.SearchAsync(query);
                AutoHistorial.ItemsSource = resultados.Select(s => new SocioSuggestion(s)).ToList();

                if (abrirLista)
                {
                    if (resultados.Count == 0)
                    {
                        await ShowErrorAsync("Sin resultados", $"No se encontró ningún socio para \"{query}\".");
                    }
                    else
                    {
                        AutoHistorial.IsSuggestionListOpen = true;
                    }
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al buscar", ex.Message);
            }
        }

        private async Task CargarHistorialAsync(Socio socio)
        {
            TxtHistorialSocio.Text = $"{socio.Nombres} {socio.Apellido} — DNI {socio.Dni}";
            HistorialRows.Children.Clear();

            if (_pagoService == null)
            {
                await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                return;
            }

            MostrarCargando(HistorialRows);
            try
            {
                var pagos = await _pagoService.GetHistorialPorDniAsync(socio.Dni);
                RenderHistorialRows(pagos);
            }
            catch (Exception ex)
            {
                MostrarVacio(HistorialRows, "⚠️", "No se pudo cargar el historial.");
                await ShowErrorAsync("Error al cargar historial", ex.Message);
            }
        }

        private void RenderHistorialRows(List<Pago> pagos)
        {
            HistorialRows.Children.Clear();

            if (pagos.Count == 0)
            {
                MostrarVacio(HistorialRows, "🧾", "Este socio todavía no tiene pagos registrados.");
                return;
            }

            var indice = 0;
            foreach (var pago in pagos)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                DecorarFila(row, indice++);
                row.Children.Add(BuildCell(pago.FechaPago.ToString("dd/MM/yyyy HH:mm"), 230));
                row.Children.Add(BuildCell(pago.Arancel, 250));
                row.Children.Add(BuildCell(FormatearMonto(pago.Monto), 170));
                row.Children.Add(BuildCell(pago.FechaVencimientoNueva?.ToString("dd/MM/yyyy"), 200));
                row.Children.Add(BuildBoolCell(pago.Transferencia, 150));
                HistorialRows.Children.Add(row);
            }
        }

        private async Task RefreshGananciasAsync()
        {
            if (_pagoService == null)
            {
                await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                return;
            }

            MostrarCargando(GananciasRows);
            try
            {
                var desde = new DateTime(DateTime.Today.Year, 1, 1);
                var pagos = await _pagoService.GetPagosDesdeAsync(desde);

                var hoy = pagos.Where(p => p.FechaPago.Date == DateTime.Today).Sum(p => p.Monto);
                var mes = pagos.Where(p => p.FechaPago.Year == DateTime.Today.Year && p.FechaPago.Month == DateTime.Today.Month).Sum(p => p.Monto);
                var anio = pagos.Sum(p => p.Monto);

                TxtGananciaHoy.Text = FormatearMonto(hoy);
                TxtGananciaMes.Text = FormatearMonto(mes);
                TxtGananciaAnio.Text = FormatearMonto(anio);

                RenderGananciasRows(pagos.OrderByDescending(p => p.FechaPago).Take(50).ToList());
            }
            catch (Exception ex)
            {
                MostrarVacio(GananciasRows, "⚠️", "No se pudieron cargar las ganancias.");
                await ShowErrorAsync("Error al cargar ganancias", ex.Message);
            }
        }

        private void RenderGananciasRows(List<Pago> pagos, string mensajeVacio = "Todavía no hay pagos registrados este año.")
        {
            GananciasRows.Children.Clear();

            if (pagos.Count == 0)
            {
                MostrarVacio(GananciasRows, "💰", mensajeVacio);
                return;
            }

            var indice = 0;
            foreach (var pago in pagos)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                DecorarFila(row, indice++);
                row.Children.Add(BuildCell(pago.FechaPago.ToString("dd/MM/yyyy HH:mm"), 230));
                row.Children.Add(BuildCell(pago.SocioNombre, 210));
                row.Children.Add(BuildCell(pago.Arancel, 250));
                row.Children.Add(BuildCell(FormatearMonto(pago.Monto), 170));
                row.Children.Add(BuildBoolCell(pago.Transferencia, 150));
                GananciasRows.Children.Add(row);
            }
        }

        private async void DpFiltroGanancias_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
        {
            if (args.NewDate is null) return;

            if (_pagoService == null)
            {
                await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                return;
            }

            MostrarCargando(GananciasRows);
            try
            {
                var dia = args.NewDate.Value.DateTime;
                var pagosDelDia = await _pagoService.GetPagosPorDiaAsync(dia);
                RenderGananciasRows(pagosDelDia, $"No hubo pagos el {dia:dd/MM/yyyy}.");
                TxtFiltroGananciasTotal.Text = $"Total del {dia:dd/MM/yyyy}: {FormatearMonto(pagosDelDia.Sum(p => p.Monto))} ({pagosDelDia.Count} pago(s))";
            }
            catch (Exception ex)
            {
                MostrarVacio(GananciasRows, "⚠️", "No se pudieron cargar los pagos de ese día.");
                await ShowErrorAsync("Error al filtrar", ex.Message);
            }
        }

        private async void BtnQuitarFiltroGanancias_Click(object sender, RoutedEventArgs e)
        {
            DpFiltroGanancias.Date = null;
            TxtFiltroGananciasTotal.Text = "";
            await RefreshGananciasAsync();
        }

        private static string FormatearMonto(decimal monto)
        {
            return "$" + monto.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-AR"));
        }

        private async Task RefreshPlanesAsync()
        {
            if (_planService == null) return;

            try
            {
                var planes = await _planService.GetAllAsync();
                var seleccionadoAntes = (CmbArancel.SelectedItem as ComboBoxItem)?.Content?.ToString();

                CmbArancel.Items.Clear();
                foreach (var plan in planes)
                {
                    CmbArancel.Items.Add(new ComboBoxItem
                    {
                        Content = $"{plan.Nombre} ({FormatearMonto(plan.Precio)})",
                        Tag = plan,
                    });
                }

                if (seleccionadoAntes != null)
                {
                    CmbArancel.SelectedItem = CmbArancel.Items
                        .OfType<ComboBoxItem>()
                        .FirstOrDefault(item => string.Equals(item.Content?.ToString(), seleccionadoAntes, StringComparison.Ordinal));
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al cargar planes", ex.Message);
            }
        }

        private async void BtnEliminarPlan_Click(object sender, RoutedEventArgs e)
        {
            var plan = (CmbArancel.SelectedItem as ComboBoxItem)?.Tag as Plan;
            if (plan == null)
            {
                await ShowErrorAsync("Nada seleccionado", "Elegí un plan del combo para poder eliminarlo.");
                return;
            }

            if (_planService == null) return;

            var confirmado = await ConfirmAsync(
                "Eliminar plan",
                $"¿Eliminar el plan \"{plan.Nombre}\"? Esto no afecta a los socios que ya lo tengan cargado, solo deja de estar disponible para altas o pagos nuevos.",
                "Eliminar");
            if (!confirmado) return;

            try
            {
                await _planService.DeleteAsync(plan.Id!.Value);
                await RefreshPlanesAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al eliminar plan", ex.Message);
            }
        }

        private async void BtnAgregarPlan_Click(object sender, RoutedEventArgs e)
        {
            var nombre = TxtNuevoPlanNombre.Text.Trim();
            var precioTexto = TxtNuevoPlanPrecio.Text.Trim();

            if (string.IsNullOrWhiteSpace(nombre) || !decimal.TryParse(precioTexto, out var precio) || precio <= 0)
            {
                await ShowErrorAsync("Datos incompletos", "Completá el nombre y un precio válido (solo números) para el plan nuevo.");
                return;
            }

            if (_planService == null) return;

            try
            {
                await _planService.CreateAsync(new Plan { Nombre = nombre, Precio = precio });
                TxtNuevoPlanNombre.Text = "";
                TxtNuevoPlanPrecio.Text = "";
                await RefreshPlanesAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al agregar plan", ex.Message);
            }
        }

        private async Task RefreshProductosAsync()
        {
            if (_productoService == null)
            {
                await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                return;
            }

            MostrarCargando(ProductosRows);
            try
            {
                var productos = await _productoService.GetAllAsync();
                RenderProductosRows(productos);
            }
            catch (Exception ex)
            {
                MostrarVacio(ProductosRows, "⚠️", "No se pudieron cargar los productos.");
                await ShowErrorAsync("Error al cargar productos", ex.Message);
            }
        }

        private void RenderProductosRows(List<Producto> productos)
        {
            ProductosRows.Children.Clear();

            if (productos.Count == 0)
            {
                MostrarVacio(ProductosRows, "🛒", "Todavía no hay productos. Creá el primero arriba.");
                return;
            }

            var indice = 0;
            foreach (var producto in productos)
            {
                var row = new Grid();
                DecorarFila(row, indice++);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var celdaNombre = BuildCellStretch(producto.Nombre);
                var celdaPrecio = BuildCellStretch(FormatearMonto(producto.Precio));
                var celdaAcciones = BuildProductoAccionesCell(producto);
                Grid.SetColumn(celdaNombre, 0);
                Grid.SetColumn(celdaPrecio, 1);
                Grid.SetColumn(celdaAcciones, 2);

                row.Children.Add(celdaNombre);
                row.Children.Add(celdaPrecio);
                row.Children.Add(celdaAcciones);
                ProductosRows.Children.Add(row);
            }
        }

        private static Border BuildCellStretch(string? text)
        {
            return new Border
            {
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = new TextBlock
                {
                    Text = text ?? "",
                    Style = (Style)Application.Current.Resources["TableRowTextStyle"],
                    TextWrapping = TextWrapping.Wrap,
                },
            };
        }

        private Border BuildProductoAccionesCell(Producto producto)
        {
            var botones = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var btnVender = new Button
            {
                Width = 78,
                Height = 32,
                Padding = new Thickness(0),
                Style = (Style)Application.Current.Resources["AddActionButtonStyle"],
                Content = new TextBlock { Text = "💰 VENDER", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center },
            };
            btnVender.Click += async (_, _) => await VenderProductoAsync(producto);

            var btnEditar = new Button
            {
                Width = 32,
                Height = 32,
                Padding = new Thickness(0),
                Background = (SolidColorBrush)Application.Current.Resources["BgInputBrush"],
                BorderBrush = (SolidColorBrush)Application.Current.Resources["BorderColorBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Content = new TextBlock { Text = "🖋️", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center },
            };
            btnEditar.Click += async (_, _) => await EditarProductoAsync(producto);

            var btnEliminar = new Button
            {
                Width = 32,
                Height = 32,
                Padding = new Thickness(0),
                Background = (SolidColorBrush)Application.Current.Resources["BgInputBrush"],
                BorderBrush = (SolidColorBrush)Application.Current.Resources["BorderColorBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Content = new TextBlock { Text = "❌", FontSize = 12, Foreground = (SolidColorBrush)Application.Current.Resources["AccentRedBrush"], HorizontalAlignment = HorizontalAlignment.Center },
            };
            btnEliminar.Click += async (_, _) => await EliminarProductoAsync(producto);

            botones.Children.Add(btnVender);
            botones.Children.Add(btnEditar);
            botones.Children.Add(btnEliminar);

            return new Border
            {
                Style = (Style)Application.Current.Resources["TableRowCellStyle"],
                Child = botones,
            };
        }

        private async void BtnCrearProducto_Click(object sender, RoutedEventArgs e)
        {
            var nombre = TxtNuevoProductoNombre.Text.Trim();
            var precioTexto = TxtNuevoProductoPrecio.Text.Trim();

            if (string.IsNullOrWhiteSpace(nombre) || !decimal.TryParse(precioTexto, out var precio) || precio <= 0)
            {
                await ShowErrorAsync("Datos incompletos", "Completá el nombre y un precio válido (solo números) para el producto nuevo.");
                return;
            }

            if (_productoService == null) return;

            try
            {
                await _productoService.CreateAsync(new Producto { Nombre = nombre, Precio = precio });
                TxtNuevoProductoNombre.Text = "";
                TxtNuevoProductoPrecio.Text = "";
                await RefreshProductosAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al crear producto", ex.Message);
            }
        }

        private async Task VenderProductoAsync(Producto producto)
        {
            if (_pagoService == null)
            {
                await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                return;
            }

            var metodoPago = await PedirMetodoPagoAsync(
                "Confirmar venta",
                $"¿Registrar la venta de \"{producto.Nombre}\" por {FormatearMonto(producto.Precio)}? Elegí el método de pago:");
            if (metodoPago == null) return;

            try
            {
                await _pagoService.RegistrarPagoAsync(new Pago
                {
                    SocioDni = "PRODUCTO",
                    SocioNombre = "Venta de producto",
                    Arancel = producto.Nombre,
                    Monto = producto.Precio,
                    FechaPago = DateTime.Now,
                    Transferencia = metodoPago.Value,
                });
                await ShowExitoAsync($"Venta de \"{producto.Nombre}\" registrada por {FormatearMonto(producto.Precio)}.");

                if (TabGanancias.IsChecked == true)
                {
                    await RefreshGananciasAsync();
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al registrar la venta", ex.Message);
            }
        }

        private async Task EditarProductoAsync(Producto producto)
        {
            if (_productoService == null) return;

            await _dialogoSemaphore.WaitAsync();
            Producto? editado = null;
            var datosInvalidos = false;
            try
            {
                var txtNombre = new TextBox { PlaceholderText = "Nombre del producto", Text = producto.Nombre };
                var txtPrecio = new TextBox { PlaceholderText = "Precio", Text = producto.Precio.ToString("0") };
                txtPrecio.BeforeTextChanging += (_, args) => args.Cancel = args.NewText.Any(c => !char.IsDigit(c));

                var panel = new StackPanel { Spacing = 12 };
                panel.Children.Add(new TextBlock { Text = "PRODUCTO", Style = (Style)Application.Current.Resources["FieldLabelStyle"] });
                panel.Children.Add(txtNombre);
                panel.Children.Add(new TextBlock { Text = "PRECIO", Style = (Style)Application.Current.Resources["FieldLabelStyle"] });
                panel.Children.Add(txtPrecio);

                var dialog = new ContentDialog
                {
                    Title = "Editar producto",
                    Content = panel,
                    PrimaryButtonText = "Guardar",
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };

                var resultado = await dialog.ShowAsync();
                if (resultado != ContentDialogResult.Primary) return;

                var nombre = txtNombre.Text.Trim();
                if (string.IsNullOrWhiteSpace(nombre) || !decimal.TryParse(txtPrecio.Text.Trim(), out var precio) || precio <= 0)
                {
                    datosInvalidos = true;
                }
                else
                {
                    editado = new Producto { Id = producto.Id, Nombre = nombre, Precio = precio };
                }
            }
            finally
            {
                _dialogoSemaphore.Release();
            }

            if (datosInvalidos)
            {
                await ShowErrorAsync("Datos incompletos", "El nombre y el precio tienen que ser válidos.");
                return;
            }

            if (editado == null) return;

            try
            {
                await _productoService.UpdateAsync(editado);
                await RefreshProductosAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al editar producto", ex.Message);
            }
        }

        private async Task EliminarProductoAsync(Producto producto)
        {
            if (_productoService == null) return;

            var confirmado = await ConfirmAsync(
                "Eliminar producto",
                $"¿Eliminar \"{producto.Nombre}\" del catálogo? Esto no afecta las ventas ya registradas.",
                "Eliminar");
            if (!confirmado) return;

            try
            {
                await _productoService.DeleteAsync(producto.Id!.Value);
                await RefreshProductosAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al eliminar producto", ex.Message);
            }
        }

        private sealed class SocioSuggestion
        {
            public Socio Socio { get; }
            private string Display { get; }

            public SocioSuggestion(Socio socio)
            {
                Socio = socio;
                Display = $"{socio.Dni} — {socio.Nombres} {socio.Apellido}";
            }

            public override string ToString() => Display;
        }

        private async void BtnCargarConTag_Click(object sender, RoutedEventArgs e)
        {
            if (_esperandoTagParaFormulario)
            {
                _esperandoTagParaFormulario = false;
                TxtBtnCargarConTag.Text = "CARGAR CON TAG";
                return;
            }

            if (_doorAccessService == null)
            {
                await ShowErrorAsync("Lector no disponible", "El Arduino no está conectado. Conectalo y reiniciá la app para poder cargar un tag.");
                return;
            }

            _esperandoTagParaFormulario = true;
            TxtBtnCargarConTag.Text = "ESPERANDO TAG... (TOCAR PARA CANCELAR)";
        }

        private async void DoorAccessService_TagScanned(string tagId)
        {
            if (_esperandoTagParaFormulario)
            {
                _esperandoTagParaFormulario = false;
                TxtBtnCargarConTag.Text = "CARGAR CON TAG";
                TxtTag.Text = tagId;
                return;
            }

            if (_esperandoTagParaBuscar)
            {
                _esperandoTagParaBuscar = false;
                TxtBtnBuscarPorTag.Text = "BUSCAR CON TAG";

                if (_socioService == null)
                {
                    await ShowErrorAsync("Configuración de Supabase faltante", _configError ?? "No se pudo inicializar la conexión con la base de datos.");
                    return;
                }

                try
                {
                    var encontrado = await _socioService.GetByTagAsync(tagId);
                    if (encontrado == null)
                    {
                        await ShowErrorAsync("Sin resultados", $"No se encontró ningún socio con el tag \"{tagId}\".");
                        return;
                    }
                    PopulateForm(encontrado);
                }
                catch (Exception ex)
                {
                    await ShowErrorAsync("Error al buscar", ex.Message);
                }
                return;
            }

            Socio? socio = null;

            try
            {
                if (_socioService == null)
                {
                    await _doorAccessService!.SendDenyAsync();
                    _accessDisplayWindow?.MostrarResultado(false, "", "Error de configuración");
                    await MostrarAccesoAsync(concedido: false, socio: null);
                    return;
                }

                socio = await _socioService.GetByTagAsync(tagId);
                var alDia = socio?.FechaVencimiento.HasValue == true && socio.FechaVencimiento.Value.Date >= DateTime.Today;

                if (alDia)
                {
                    await _doorAccessService!.SendOpenAsync();
                }
                else
                {
                    await _doorAccessService!.SendDenyAsync();
                }

                string fechaFormateada = socio?.FechaVencimiento.HasValue == true ? socio.FechaVencimiento.Value.ToString("dd/MM/yyyy") : "Sin fecha";

                var nombreCompleto = socio == null ? "" : $"{socio.Nombres} {socio.Apellido}" 
                ;
                var subtitulo = socio == null ? "Tag no registrado" : alDia ? $"VENCIMIENTO: {fechaFormateada}" : "Cuota vencida";
                Logger.Info($"[Acceso] Tag {tagId}: {(alDia ? "CONCEDIDO" : "DENEGADO")} — {(socio == null ? "tag no registrado" : $"{nombreCompleto}, {subtitulo}")}");
                _accessDisplayWindow?.MostrarResultado(alDia, nombreCompleto, subtitulo);

                await MostrarAccesoAsync(concedido: alDia, socio);
            }
            catch (Exception ex)
            {
                // Ante cualquier falla (Supabase caído, error de red, etc.) la puerta se
                // mantiene cerrada — nunca se abre "por las dudas".
                Logger.Error($"[Acceso] Error al procesar el tag {tagId} (la puerta queda cerrada)", ex);
                try { await _doorAccessService!.SendDenyAsync(); } catch { }
            }
        }

        private async Task MostrarAccesoAsync(bool concedido, Socio? socio)
        {
            var titulo = concedido ? "Acceso concedido" : "Acceso denegado";
            string mensaje;

            if (socio == null)
            {
                mensaje = "Tag no registrado.";
            }
            else if (concedido)
            {
                // La fecha la armamos ACÁ ADENTRO, porque ya sabemos que el socio no es null


                mensaje = $"{socio.Nombres} {socio.Apellido}";
            }
            else
            {
                mensaje = $"{socio.Nombres} {socio.Apellido} — cuota vencida.";
            }

            await MostrarCartelAccesoAsync(titulo, mensaje);
        }

        private void BtnLimpiarFormulario_Click(object sender, RoutedEventArgs e)
        {
            ClearForm();
        }

        private async void BtnActualizarPago_Click(object sender, RoutedEventArgs e)
        {
            if (!await EnsureServiceReadyAsync()) return;

            var dni = _dniCargado ?? TxtDni.Text.Trim();
            if (string.IsNullOrWhiteSpace(dni))
            {
                await ShowErrorAsync("Falta el DNI", "Buscá o cargá un socio antes de actualizar el pago.");
                return;
            }

            var socioActual = await _socioService!.GetByDniAsync(dni);
            if (socioActual is null)
            {
                await ShowErrorAsync("Socio no registrado", "No hay ningún socio registrado con ese DNI. Buscá o dá de alta al socio antes de actualizar el pago.");
                return;
            }

            var arancel = (CmbArancel.SelectedItem as ComboBoxItem)?.Content?.ToString();
            if (string.IsNullOrWhiteSpace(arancel))
            {
                await ShowErrorAsync("Falta el plan", "Seleccioná el Plan / Arancel antes de actualizar el pago.");
                return;
            }

            var vencimientoManual = DpVencimiento.Date?.DateTime.Date;
            var nuevoVencimiento = (vencimientoManual.HasValue && vencimientoManual.Value != socioActual.FechaVencimiento?.Date)
                ? vencimientoManual.Value
                : DateTime.Today.AddMonths(1);

            var confirmado = await ConfirmAsync(
                "Actualizar pago",
                $"¿Confirmás el pago de {arancel}? El vencimiento va a quedar en {nuevoVencimiento:dd/MM/yyyy}.",
                "Confirmar pago");
            if (!confirmado) return;

            try
            {
                await _socioService!.UpdateVencimientoAsync(dni, nuevoVencimiento, arancel);
                DpVencimiento.Date = new DateTimeOffset(nuevoVencimiento);

                await RegistrarPagoSiCorrespondeAsync(new Socio
                {
                    Dni = dni,
                    Nombres = TxtNombres.Text.Trim(),
                    Apellido = TxtApellido.Text.Trim(),
                    Arancel = arancel,
                    FechaVencimiento = nuevoVencimiento,
                });

                if (TabSocios.IsChecked == true)
                {
                    await RefreshSociosAsync();
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al actualizar el pago", ex.Message);
            }
        }

        private void AbrirPantallaAcceso()
        {
            if (_accessDisplayWindow != null)
            {
                _accessDisplayWindow.Activate();
                return;
            }

            try
            {
                _accessDisplayWindow = new AccessDisplayWindow();
                _accessDisplayWindow.Closed += (_, _) => _accessDisplayWindow = null;
                _accessDisplayWindow.Activate();
                _accessDisplayWindow.PosicionarEnSegundoMonitor();
                _accessDisplayWindow.MostrarIdle();
            }
            catch
            {
                // Sin segundo monitor disponible u otro problema al crear la ventana:
                // seguimos sin la pantalla de acceso, no debe romper el resto de la app.
                _accessDisplayWindow = null;
            }
        }

        private void BtnAbrirPantallaAcceso_Click(object sender, RoutedEventArgs e)
        {
            AbrirPantallaAcceso();
        }

        private async void BtnProbarAccesoConcedido_Click(object sender, RoutedEventArgs e)
        {
            if (_accessDisplayWindow == null)
            {
                await ShowErrorAsync("Pantalla no disponible", "No se pudo crear la ventana de acceso (¿hay un segundo monitor conectado?).");
                return;
            }

            var nombre = string.IsNullOrWhiteSpace(TxtNombres.Text) ? "Socio de Prueba" : $"{TxtNombres.Text} {TxtApellido.Text}".Trim();
            string fechaFormateada = DpVencimiento.Date.HasValue
        ? DpVencimiento.Date.Value.ToString("dd/MM/yyyy")
        : "Sin fecha";
            _accessDisplayWindow.MostrarResultado(true, nombre, $"VENCIMIENTO: {fechaFormateada}");
        }

        private async void BtnProbarAccesoDenegado_Click(object sender, RoutedEventArgs e)
        {
            if (_accessDisplayWindow == null)
            {
                await ShowErrorAsync("Pantalla no disponible", "No se pudo crear la ventana de acceso (¿hay un segundo monitor conectado?).");
                return;
            }

            var nombre = string.IsNullOrWhiteSpace(TxtNombres.Text) ? "Socio de Prueba" : $"{TxtNombres.Text} {TxtApellido.Text}".Trim();
            _accessDisplayWindow.MostrarResultado(false, nombre, "Cuota vencida");
        }

        private async void BtnExportarSocios_Click(object sender, RoutedEventArgs e)
        {
            if (!await EnsureServiceReadyAsync()) return;

            try
            {
                var socios = await _socioService!.GetAllAsync();

                var picker = new FileSavePicker();
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                picker.SuggestedFileName = $"socios_{DateTime.Today:yyyy-MM-dd}";
                picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });

                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                File.WriteAllText(file.Path, ConstruirCsv(socios), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

                await ShowExitoAsync($"Se exportaron {socios.Count} socios a \"{file.Name}\".");
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al exportar", ex.Message);
            }
        }

        private static string ConstruirCsv(List<Socio> socios)
        {
            var sb = new StringBuilder();
            sb.AppendLine("DNI,Nombres,Apellido,FechaNacimiento,Telefono,ContactoEmergenciaNombre,ContactoEmergenciaTelefono,Tag,Actividad,FechaVencimiento,Arancel");

            foreach (var s in socios)
            {
                sb.AppendLine(string.Join(",",
                    CsvEscape(s.Dni),
                    CsvEscape(s.Nombres),
                    CsvEscape(s.Apellido),
                    CsvEscape(s.FechaNacimiento?.ToString("dd/MM/yyyy")),
                    CsvEscape(s.Telefono),
                    CsvEscape(s.ContactoEmergenciaNombre),
                    CsvEscape(s.ContactoEmergenciaTelefono),
                    CsvEscape(s.Tag),
                    CsvEscape(s.Actividad),
                    CsvEscape(s.FechaVencimiento?.ToString("dd/MM/yyyy")),
                    CsvEscape(s.Arancel)));
            }

            return sb.ToString();
        }

        private static string CsvEscape(string? valor)
        {
            valor ??= "";
            if (valor.Contains(',') || valor.Contains('"') || valor.Contains('\n'))
            {
                valor = "\"" + valor.Replace("\"", "\"\"") + "\"";
            }
            return valor;
        }
    }
}
