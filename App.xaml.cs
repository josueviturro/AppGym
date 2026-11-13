using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace AppGym
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private Window? _window;

        // Si la base de datos no se pudo abrir al arrancar, el motivo queda acá para
        // que la ventana principal lo muestre.
        public static string? ErrorInicioDatos { get; private set; }

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();

            Logger.LimpiarViejos();
            Logger.Info($"===== Inicio de LyonFit (logs en {Logger.Carpeta}) =====");
            if (Rutas.CarpetaRenombrada) Logger.Info($"[Datos] La carpeta Documentos\\AppGym pasó a llamarse {Rutas.Raiz}.");
            if (Rutas.ErrorRenombrar != null) Logger.Aviso($"[Datos] No se pudo renombrar Documentos\\AppGym a LyonFit, se sigue usando la anterior: {Rutas.ErrorRenombrar}");

            // Cualquier error que no esté atrapado en otro lado queda registrado acá,
            // aunque después cierre la app.
            UnhandledException += (_, e) =>
                Logger.Error("Error no controlado en la interfaz", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Logger.Error($"Error no controlado (la app se cierra: {e.IsTerminating})", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Logger.Error("Error no controlado en una tarea en segundo plano", e.Exception);
                e.SetObserved();
            };
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            try
            {
                Database.Inicializar();
            }
            catch (Exception ex)
            {
                Logger.Error("[Datos] No se pudo inicializar la base de datos", ex);
                ErrorInicioDatos = ex.Message;
            }

            _window = new MainWindow();
            _window.Activate();
        }
    }
}
