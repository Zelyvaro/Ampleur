using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;

namespace Ampleur
{
    /// <summary>Emplacements de ce PC, jamais écrits en dur : tout vient de Windows.</summary>
    static class Places
    {
        public static string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string Sid = WindowsIdentity.GetCurrent().User?.Value;
        public static readonly bool Admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        public static string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static string SystemDrive => Path.GetPathRoot(Windows);
        public static string Sys(string exe) => Path.Combine(Windows, "System32", exe);
        public static string Data => Environment.GetEnvironmentVariable("AMPLEUR_DATA") ?? Path.Combine(Local, "Ampleur");
        public static string Local => Path.Combine(Profile, @"AppData\Local");
        public static string Roaming => Path.Combine(Profile, @"AppData\Roaming");
        public static string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static string Pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        public static string Pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        public static string Users => Path.GetDirectoryName(Profile);

        /// <summary>Registre de la personne qui utilise le PC, même si un autre compte a donné les droits administrateur.</summary>
        public static RegistryKey UserKey(string sub, bool write = false)
        {
            try { return Registry.Users.OpenSubKey(Sid + "\\" + sub, write); }
            catch { return null; }
        }

        static readonly string[] Personal = { "Desktop", "Documents", "Downloads", "Videos", "Pictures", "Music" };
        static List<string> personal;
        /// <summary>Bureau, Documents, Téléchargements… y compris s'ils ont été déplacés sur un autre disque ou dans OneDrive.</summary>
        public static List<string> PersonalDirs
        {
            get
            {
                if (personal != null) return personal;
                var l = Personal.Select(p => Path.Combine(Profile, p)).ToList();
                using (var k = UserKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                    foreach (var n in new[] { "Desktop", "Personal", "My Video", "My Pictures", "My Music", "{374DE290-123F-4565-9164-39C4925E467B}" })
                        if (k?.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string v)
                            l.Add(Environment.ExpandEnvironmentVariables(v.Replace("%USERPROFILE%", Profile)));
                return personal = l.Where(p => Path.IsPathRooted(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        /// <summary>Assemble un chemin sans jamais échouer sur un nom inhabituel (créé sous Linux, par exemple).</summary>
        public static string Join(string dir, string name) => dir.EndsWith("\\") ? dir + name : dir + "\\" + name;
        public static string Up(string p) { int i = p == null ? -1 : p.TrimEnd('\\').LastIndexOf('\\'); return i < 0 ? "" : p.Substring(0, i); }
        public static string Last(string p) => p.Substring(p.LastIndexOf('\\') + 1);
        public static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        public static bool Under(string p, string dir) => Same(p, dir) || p.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        static readonly string[] RootProtected = { "$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI", "Windows", "Windows.old",
            "WindowsApps", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "Documents and Settings", "Config.Msi", "bootmgr", "BOOTNXT", "DumpStack.log.tmp",
            "pagefile.sys", "hiberfil.sys", "swapfile.sys" };

        /// <summary>Dossiers des jeux et applis installés : en retirer un morceau les casserait, il faut désinstaller.</summary>
        public static volatile List<string> Installed = new List<string>();
        public static void SetInstalled(IEnumerable<string> dirs) => Installed = dirs.Where(d => !string.IsNullOrEmpty(d) && d.Length > 3 && !Under(Profile, d)
            && !PersonalDirs.Any(p => Under(p, d)) && !new[] { Local, Roaming }.Any(p => Under(p, d))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Pendant les tests : rien ne peut être supprimé hors de ce dossier.</summary>
        public static string Only;

        /// <summary>Garde-fou unique pour toute suppression demandée à la main.</summary>
        public static bool CanDelete(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= 3 || path[1] != ':' || path.Contains(@"\..")) return false;
            // Windows et les programmes : jamais à la main, on passe par le nettoyage ou la désinstallation.
            foreach (var d in new[] { Windows, Pf, Pf86, ProgramData })
                if (!string.IsNullOrEmpty(d) && (Under(path, d) || Under(d, path))) return false;
            var first = path.Substring(3).Split('\\')[0];
            if (RootProtected.Any(n => string.Equals(first, n, StringComparison.OrdinalIgnoreCase))) return false;
            if (Installed.Any(d => Under(path, d) || Under(d, path))) return false;
            // Un compte d'utilisateur et ses dossiers principaux ne partent pas en bloc.
            if (Under(Users, path) || (Under(path, Users) && !Under(path, Profile))) return false;
            foreach (var d in PersonalDirs) if (Under(d, path)) return false;
            foreach (var d in new[] { Local, Roaming, Path.Combine(Profile, @"AppData\LocalLow"), Path.Combine(Local, "Packages"),
                Path.Combine(Local, "Programs"), Path.Combine(Local, "Microsoft"), Path.Combine(Roaming, "Microsoft"), Data })
                if (Under(d, path)) return false;
            // Réglages Windows du compte (registre, menu Démarrer, identifiants).
            if (Under(path, Path.Combine(Roaming, "Microsoft")) || Under(path, Path.Combine(Local, @"Microsoft\Windows"))) return false;
            if (Same(Up(path), Profile) && Last(path).StartsWith("NTUSER", StringComparison.OrdinalIgnoreCase)) return false;
            if (Under(System.Reflection.Assembly.GetExecutingAssembly().Location, path)) return false;
            return true;
        }
    }
}
