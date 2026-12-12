using System;
using System.Threading;
using System.Windows.Forms;

namespace SKeeper
{
    internal static class Program
    {
        private static DateTime _lastErrorDialog = DateTime.MinValue;

        [STAThread]
        private static void Main()
        {
            Native.EnablePerMonitorDpi();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Une erreur inattendue dans une fenêtre est journalisée au lieu d'afficher la boîte
            // d'erreur .NET (qui propose de quitter) et de tuer l'application et ses raccourcis.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\SKeeper_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "SKeeper est déjà en cours d'exécution dans la zone de notification.",
                        "SKeeper",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                TrayApp app = null;
                try
                {
                    app = new TrayApp();
                    Application.Run();
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Erreur fatale", ex);
                    MessageBox.Show(
                        "SKeeper ne peut pas démarrer :\n\n" + ex.Message +
                        "\n\nDétails dans :\n" + ErrorLog.FilePath,
                        "SKeeper",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    if (app != null)
                    {
                        try { app.Dispose(); } catch (Exception ex) { ErrorLog.Write("Fermeture", ex); }
                    }
                }
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            ErrorLog.Write("Erreur inattendue (interface)", e.Exception);

            // Au plus un message par minute : une erreur qui se répète (dessin...) ne doit pas
            // noyer l'écran de boîtes de dialogue.
            if ((DateTime.UtcNow - _lastErrorDialog).TotalSeconds < 60) return;
            _lastErrorDialog = DateTime.UtcNow;

            try
            {
                MessageBox.Show(
                    "Une erreur inattendue s'est produite :\n\n" + e.Exception.Message +
                    "\n\nSKeeper continue de fonctionner. Détails dans :\n" + ErrorLog.FilePath,
                    "SKeeper",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch { }
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            ErrorLog.Write("Erreur fatale (thread de fond)", e.ExceptionObject as Exception);
        }
    }
}
