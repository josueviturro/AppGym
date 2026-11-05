using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AppGym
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
        private readonly DispatcherQueueTimer _timerAviso;

        private readonly SocioService _socioService = new();
        private readonly PagoService _pagoService = new();
        private readonly PlanService _planService = new();
        private readonly ProductoService _productoService = new();
        private readonly AccesoService _accesoService = new();

        private AccessServer? _servidorTeclado;
        private readonly DispatcherQueueTimer _timerEstadoTeclado;
        private AccessDisplayWindow? _pantallaAcceso;

        private List<Socio> _socios = new();
        private Socio? _socioSeleccionado;
        private Socio? _socioEnEdicion;      // null en el editor = alta nueva
        private bool _actualizandoLista;     // evita reaccionar a SelectionChanged mientras se recarga una lista


        public MainWindow()
        {
            InitializeComponent();

            var windowHandle = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(windowHandle));
            _appWindow.Resize(new SizeInt32(1360, 800));
            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.PreferredMinimumWidth = 1150;
                presenter.PreferredMinimumHeight = 700;
            }
            SetWindowIcon(windowHandle);
            PintarBarraDeTitulo();

            _timerAviso = DispatcherQueue.CreateTimer();
            _timerAviso.IsRepeating = false;
            _timerAviso.Interval = TimeSpan.FromSeconds(5);
            _timerAviso.Tick += (_, _) => BarraAviso.IsOpen = false;

            TxtNombreGimnasio.Text = AppSettings.Instance.NombreGimnasio;

            // El estado del teclado se revisa cada pocos segundos (el ESP32 avisa con un
            // "ping" periódico; si deja de llegar, se lo muestra desconectado).
            _timerEstadoTeclado = DispatcherQueue.CreateTimer();
            _timerEstadoTeclado.Interval = TimeSpan.FromSeconds(3);
            _timerEstadoTeclado.Tick += (_, _) => ActualizarEstadoTeclado();
            _timerEstadoTeclado.Start();

            IniciarServidorTeclado(avisar: false);
            AbrirPantallaAcceso();

            Closed += (_, _) =>
            {
                _timerEstadoTeclado.Stop();
                _servidorTeclado?.Dispose();
                _pantallaAcceso?.Close();
            };

            // La primera carga se hace cuando la ventana ya está en pantalla, para poder
            // mostrar diálogos de error si algo falla.
            RootGrid.Loaded += RootGrid_Loaded;
        }

        private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
        {
            RootGrid.Loaded -= RootGrid_Loaded;

            FiltroTodos.IsChecked = true;
            TabCatalogoPlanes.IsChecked = true;
            NavSocios.IsChecked = true;

            if (App.ErrorInicioDatos != null)
            {
                await ShowErrorAsync("No se pudo abrir la base de datos",
                    $"{App.ErrorInicioDatos}\n\nRevisá que la carpeta {Database.Carpeta} exista y se pueda escribir.");
            }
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

            // API propia de WinAppSDK: es la que actualiza el ícono en la barra de tareas.
            _appWindow.SetIcon(Win32Interop.GetIconIdFromIcon(bigIcon));
        }

        // Barra de título de Windows con los mismos colores oscuros que la app.
        private void PintarBarraDeTitulo()
        {
            if (!AppWindowTitleBar.IsCustomizationSupported()) return;

            var fondo = Formato.Pincel("BgPanelBrush").Color;
            var hover = Formato.Pincel("BgInputBrush").Color;
            var texto = Formato.Pincel("TextPrimaryBrush").Color;
            var apagado = Formato.Pincel("TextMutedBrush").Color;

            var barra = _appWindow.TitleBar;
            barra.BackgroundColor = fondo;
            barra.InactiveBackgroundColor = fondo;
            barra.ForegroundColor = texto;
            barra.InactiveForegroundColor = apagado;
            barra.ButtonBackgroundColor = fondo;
            barra.ButtonInactiveBackgroundColor = fondo;
            barra.ButtonForegroundColor = texto;
            barra.ButtonInactiveForegroundColor = apagado;
            barra.ButtonHoverBackgroundColor = hover;
            barra.ButtonHoverForegroundColor = texto;
            barra.ButtonPressedBackgroundColor = hover;
            barra.ButtonPressedForegroundColor = texto;
        }

        private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        // =====================================================================
        // Navegación
        // =====================================================================

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PaginaSocios == null || sender is not RadioButton pestaña) return;

            PaginaSocios.Visibility = Vis(pestaña == NavSocios);
            PaginaCaja.Visibility = Vis(pestaña == NavCaja);
            PaginaCatalogo.Visibility = Vis(pestaña == NavCatalogo);
            PaginaSistema.Visibility = Vis(pestaña == NavSistema);

            if (pestaña == NavSocios) RecargarSocios();
            else if (pestaña == NavCaja) RecargarCaja();
            else if (pestaña == NavCatalogo) RecargarCatalogo();
            else if (pestaña == NavSistema) CargarSistema();
        }

        // =====================================================================
        // Diálogos y avisos
        // =====================================================================

        private async Task<ContentDialogResult> MostrarDialogoAsync(ContentDialog dialog)
        {
            // WinUI permite un solo ContentDialog abierto a la vez: si se piden dos
            // casi juntos, el segundo espera a que se cierre el primero.
            await _dialogoSemaphore.WaitAsync();
            try
            {
                dialog.XamlRoot = Content.XamlRoot;

                // El botón principal usa el mismo estilo azul que el resto de la app. Si se lo
                // marca como botón por defecto, WinUI le pone su propio estilo de acento.
                if (!string.IsNullOrEmpty(dialog.PrimaryButtonText))
                {
                    dialog.PrimaryButtonStyle = (Style)Application.Current.Resources["PrimaryActionButtonStyle"];
                    if (dialog.DefaultButton == ContentDialogButton.Primary) dialog.DefaultButton = ContentDialogButton.None;
                }

                return await dialog.ShowAsync();
            }
            finally
            {
                _dialogoSemaphore.Release();
            }
        }

        private Task ShowErrorAsync(string titulo, string mensaje)
        {
            Logger.Error($"Mensaje de error mostrado: {titulo} — {mensaje}");
            return MostrarDialogoAsync(new ContentDialog
            {
                Title = titulo,
                Content = mensaje,
                CloseButtonText = "Cerrar",
            });
        }

        private async Task<bool> ConfirmAsync(string titulo, string mensaje, string textoConfirmar = "Confirmar")
        {
            var resultado = await MostrarDialogoAsync(new ContentDialog
            {
                Title = titulo,
                Content = mensaje,
                PrimaryButtonText = textoConfirmar,
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Close,
            });
            return resultado == ContentDialogResult.Primary;
        }

        // Aviso no bloqueante abajo a la derecha; se cierra solo a los 5 segundos.
        private void MostrarAviso(InfoBarSeverity severidad, string titulo, string mensaje)
        {
            BarraAviso.Severity = severidad;
            BarraAviso.Title = titulo;
            BarraAviso.Message = mensaje;
            BarraAviso.IsOpen = true;
            _timerAviso.Stop();
            _timerAviso.Start();
        }

        // =====================================================================
        // Filtros de los campos de texto
        // =====================================================================

        private void TxtSoloNumeros_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsDigit(c));
        }

        private void TxtSoloLetras_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsLetter(c) && !char.IsWhiteSpace(c) && c != '-' && c != '\'' && c != '.');
        }

        private void TxtSoloTelefono_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        {
            args.Cancel = args.NewText.Any(c => !char.IsDigit(c) && c != '+' && c != '-' && c != ' ' && c != '(' && c != ')');
        }

        // =====================================================================
        // SOCIOS: lista
        // =====================================================================

        private void RecargarSocios(string? seleccionarDni = null)
        {
            try
            {
                _socios = _socioService.GetAll();
            }
            catch (Exception ex)
            {
                _socios = new List<Socio>();
                _ = ShowErrorAsync("Error al cargar socios", ex.Message);
            }

            var alDia = _socios.Count(s => s.AlDia);
            TxtFiltroTodos.Text = $"Todos ({_socios.Count})";
            TxtFiltroAlDia.Text = $"Al día ({alDia})";
            TxtFiltroVencidos.Text = $"Vencidos ({_socios.Count - alDia})";
            TxtResumenSocios.Text = _socios.Count == 1 ? "1 socio" : $"{_socios.Count} socios";

            AplicarFiltroSocios(seleccionarDni ?? _socioSeleccionado?.Dni);
        }

        private void AplicarFiltroSocios(string? seleccionarDni)
        {
            IEnumerable<Socio> filtrados = _socios;
            if (FiltroAlDia.IsChecked == true) filtrados = filtrados.Where(s => s.AlDia);
            else if (FiltroVencidos.IsChecked == true) filtrados = filtrados.Where(s => !s.AlDia);

            var texto = TxtBuscarSocio.Text.Trim();
            if (texto.Length > 0) filtrados = filtrados.Where(s => Coincide(s, texto));

            var items = filtrados.Select(s => new SocioItem(s)).ToList();

            _actualizandoLista = true;
            ListaSocios.ItemsSource = items;
            ListaSocios.SelectedItem = seleccionarDni == null ? null : items.FirstOrDefault(i => i.Socio.Dni == seleccionarDni);
            _actualizandoLista = false;

            TxtListaVacia.Visibility = Vis(items.Count == 0);
            TxtListaVacia.Text = _socios.Count == 0
                ? "Todavía no hay socios.\nCreá el primero con “+ Nuevo socio”."
                : "No hay socios que coincidan.";

            // Si se está editando, no se toca el panel derecho.
            if (PanelEditor.Visibility == Visibility.Visible) return;

            var socio = seleccionarDni == null ? null : _socios.FirstOrDefault(s => s.Dni == seleccionarDni);
            if (socio != null) MostrarFicha(socio);
            else MostrarSinSeleccion();
        }

        // Búsqueda sin distinguir mayúsculas ni acentos.
        private static bool Coincide(Socio socio, string texto)
        {
            var comparador = CultureInfo.InvariantCulture.CompareInfo;
            const CompareOptions opciones = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

            bool Contiene(string? campo) => !string.IsNullOrEmpty(campo) && comparador.IndexOf(campo, texto, opciones) >= 0;

            return Contiene(socio.NombreCompleto)
                   || Contiene($"{socio.Apellido} {socio.Nombres}")
                   || Contiene(socio.Dni);
        }

        private void TxtBuscarSocio_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ListaSocios == null) return;
            AplicarFiltroSocios(_socioSeleccionado?.Dni);
        }

        private void FiltroSocios_Checked(object sender, RoutedEventArgs e)
        {
            if (ListaSocios == null || TxtBuscarSocio == null) return;
            AplicarFiltroSocios(_socioSeleccionado?.Dni);
        }

        private async void ListaSocios_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_actualizandoLista) return;
            if (ListaSocios.SelectedItem is not SocioItem item) return;

            if (PanelEditor.Visibility == Visibility.Visible)
            {
                var descartar = await ConfirmAsync("Descartar cambios", "Estás cargando o editando un socio. ¿Descartar los cambios?", "Descartar");
                if (!descartar)
                {
                    _actualizandoLista = true;
                    ListaSocios.SelectedItem = null;
                    _actualizandoLista = false;
                    return;
                }
            }

            MostrarFicha(item.Socio);
        }

        private void SeleccionarSocio(Socio socio)
        {
            NavSocios.IsChecked = true;
            TxtBuscarSocio.Text = "";
            FiltroTodos.IsChecked = true;
            PanelEditor.Visibility = Visibility.Collapsed;
            RecargarSocios(socio.Dni);
        }

        private async void BtnExportarSocios_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var socios = _socioService.GetAll();

                var picker = new FileSavePicker();
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                picker.SuggestedFileName = $"socios_{DateTime.Today:yyyy-MM-dd}";
                picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });

                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                File.WriteAllText(file.Path, ConstruirCsv(socios), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                MostrarAviso(InfoBarSeverity.Success, "Exportación lista", $"Se exportaron {socios.Count} socios a \"{file.Name}\".");
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al exportar", ex.Message);
            }
        }

        private static string ConstruirCsv(List<Socio> socios)
        {
            var sb = new StringBuilder();
            sb.AppendLine("DNI,Nombres,Apellido,FechaNacimiento,Telefono,ContactoEmergenciaNombre,ContactoEmergenciaTelefono,Actividad,FechaVencimiento,Plan,FechaAlta");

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
                    CsvEscape(s.Actividad),
                    CsvEscape(s.FechaVencimiento?.ToString("dd/MM/yyyy")),
                    CsvEscape(s.Arancel),
                    CsvEscape(s.FechaAlta?.ToString("dd/MM/yyyy"))));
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

        // =====================================================================
        // SOCIOS: ficha
        // =====================================================================

        private void MostrarSinSeleccion()
        {
            _socioSeleccionado = null;
            PanelSinSeleccion.Visibility = Visibility.Visible;
            PanelFicha.Visibility = Visibility.Collapsed;
            PanelEditor.Visibility = Visibility.Collapsed;
        }

        private void MostrarFicha(Socio socio)
        {
            _socioSeleccionado = socio;
            PanelSinSeleccion.Visibility = Visibility.Collapsed;
            PanelEditor.Visibility = Visibility.Collapsed;
            PanelFicha.Visibility = Visibility.Visible;

            FichaIniciales.Text = Formato.Iniciales(socio);
            FichaNombre.Text = socio.NombreCompleto;
            FichaSubtitulo.Text = $"DNI {socio.Dni}  ·  ingresa tipeando este número en el teclado";
            Formato.Pastilla(FichaEstado, FichaEstadoTexto, socio.AlDia, socio.AlDia ? "Al día" : "Vencido");

            FichaNacimiento.Text = Formato.Fecha(socio.FechaNacimiento) + Formato.Edad(socio.FechaNacimiento);
            FichaTelefono.Text = Formato.Texto(socio.Telefono);
            FichaContacto.Text = Formato.Texto(socio.ContactoEmergenciaNombre);
            FichaContactoTelefono.Text = Formato.Texto(socio.ContactoEmergenciaTelefono);

            FichaActividad.Text = Formato.Texto(socio.Actividad);
            FichaPlan.Text = Formato.Texto(socio.Arancel);
            FichaVencimiento.Text = Formato.Fecha(socio.FechaVencimiento);
            FichaVencimientoDetalle.Text = Formato.EstadoVencimiento(socio.FechaVencimiento);
            FichaAlta.Text = Formato.Fecha(socio.FechaAlta);

            try
            {
                var pagos = _pagoService.GetHistorialPorDni(socio.Dni).Select(p => new PagoItem(p)).ToList();
                ListaHistorial.ItemsSource = pagos;
                ListaHistorial.Visibility = Vis(pagos.Count > 0);
                TxtHistorialVacio.Visibility = Vis(pagos.Count == 0);

                var accesos = _accesoService.GetUltimosPorDni(socio.Dni, 15).Select(a => new AccesoItem(a)).ToList();
                ListaAccesos.ItemsSource = accesos;
                ListaAccesos.Visibility = Vis(accesos.Count > 0);
                TxtAccesosVacio.Visibility = Vis(accesos.Count == 0);
            }
            catch (Exception ex)
            {
                Logger.Error("Error al cargar el historial del socio", ex);
            }
        }

        private async void BtnEliminarSocio_Click(object sender, RoutedEventArgs e)
        {
            var socio = _socioSeleccionado;
            if (socio == null) return;

            var confirmado = await ConfirmAsync("Eliminar socio",
                $"¿Eliminar a {socio.NombreCompleto} (DNI {socio.Dni})? Sus pagos quedan registrados en la caja.", "Eliminar");
            if (!confirmado) return;

            try
            {
                _socioService.Delete(socio.Dni);
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al eliminar", ex.Message);
                return;
            }

            _socioSeleccionado = null;
            RecargarSocios();
            MostrarAviso(InfoBarSeverity.Informational, "Socio eliminado", socio.NombreCompleto);
        }

        private async void BtnCobrarCuota_Click(object sender, RoutedEventArgs e)
        {
            var socio = _socioSeleccionado;
            if (socio == null) return;

            List<Plan> planes;
            try
            {
                planes = _planService.GetAll();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al cargar los planes", ex.Message);
                return;
            }

            if (planes.Count == 0)
            {
                await ShowErrorAsync("No hay planes", "Primero creá al menos un plan en “Planes y productos”.");
                return;
            }

            // Si todavía está al día, la cuota nueva arranca cuando termina la actual
            // (no pierde los días que le quedaban); si está vencido, arranca hoy.
            var meses = Math.Max(1, AppSettings.Instance.MesesPorPago);
            var desde = socio.AlDia ? socio.FechaVencimiento!.Value.Date : DateTime.Today;

            var cmbPlan = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Elegí un plan" };
            CargarPlanesEnCombo(cmbPlan, planes, socio.Arancel);

            var dpVencimiento = new CalendarDatePicker
            {
                Date = new DateTimeOffset(desde.AddMonths(meses)),
                DateFormat = "{day.integer(2)}/{month.integer(2)}/{year.full}",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            var estiloTab = (Style)Application.Current.Resources["TabButtonStyle"];
            var rbEfectivo = new RadioButton { Content = "Efectivo", GroupName = "MedioCobro", IsChecked = true, Style = estiloTab, HorizontalAlignment = HorizontalAlignment.Stretch };
            var rbTransferencia = new RadioButton { Content = "Transferencia", GroupName = "MedioCobro", Style = estiloTab, HorizontalAlignment = HorizontalAlignment.Stretch };

            var txtTotal = new TextBlock { Style = (Style)Application.Current.Resources["SectionHeaderStyle"] };
            void ActualizarTotal() =>
                txtTotal.Text = (cmbPlan.SelectedItem as ComboBoxItem)?.Tag is Plan p ? $"Total a cobrar: {Formato.Monto(p.Precio)}" : "";
            cmbPlan.SelectionChanged += (_, _) => ActualizarTotal();
            ActualizarTotal();

            var medios = new Grid { ColumnSpacing = 8 };
            medios.ColumnDefinitions.Add(new ColumnDefinition());
            medios.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(rbTransferencia, 1);
            medios.Children.Add(rbEfectivo);
            medios.Children.Add(rbTransferencia);

            var panel = new StackPanel { Spacing = 14, MinWidth = 380 };
            panel.Children.Add(Campo("Plan", cmbPlan));
            panel.Children.Add(Campo("Nuevo vencimiento", dpVencimiento));
            panel.Children.Add(Campo("Medio de pago", medios));
            panel.Children.Add(txtTotal);

            var resultado = await MostrarDialogoAsync(new ContentDialog
            {
                Title = $"Cobrar cuota — {socio.NombreCompleto}",
                Content = panel,
                PrimaryButtonText = "Cobrar",
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Primary,
            });
            if (resultado != ContentDialogResult.Primary) return;

            if ((cmbPlan.SelectedItem as ComboBoxItem)?.Tag is not Plan plan)
            {
                await ShowErrorAsync("Falta el plan", "Elegí un plan para registrar el cobro.");
                return;
            }

            var vencimiento = dpVencimiento.Date?.DateTime.Date ?? desde.AddMonths(meses);

            try
            {
                _socioService.UpdateVencimiento(socio.Dni, vencimiento, plan.Nombre);
                _pagoService.Registrar(new Pago
                {
                    SocioDni = socio.Dni,
                    SocioNombre = socio.NombreCompleto,
                    Arancel = plan.Nombre,
                    Monto = plan.Precio,
                    FechaPago = DateTime.Now,
                    FechaVencimientoNueva = vencimiento,
                    Transferencia = rbTransferencia.IsChecked == true,
                });
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al registrar el cobro", ex.Message);
                return;
            }

            RecargarSocios(socio.Dni);
            MostrarAviso(InfoBarSeverity.Success, "Cobro registrado",
                $"{socio.NombreCompleto}: {Formato.Monto(plan.Precio)}. Vence el {vencimiento:dd/MM/yyyy}.");
        }

        private static StackPanel Campo(string etiqueta, FrameworkElement control)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = etiqueta, Style = (Style)Application.Current.Resources["FieldLabelStyle"] });
            panel.Children.Add(control);
            return panel;
        }

        // Carga los planes en un combo y deja seleccionado el que coincide con el plan
        // actual del socio. También reconoce el formato viejo "Nombre ($precio)".
        private static void CargarPlanesEnCombo(ComboBox combo, List<Plan> planes, string? planActual)
        {
            combo.Items.Clear();
            ComboBoxItem? seleccionado = null;
            foreach (var plan in planes)
            {
                var item = new ComboBoxItem { Content = $"{plan.Nombre} — {Formato.Monto(plan.Precio)}", Tag = plan };
                combo.Items.Add(item);

                if (!string.IsNullOrWhiteSpace(planActual)
                    && (string.Equals(plan.Nombre, planActual, StringComparison.OrdinalIgnoreCase)
                        || planActual.StartsWith(plan.Nombre + " (", StringComparison.OrdinalIgnoreCase)))
                {
                    seleccionado = item;
                }
            }
            combo.SelectedItem = seleccionado;
        }

        // =====================================================================
        // SOCIOS: alta y edición
        // =====================================================================

        private async void BtnNuevoSocio_Click(object sender, RoutedEventArgs e)
        {
            await AbrirEditorAsync(null);
        }

        private async void BtnEditarSocio_Click(object sender, RoutedEventArgs e)
        {
            if (_socioSeleccionado != null) await AbrirEditorAsync(_socioSeleccionado);
        }

        private async Task AbrirEditorAsync(Socio? socio)
        {
            List<Plan> planes;
            try
            {
                planes = _planService.GetAll();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al cargar los planes", ex.Message);
                return;
            }

            var esNuevo = socio == null;
            if (esNuevo && planes.Count == 0)
            {
                await ShowErrorAsync("No hay planes", "Antes de dar de alta socios, creá al menos un plan en “Planes y productos”.");
                return;
            }

            _socioEnEdicion = socio;

            TxtEditorTitulo.Text = esNuevo ? "Nuevo socio" : $"Editar: {socio!.NombreCompleto}";
            TxtDni.Text = socio?.Dni ?? "";
            TxtNombres.Text = socio?.Nombres ?? "";
            TxtApellido.Text = socio?.Apellido ?? "";
            DpFechaNacimiento.Date = AOffset(socio?.FechaNacimiento);
            TxtTelefono.Text = socio?.Telefono ?? "";
            TxtContactoNombre.Text = socio?.ContactoEmergenciaNombre ?? "";
            TxtContactoTelefono.Text = socio?.ContactoEmergenciaTelefono ?? "";
            TxtActividad.Text = socio?.Actividad ?? "";
            DpVencimiento.Date = AOffset(socio?.FechaVencimiento);
            DpVencimiento.PlaceholderText = esNuevo ? "Automático: en un mes" : "Sin fecha";
            CargarPlanesEnCombo(CmbPlanSocio, planes, socio?.Arancel);

            // El medio de pago y la nota solo aplican al alta, que registra el primer pago.
            TxtLabelPlan.Text = esNuevo ? "Plan *" : "Plan";
            PanelMedioPago.Visibility = Vis(esNuevo);
            TxtNotaAlta.Visibility = Vis(esNuevo);
            RbPagoEfectivo.IsChecked = true;

            PanelSinSeleccion.Visibility = Visibility.Collapsed;
            PanelFicha.Visibility = Visibility.Collapsed;
            PanelEditor.Visibility = Visibility.Visible;
            TxtDni.Focus(FocusState.Programmatic);
        }

        private static DateTimeOffset? AOffset(DateTime? fecha) => fecha.HasValue ? new DateTimeOffset(fecha.Value.Date) : null;

        private void BtnCancelarEdicion_Click(object sender, RoutedEventArgs e)
        {
            PanelEditor.Visibility = Visibility.Collapsed;
            _socioEnEdicion = null;

            if (_socioSeleccionado != null) MostrarFicha(_socioSeleccionado);
            else MostrarSinSeleccion();
        }

        private async void BtnGuardarSocio_Click(object sender, RoutedEventArgs e)
        {
            var esNuevo = _socioEnEdicion == null;
            var plan = (CmbPlanSocio.SelectedItem as ComboBoxItem)?.Tag as Plan;

            var socio = new Socio
            {
                Dni = TxtDni.Text.Trim(),
                Nombres = TxtNombres.Text.Trim(),
                Apellido = TxtApellido.Text.Trim(),
                FechaNacimiento = DpFechaNacimiento.Date?.DateTime.Date,
                Telefono = TxtTelefono.Text.Trim(),
                ContactoEmergenciaNombre = TxtContactoNombre.Text.Trim(),
                ContactoEmergenciaTelefono = TxtContactoTelefono.Text.Trim(),
                Actividad = TxtActividad.Text.Trim(),
                FechaVencimiento = DpVencimiento.Date?.DateTime.Date,
                Arancel = plan?.Nombre ?? _socioEnEdicion?.Arancel,
                FechaAlta = _socioEnEdicion?.FechaAlta ?? DateTime.Today,
            };

            var faltantes = new List<string>();
            if (string.IsNullOrWhiteSpace(socio.Dni)) faltantes.Add("DNI");
            if (string.IsNullOrWhiteSpace(socio.Nombres)) faltantes.Add("Nombres");
            if (string.IsNullOrWhiteSpace(socio.Apellido)) faltantes.Add("Apellido");
            if (esNuevo && plan == null) faltantes.Add("Plan");

            if (faltantes.Count > 0)
            {
                await ShowErrorAsync("Datos incompletos", "Completá: " + string.Join(", ", faltantes) + ".");
                return;
            }

            try
            {
                if (esNuevo)
                {
                    socio.FechaVencimiento ??= DateTime.Today.AddMonths(Math.Max(1, AppSettings.Instance.MesesPorPago));
                    _socioService.Create(socio);
                    _pagoService.Registrar(new Pago
                    {
                        SocioDni = socio.Dni,
                        SocioNombre = socio.NombreCompleto,
                        Arancel = plan!.Nombre,
                        Monto = plan.Precio,
                        FechaPago = DateTime.Now,
                        FechaVencimientoNueva = socio.FechaVencimiento,
                        Transferencia = RbPagoTransferencia.IsChecked == true,
                    });
                }
                else
                {
                    _socioService.Update(_socioEnEdicion!.Dni, socio);
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("No se pudo guardar", ex.Message);
                return;
            }

            _socioEnEdicion = null;
            PanelEditor.Visibility = Visibility.Collapsed;
            TxtBuscarSocio.Text = "";
            FiltroTodos.IsChecked = true;
            RecargarSocios(socio.Dni);

            MostrarAviso(InfoBarSeverity.Success,
                esNuevo ? "Socio dado de alta" : "Cambios guardados",
                esNuevo ? $"{socio.NombreCompleto}. Pago registrado: {Formato.Monto(plan!.Precio)}." : socio.NombreCompleto);
        }

        // =====================================================================
        // Teclado de acceso (ESP32) y control de acceso por DNI
        // =====================================================================

        // Lo llama el servidor del teclado desde otro hilo: la decisión se toma en el
        // hilo de la interfaz, que es donde se actualizan la pantalla y los avisos.
        private Task<ResultadoAcceso> ProcesarIngresoDesdeTecladoAsync(string dni)
        {
            var resultado = new TaskCompletionSource<ResultadoAcceso>();
            var encolado = DispatcherQueue.TryEnqueue(() =>
            {
                try { resultado.SetResult(ProcesarIngreso(dni)); }
                catch (Exception ex) { resultado.SetException(ex); }
            });
            if (!encolado) resultado.SetResult(new ResultadoAcceso(false, "", "La app se está cerrando"));
            return resultado.Task;
        }

        // Valida el DNI tipeado, registra el acceso y lo muestra. No abre la puerta:
        // eso lo hace el ESP32 según lo que se le responde.
        private ResultadoAcceso ProcesarIngreso(string dni)
        {
            Socio? socio = null;
            bool concedido;
            string motivo;

            try
            {
                socio = _socioService.GetByDni(dni);
                concedido = socio?.AlDia == true;
                motivo = socio == null ? "DNI no registrado"
                    : concedido ? $"Vence el {Formato.Fecha(socio.FechaVencimiento)}"
                    : $"Cuota vencida el {Formato.Fecha(socio.FechaVencimiento)}";
            }
            catch (Exception ex)
            {
                // Ante cualquier falla la puerta queda cerrada: nunca se abre "por las dudas".
                Logger.Error($"[Acceso] Error al validar el DNI {dni} (la puerta queda cerrada)", ex);
                concedido = false;
                motivo = "Error al consultar los datos";
            }

            var nombre = socio?.NombreCompleto ?? "";
            Logger.Info($"[Acceso] DNI {dni}: {(concedido ? "CONCEDIDO" : "DENEGADO")} — {(socio == null ? motivo : $"{nombre}, {motivo}")}");

            try
            {
                _accesoService.Registrar(new Acceso
                {
                    SocioDni = socio?.Dni,
                    SocioNombre = socio?.NombreCompleto,
                    DniIngresado = dni,
                    Fecha = DateTime.Now,
                    Concedido = concedido,
                    Motivo = motivo,
                });
            }
            catch (Exception ex)
            {
                Logger.Error("[Acceso] No se pudo guardar el registro del acceso", ex);
            }

            _pantallaAcceso?.MostrarResultado(concedido, nombre, motivo);
            MostrarAviso(concedido ? InfoBarSeverity.Success : InfoBarSeverity.Error,
                concedido ? "Acceso concedido" : "Acceso denegado",
                socio == null ? $"{motivo} ({dni})" : $"{nombre} — {motivo}");

            // Si la ficha de ese socio está abierta, se actualizan sus últimos accesos.
            if (socio != null && _socioSeleccionado?.Dni == socio.Dni && PanelFicha.Visibility == Visibility.Visible)
            {
                MostrarFicha(socio);
            }

            return new ResultadoAcceso(concedido, nombre, motivo);
        }

        private void IniciarServidorTeclado(bool avisar)
        {
            _servidorTeclado?.Dispose();
            _servidorTeclado = null;

            var config = AppSettings.Instance;
            try
            {
                _servidorTeclado = new AccessServer(config.PuertoTeclado, config.ClaveTeclado, ProcesarIngresoDesdeTecladoAsync);
                _servidorTeclado.TecleoRecibido += tipeado =>
                    DispatcherQueue.TryEnqueue(() => _pantallaAcceso?.MostrarTecleo(tipeado));
                if (avisar) MostrarAviso(InfoBarSeverity.Success, "Conexión del teclado lista", $"Esperando al ESP32 en el puerto {config.PuertoTeclado}.");
            }
            catch (Exception ex)
            {
                Logger.Error($"[Teclado] No se pudo escuchar en el puerto {config.PuertoTeclado}", ex);
                if (avisar)
                {
                    _ = ShowErrorAsync("No se pudo iniciar la conexión del teclado",
                        $"El puerto {config.PuertoTeclado} está ocupado o bloqueado. Probá con otro (por ejemplo 8090).\n\n{ex.Message}");
                }
            }

            ActualizarEstadoTeclado();
        }

        private void ActualizarEstadoTeclado()
        {
            string texto;
            bool ok;
            if (_servidorTeclado == null)
            {
                texto = "Teclado: error de conexión";
                ok = false;
            }
            else if (_servidorTeclado.DispositivoConectado)
            {
                texto = $"Teclado conectado ({_servidorTeclado.IpDispositivo})";
                ok = true;
            }
            else
            {
                texto = "Teclado desconectado";
                ok = false;
            }

            var color = Formato.Pincel(ok ? "AccentGreenBrush" : "AccentRedBrush");
            DotTeclado.Fill = color;
            TxtTeclado.Text = texto;
            DotTeclado2.Fill = color;
            TxtTeclado2.Text = texto;
        }

        // =====================================================================
        // Pantalla de acceso
        // =====================================================================

        private void AbrirPantallaAcceso()
        {
            if (_pantallaAcceso != null)
            {
                _pantallaAcceso.Activate();
                return;
            }

            try
            {
                _pantallaAcceso = new AccessDisplayWindow();
                _pantallaAcceso.Closed += (_, _) => _pantallaAcceso = null;
                _pantallaAcceso.Activate();
                _pantallaAcceso.PosicionarEnSegundoMonitor();
                _pantallaAcceso.MostrarIdle();
            }
            catch (Exception ex)
            {
                // Sin la pantalla de acceso la app sigue funcionando igual.
                Logger.Error("No se pudo abrir la pantalla de acceso", ex);
                _pantallaAcceso = null;
            }
        }

        private void BtnPantallaAcceso_Click(object sender, RoutedEventArgs e) => AbrirPantallaAcceso();

        private async void BtnProbarIngreso_Click(object sender, RoutedEventArgs e)
        {
            var dni = TxtProbarDni.Text.Trim();
            if (dni.Length == 0)
            {
                await ShowErrorAsync("Falta el DNI", "Escribí el DNI que querés probar.");
                return;
            }

            AbrirPantallaAcceso();
            ProcesarIngreso(dni);
        }

        // =====================================================================
        // CAJA
        // =====================================================================

        private void RecargarCaja()
        {
            List<Pago> pagosAnio;
            try
            {
                pagosAnio = _pagoService.GetDesde(new DateTime(DateTime.Today.Year, 1, 1));
            }
            catch (Exception ex)
            {
                _ = ShowErrorAsync("Error al cargar la caja", ex.Message);
                return;
            }

            var hoy = pagosAnio.Where(p => p.FechaPago.Date == DateTime.Today).ToList();
            var mes = pagosAnio.Where(p => p.FechaPago.Year == DateTime.Today.Year && p.FechaPago.Month == DateTime.Today.Month).ToList();

            TxtCajaHoy.Text = Formato.Monto(hoy.Sum(p => p.Monto));
            TxtCajaHoyDetalle.Text = DetalleCaja(hoy);
            TxtCajaMes.Text = Formato.Monto(mes.Sum(p => p.Monto));
            TxtCajaMesDetalle.Text = DetalleCaja(mes);
            TxtCajaAnio.Text = Formato.Monto(pagosAnio.Sum(p => p.Monto));
            TxtCajaAnioDetalle.Text = DetalleCaja(pagosAnio);

            if (DpCajaDia.Date is DateTimeOffset dia)
            {
                MostrarCajaDelDia(dia.DateTime.Date);
            }
            else
            {
                const int maximo = 300;
                MostrarMovimientos(pagosAnio.Take(maximo).ToList(), "Todavía no hay cobros este año.");
                TxtCajaFiltro.Text = pagosAnio.Count > maximo
                    ? $"Últimos {maximo} movimientos de {pagosAnio.Count} del año"
                    : $"{pagosAnio.Count} movimiento(s) en el año";
            }
        }

        private static string DetalleCaja(List<Pago> pagos)
        {
            var efectivo = pagos.Where(p => !p.Transferencia).Sum(p => p.Monto);
            var transferencia = pagos.Where(p => p.Transferencia).Sum(p => p.Monto);
            return $"{pagos.Count} cobro(s)  ·  Efectivo {Formato.Monto(efectivo)}  ·  Transf. {Formato.Monto(transferencia)}";
        }

        private void MostrarMovimientos(List<Pago> pagos, string mensajeVacio)
        {
            ListaCaja.ItemsSource = pagos.Select(p => new PagoItem(p)).ToList();
            TxtCajaVacia.Text = mensajeVacio;
            TxtCajaVacia.Visibility = Vis(pagos.Count == 0);
        }

        private void MostrarCajaDelDia(DateTime dia)
        {
            try
            {
                var pagos = _pagoService.GetPorDia(dia);
                MostrarMovimientos(pagos, $"No hubo cobros el {dia:dd/MM/yyyy}.");
                TxtCajaFiltro.Text = $"{dia:dd/MM/yyyy}: {Formato.Monto(pagos.Sum(p => p.Monto))} — {DetalleCaja(pagos)}";
            }
            catch (Exception ex)
            {
                _ = ShowErrorAsync("Error al cargar los cobros del día", ex.Message);
            }
        }

        private void DpCajaDia_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
        {
            if (PaginaCaja.Visibility != Visibility.Visible) return;
            RecargarCaja();
        }

        private void BtnCajaVerAnio_Click(object sender, RoutedEventArgs e)
        {
            // Si había un día elegido, al borrarlo se dispara DateChanged, que recarga la caja.
            if (DpCajaDia.Date == null) RecargarCaja();
            else DpCajaDia.Date = null;
        }

        // =====================================================================
        // PLANES Y PRODUCTOS
        // =====================================================================

        private bool CatalogoEsProductos => TabCatalogoProductos.IsChecked == true;

        private CatalogoItem? _catalogoSeleccionado;

        private void TabCatalogo_Checked(object sender, RoutedEventArgs e)
        {
            if (ListaCatalogo == null || PaginaCatalogo == null) return;
            RecargarCatalogo();
        }

        private void RecargarCatalogo(string? seleccionarId = null)
        {
            List<CatalogoItem> items;
            try
            {
                items = CatalogoEsProductos
                    ? _productoService.GetAll().Select(p => new CatalogoItem(p.Id!, p.Nombre, p.Precio)).ToList()
                    : _planService.GetAll().Select(p => new CatalogoItem(p.Id!, p.Nombre, p.Precio)).ToList();
            }
            catch (Exception ex)
            {
                items = new List<CatalogoItem>();
                _ = ShowErrorAsync("Error al cargar", ex.Message);
            }

            var seleccionado = seleccionarId == null ? null : items.FirstOrDefault(i => i.Id == seleccionarId);

            _actualizandoLista = true;
            ListaCatalogo.ItemsSource = items;
            ListaCatalogo.SelectedItem = seleccionado;
            _actualizandoLista = false;

            TxtCatalogoVacio.Visibility = Vis(items.Count == 0);
            TxtCatalogoVacio.Text = CatalogoEsProductos
                ? "Todavía no hay productos.\nCreá el primero con “+ Nuevo”."
                : "Todavía no hay planes.\nCreá el primero con “+ Nuevo”.";

            MostrarEditorCatalogo(seleccionado);
        }

        private void MostrarEditorCatalogo(CatalogoItem? item)
        {
            _catalogoSeleccionado = item;
            var tipo = CatalogoEsProductos ? "producto" : "plan";

            TxtCatalogoTitulo.Text = item == null ? $"Nuevo {tipo}" : item.Nombre;
            TxtCatalogoAyuda.Text = CatalogoEsProductos
                ? "Los productos se venden desde acá y la venta queda registrada en la caja."
                : "Los planes se eligen al dar de alta un socio y al cobrar una cuota.";
            TxtCatalogoNombre.PlaceholderText = CatalogoEsProductos ? "Ej.: Agua mineral 500 ml" : "Ej.: Musculación mensual";
            TxtCatalogoNombre.Text = item?.Nombre ?? "";
            TxtCatalogoPrecio.Text = item == null ? "" : decimal.Truncate(item.Precio).ToString(CultureInfo.InvariantCulture);

            BtnEliminarCatalogo.Visibility = Vis(item != null);
            PanelVenta.Visibility = Vis(item != null && CatalogoEsProductos);
        }

        private void ListaCatalogo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_actualizandoLista) return;
            MostrarEditorCatalogo(ListaCatalogo.SelectedItem as CatalogoItem);
        }

        private void BtnNuevoCatalogo_Click(object sender, RoutedEventArgs e)
        {
            _actualizandoLista = true;
            ListaCatalogo.SelectedItem = null;
            _actualizandoLista = false;
            MostrarEditorCatalogo(null);
            TxtCatalogoNombre.Focus(FocusState.Programmatic);
        }

        private async void BtnGuardarCatalogo_Click(object sender, RoutedEventArgs e)
        {
            var nombre = TxtCatalogoNombre.Text.Trim();
            if (string.IsNullOrWhiteSpace(nombre)
                || !decimal.TryParse(TxtCatalogoPrecio.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var precio)
                || precio <= 0)
            {
                await ShowErrorAsync("Datos incompletos", "Completá el nombre y un precio válido (solo números).");
                return;
            }

            string id;
            try
            {
                if (CatalogoEsProductos)
                {
                    var producto = new Producto { Id = _catalogoSeleccionado?.Id, Nombre = nombre, Precio = precio };
                    if (producto.Id == null) _productoService.Create(producto);
                    else _productoService.Update(producto);
                    id = producto.Id!;
                }
                else
                {
                    var plan = new Plan { Id = _catalogoSeleccionado?.Id, Nombre = nombre, Precio = precio };
                    if (plan.Id == null) _planService.Create(plan);
                    else _planService.Update(plan);
                    id = plan.Id!;
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("No se pudo guardar", ex.Message);
                return;
            }

            RecargarCatalogo(id);
            MostrarAviso(InfoBarSeverity.Success, "Guardado", $"{nombre} — {Formato.Monto(precio)}");
        }

        private async void BtnEliminarCatalogo_Click(object sender, RoutedEventArgs e)
        {
            var item = _catalogoSeleccionado;
            if (item == null) return;

            var detalle = CatalogoEsProductos
                ? "Las ventas ya registradas no se modifican."
                : "Los socios que ya lo tienen asignado lo conservan; solo deja de estar disponible para altas y cobros nuevos.";
            if (!await ConfirmAsync("Eliminar", $"¿Eliminar \"{item.Nombre}\"? {detalle}", "Eliminar")) return;

            try
            {
                if (CatalogoEsProductos) _productoService.Delete(item.Id);
                else _planService.Delete(item.Id);
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al eliminar", ex.Message);
                return;
            }

            RecargarCatalogo();
        }

        private async void BtnVenderEfectivo_Click(object sender, RoutedEventArgs e) => await VenderAsync(transferencia: false);

        private async void BtnVenderTransferencia_Click(object sender, RoutedEventArgs e) => await VenderAsync(transferencia: true);

        private async Task VenderAsync(bool transferencia)
        {
            var item = _catalogoSeleccionado;
            if (item == null || !CatalogoEsProductos) return;

            var medio = transferencia ? "transferencia" : "efectivo";
            if (!await ConfirmAsync("Confirmar venta", $"¿Registrar la venta de \"{item.Nombre}\" por {item.PrecioTexto} en {medio}?", "Vender")) return;

            try
            {
                _pagoService.Registrar(new Pago
                {
                    SocioDni = Pago.DniVentaProducto,
                    SocioNombre = "Venta de producto",
                    Arancel = item.Nombre,
                    Monto = item.Precio,
                    FechaPago = DateTime.Now,
                    Transferencia = transferencia,
                });
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al registrar la venta", ex.Message);
                return;
            }

            MostrarAviso(InfoBarSeverity.Success, "Venta registrada", $"{item.Nombre} — {item.PrecioTexto} ({medio})");
        }

        // =====================================================================
        // SISTEMA
        // =====================================================================

        private void CargarSistema()
        {
            var config = AppSettings.Instance;
            TxtConfigNombre.Text = config.NombreGimnasio;

            MostrarConfigTeclado();

            TxtRutaDatos.Text = Database.RutaArchivo;
            try
            {
                var pendientes = Database.ContarPendientesSync();
                TxtSyncEstado.Text = $"Todavía no está activada. Hay {pendientes} cambio(s) guardados en esta PC que se van a subir cuando se active.";
            }
            catch (Exception ex)
            {
                TxtSyncEstado.Text = "No se pudo consultar el estado de la base de datos.";
                Logger.Error("[Datos] Error al contar cambios pendientes", ex);
            }

            CargarRegistro();
        }

        private void MostrarConfigTeclado()
        {
            var config = AppSettings.Instance;
            var ips = AccessServer.IpsLocales();
            TxtDireccionPc.Text = ips.Count == 0
                ? "Sin conexión de red"
                : string.Join("\n", ips.Select(ip => $"{ip}:{config.PuertoTeclado}"));
            TxtPuertoTeclado.Text = config.PuertoTeclado.ToString(CultureInfo.InvariantCulture);
            TxtClaveTeclado.Text = config.ClaveTeclado;
            ActualizarEstadoTeclado();
        }

        private async void BtnNuevaClave_Click(object sender, RoutedEventArgs e)
        {
            var confirmado = await ConfirmAsync("Generar nueva clave",
                "El teclado va a dejar de funcionar hasta que cargues la clave nueva en el ESP32. ¿Continuar?", "Generar");
            if (!confirmado) return;

            TxtClaveTeclado.Text = AppSettings.GenerarClave();
            await AplicarConfigTecladoAsync();
        }

        private async void BtnAplicarTeclado_Click(object sender, RoutedEventArgs e) => await AplicarConfigTecladoAsync();

        private async Task AplicarConfigTecladoAsync()
        {
            if (!int.TryParse(TxtPuertoTeclado.Text.Trim(), out var puerto) || puerto < 1024 || puerto > 65535)
            {
                await ShowErrorAsync("Puerto inválido", "Usá un número entre 1024 y 65535 (por ejemplo 8080).");
                return;
            }

            var config = AppSettings.Instance;
            config.PuertoTeclado = puerto;
            config.ClaveTeclado = TxtClaveTeclado.Text.Trim();
            try
            {
                config.Guardar();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("No se pudo guardar la configuración", ex.Message);
                return;
            }

            IniciarServidorTeclado(avisar: true);
            MostrarConfigTeclado();
        }

        private async void BtnGuardarNombre_Click(object sender, RoutedEventArgs e)
        {
            var nombre = TxtConfigNombre.Text.Trim();
            if (nombre.Length == 0)
            {
                await ShowErrorAsync("Falta el nombre", "Escribí el nombre del gimnasio.");
                return;
            }

            var config = AppSettings.Instance;
            config.NombreGimnasio = nombre;
            try
            {
                config.Guardar();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("No se pudo guardar", ex.Message);
                return;
            }

            TxtNombreGimnasio.Text = nombre;
            _pantallaAcceso?.ActualizarNombreGimnasio(nombre);
            MostrarAviso(InfoBarSeverity.Success, "Nombre guardado", nombre);
        }

        private async void BtnCopiaSeguridad_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileSavePicker();
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                picker.SuggestedFileName = $"appgym-copia-{DateTime.Now:yyyy-MM-dd_HHmm}";
                picker.FileTypeChoices.Add("Base de datos AppGym", new List<string> { ".db" });

                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                var destino = file.Path;
                await Task.Run(() => Database.CopiaDeSeguridad(destino));
                Logger.Info($"[Datos] Copia de seguridad creada en {destino}");
                MostrarAviso(InfoBarSeverity.Success, "Copia de seguridad lista", file.Name);
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al hacer la copia de seguridad", ex.Message);
            }
        }

        private void BtnAbrirCarpetaDatos_Click(object sender, RoutedEventArgs e) => AbrirCarpeta(Database.Carpeta);

        private async void BtnDatosDemo_Click(object sender, RoutedEventArgs e)
        {
            var confirmado = await ConfirmAsync("Cargar datos de ejemplo",
                "Se van a agregar 18 socios ficticios con sus pagos y accesos (y planes y productos, si todavía no hay). " +
                "Los socios que ya existen no se duplican. ¿Continuar?", "Cargar");
            if (!confirmado) return;

            int cargados;
            try
            {
                cargados = await Task.Run(DatosDemo.Cargar);
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Error al cargar los datos de ejemplo", ex.Message);
                return;
            }

            CargarSistema();
            MostrarAviso(InfoBarSeverity.Success, "Datos de ejemplo",
                cargados == 0 ? "Los socios de ejemplo ya estaban cargados." : $"Se cargaron {cargados} socios. Miralos en la pestaña Socios.");
        }

        private static void AbrirCarpeta(string carpeta)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{carpeta}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error($"No se pudo abrir la carpeta {carpeta}", ex);
            }
        }

        // ----- Registro de eventos -----

        private const int MaxEntradasRegistro = 1500;
        private readonly List<string> _entradasRegistro = new();
        private bool _registroSuscripto;

        // Cada entrada empieza con la fecha; las líneas siguientes (por ejemplo el
        // detalle de una excepción) pertenecen a la entrada anterior.
        private static bool EsErrorOAviso(string entrada) =>
            entrada.Contains("[ERROR]", StringComparison.Ordinal) || entrada.Contains("[AVISO]", StringComparison.Ordinal);

        private void CargarRegistro()
        {
            TxtRegistroRuta.Text = Logger.ArchivoDeHoy;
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

            if (PaginaSistema.Visibility == Visibility.Visible) MostrarRegistro();
        }

        private void MostrarRegistro()
        {
            var soloErrores = ChkRegistroSoloErrores.IsChecked == true;
            var visibles = soloErrores ? _entradasRegistro.Where(EsErrorOAviso) : _entradasRegistro;
            var texto = string.Join(Environment.NewLine, visibles);

            TxtRegistro.Text = texto.Length > 0
                ? texto
                : (soloErrores ? "Sin errores ni avisos hoy." : "Todavía no hay eventos registrados hoy.");

            // Bajar al final para ver lo último.
            ScrollRegistro.UpdateLayout();
            ScrollRegistro.ChangeView(null, ScrollRegistro.ScrollableHeight, null, true);
        }

        private void ChkRegistroSoloErrores_Changed(object sender, RoutedEventArgs e)
        {
            if (TxtRegistro != null) MostrarRegistro();
        }

        private void BtnRegistroActualizar_Click(object sender, RoutedEventArgs e) => CargarRegistro();

        private void BtnRegistroCopiar_Click(object sender, RoutedEventArgs e)
        {
            var paquete = new Windows.ApplicationModel.DataTransfer.DataPackage();
            paquete.SetText(TxtRegistro.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(paquete);
        }

        private void BtnRegistroAbrirCarpeta_Click(object sender, RoutedEventArgs e) => AbrirCarpeta(Logger.Carpeta);
    }
}
