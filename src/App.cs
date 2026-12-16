using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace Ampleur
{
    static class Entry0
    {
        static string Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        [STAThread]
        static void Main(string[] args)
        {
            // Un autre compte a pu donner les droits administrateur : on garde celui de la personne devant l'écran.
            var profile = Arg(args, "--profil"); var sid = Arg(args, "--sid");
            if (Places.Admin && profile != null && sid != null && Directory.Exists(profile)) { Places.Profile = profile; Places.Sid = sid; }
            if (!Places.Admin && !args.Contains("--sans-admin") && Elevate()) return;

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) => { e.Handled = true; (app.MainWindow as MainWindow)?.Toast("Action impossible : " + e.Exception.Message); };
            app.Run(new MainWindow(Arg(args, "--capture")));
        }

        /// <summary>Relance le logiciel avec les droits administrateur. Renvoie false si la personne refuse : on continue sans.</summary>
        public static bool Elevate()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--profil \"" + Places.Profile.TrimEnd('\\') + "\" --sid " + Places.Sid) { UseShellExecute = true, Verb = "runas" });
                return true;
            }
            catch { return false; }
        }
    }
}
