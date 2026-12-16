using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Ampleur
{
    sealed class AppItem
    {
        public string Name, Folder, Uninstall, Source; public long Size; public DateTime? Played; public bool Game; public string Id;
    }

    static class Apps
    {
        static string Str(RegistryKey k, string n) => k?.GetValue(n) as string;

        static List<string> SteamLibraries()
        {
            var l = new List<string>();
            try
            {
                string steam;
                using (var k = Places.UserKey(@"Software\Valve\Steam")) steam = Str(k, "SteamPath")?.Replace('/', '\\');
                if (steam == null) using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")) steam = Str(k, "InstallPath");
                if (steam == null) return l;
                l.Add(Path.GetFullPath(steam));
                var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) l.Add(Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\")));
            }
            catch { }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static IEnumerable<AppItem> Steam()
        {
            foreach (var lib in SteamLibraries())
            {
                string[] files;
                try { files = Directory.GetFiles(Path.Combine(lib, "steamapps"), "appmanifest_*.acf"); } catch { continue; }
                foreach (var f in files)
                {
                    AppItem a = null;
                    try
                    {
                        var t = File.ReadAllText(f);
                        string V(string n) => Regex.Match(t, "\"" + n + "\"\\s+\"([^\"]*)\"").Groups[1].Value;
                        long.TryParse(V("SizeOnDisk"), out var size); long.TryParse(V("LastPlayed"), out var played);
                        if (V("installdir") != "" && Regex.IsMatch(V("appid"), @"^\d+$") && V("appid") != "228980")
                            a = new AppItem { Name = V("name"), Folder = Path.Combine(lib, @"steamapps\common", V("installdir")), Size = size, Source = "Steam", Game = true,
                                Played = played > 86400 ? DateTimeOffset.FromUnixTimeSeconds(played).LocalDateTime : (DateTime?)null, Uninstall = "steam://uninstall/" + V("appid"), Id = V("appid") };
                    }
                    catch { }
                    if (a != null) yield return a;
                }
            }
        }

        static IEnumerable<AppItem> Epic()
        {
            string[] files;
            try { files = Directory.GetFiles(Path.Combine(Places.ProgramData, @"Epic\EpicGamesLauncher\Data\Manifests"), "*.item"); } catch { yield break; }
            foreach (var f in files)
            {
                AppItem a = null;
                try
                {
                    var j = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                    long.TryParse(Convert.ToString(j["InstallSize"]), out var size);
                    a = new AppItem { Name = (string)j["DisplayName"], Folder = Path.GetFullPath((string)j["InstallLocation"]), Size = size, Source = "Epic Games", Game = true, Uninstall = "com.epicgames.launcher://library" };
                }
                catch { }
                if (a != null) yield return a;
            }
        }

        public static List<AppItem> All(Node scan)
        {
            var list = Steam().Concat(Epic()).Where(a => Directory.Exists(a.Folder)).GroupBy(a => a.Folder.ToLowerInvariant()).Select(g => g.First()).ToList();
            void Read(RegistryKey root)
            {
                if (root == null) return;
                using (root)
                    foreach (var n in root.GetSubKeyNames())
                        try
                        {
                            if (n.StartsWith("Steam App ")) continue;
                            using (var k = root.OpenSubKey(n))
                            {
                                var name = Str(k, "DisplayName"); var un = Str(k, "UninstallString");
                                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(un) || Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1 || k.GetValue("ParentKeyName") != null) continue;
                                var dir = Str(k, "InstallLocation")?.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
                                if (string.IsNullOrEmpty(dir) || dir.Length <= 3 || !Directory.Exists(dir) || Places.Same(dir, Places.Pf) || Places.Same(dir, Places.Pf86) || Places.Under(Places.Windows, dir)) dir = null;
                                if (list.Any(a => a.Name.Trim() == name.Trim() || (dir != null && a.Game && Places.Same(a.Folder, dir)))) continue;
                                list.Add(new AppItem { Name = name.Trim(), Folder = dir, Uninstall = un, Source = Str(k, "Publisher") ?? "", Size = Convert.ToInt64(k.GetValue("EstimatedSize", 0)) * 1024 });
                            }
                        }
                        catch { }
            }
            const string U = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            Read(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(U));
            Read(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(U));
            Read(Places.UserKey(U));
            // La taille annoncée par l'installeur est souvent fausse : on prend celle mesurée sur le disque.
            if (scan != null)
                foreach (var a in list.Where(a => a.Folder != null)) { var n = scan.Find(a.Folder); if (n != null && n.Total > 0) a.Size = n.Total; }
            foreach (var a in list) if (a.Folder != null && a.Folder.Split('\\').Any(Sources.IsGameDir)) a.Game = true;
            return list.OrderByDescending(a => a.Size).ToList();
        }

        public static void Remove(AppItem a)
        {
            var u = a.Uninstall.Trim();
            if (u.Contains("://")) { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); return; }
            string exe, args;
            var q = Regex.Match(u, "^\"([^\"]+)\"\\s*(.*)$");
            if (q.Success) { exe = q.Groups[1].Value; args = q.Groups[2].Value; }
            else { var m = Regex.Match(u, @"^(.*?\.exe)\s*(.*)$", RegexOptions.IgnoreCase); exe = m.Success ? m.Groups[1].Value : u; args = m.Success ? m.Groups[2].Value : ""; }
            // MSI : « /I » ouvre la réparation, « /X » désinstalle.
            if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)) { exe = Places.Sys("msiexec.exe"); args = Regex.Replace(args, @"/I(?=\s*\{)", "/X", RegexOptions.IgnoreCase); }
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
    }

    sealed class StartItem { public string Name, Command, Place; public bool On; public Action<bool> Set; }

    static class Startup
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Ok = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        /// <summary>Même mécanisme que le Gestionnaire des tâches : on désactive, on ne supprime rien.</summary>
        public static List<StartItem> All()
        {
            var list = new List<StartItem>();
            RegistryKey Machine(string sub, RegistryView v, bool w) => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v).OpenSubKey(sub, w);
            bool IsOn(RegistryKey k, string n) => !(k?.GetValue(n) is byte[] b && b.Length > 0 && (b[0] & 1) == 1);
            void Flip(Func<RegistryKey> open, Func<RegistryKey> create, string n, bool on)
            {
                using (var k = open() ?? create())
                {
                    if (k == null) throw new UnauthorizedAccessException();
                    var b = new byte[12]; b[0] = (byte)(on ? 2 : 3);
                    if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
                    k.SetValue(n, b, RegistryValueKind.Binary);
                }
            }
            void Reg(bool user, RegistryView v, string run, string approved)
            {
                RegistryKey Open(bool w) => user ? Places.UserKey(Ok + approved, w) : Machine(Ok + approved, RegistryView.Registry64, w);
                RegistryKey Create() => user ? Registry.Users.CreateSubKey(Places.Sid + "\\" + Ok + approved) : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).CreateSubKey(Ok + approved);
                try
                {
                    using (var k = user ? Places.UserKey(run) : Machine(run, v, false))
                    using (var ap = Open(false))
                        foreach (var n in k?.GetValueNames() ?? new string[0])
                            if (n != "") { var name = n; list.Add(new StartItem { Name = n, Command = Convert.ToString(k.GetValue(n)), Place = user ? "Ce compte" : "Tout le PC", On = IsOn(ap, n), Set = on => Flip(() => Open(true), Create, name, on) }); }
                }
                catch { }
            }
            Reg(true, RegistryView.Registry64, Run, "Run");
            Reg(false, RegistryView.Registry64, Run, "Run");
            Reg(false, RegistryView.Registry32, Run, "Run32");
            void Folder(string dir, bool user)
            {
                RegistryKey Open(bool w) => user ? Places.UserKey(Ok + "StartupFolder", w) : Machine(Ok + "StartupFolder", RegistryView.Registry64, w);
                RegistryKey Create() => user ? Registry.Users.CreateSubKey(Places.Sid + "\\" + Ok + "StartupFolder") : Registry.LocalMachine.CreateSubKey(Ok + "StartupFolder");
                try
                {
                    using (var ap = Open(false))
                        foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                        { var n = Path.GetFileName(f); list.Add(new StartItem { Name = Path.GetFileNameWithoutExtension(f), Command = f, Place = user ? "Ce compte" : "Tout le PC", On = IsOn(ap, n), Set = on => Flip(() => Open(true), Create, n, on) }); }
                }
                catch { }
            }
            Folder(Path.Combine(Places.Roaming, @"Microsoft\Windows\Start Menu\Programs\Startup"), true);
            Folder(Path.Combine(Places.ProgramData, @"Microsoft\Windows\Start Menu\Programs\Startup"), false);
            return list.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    static class SystemTools
    {
        public static int Exec(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Places.Sys(exe), args) { UseShellExecute = false, CreateNoWindow = true })) { p.WaitForExit(); return p.ExitCode; }
        }
        public static long Hibernation { get { var f = new FileInfo(Places.SystemDrive + "hiberfil.sys"); try { return f.Exists ? f.Length : 0; } catch { return 0; } } }
        public static void SetHibernation(bool on) { if (Exec("powercfg.exe", on ? "/hibernate on" : "/hibernate off") != 0) throw new InvalidOperationException(); }

        /// <summary>Place prise par les points de restauration, -1 si Windows ne le dit pas (droits administrateur requis).</summary>
        public static long RestorePoints()
        {
            try
            {
                long t = 0;
                using (var s = new System.Management.ManagementObjectSearcher("SELECT AllocatedSpace FROM Win32_ShadowStorage"))
                    foreach (var o in s.Get()) t += Convert.ToInt64(o["AllocatedSpace"]);
                return t;
            }
            catch { return -1; }
        }
        public static void CleanComponents() { int c = Exec("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup"); if (c != 0 && c != 3010) throw new InvalidOperationException(); }

        public static void Repair() { Exec("dism.exe", "/Online /Cleanup-Image /RestoreHealth"); if (Exec("sfc.exe", "/scannow") != 0) throw new InvalidOperationException(); }
        public static void FlushDns() { if (Exec("ipconfig.exe", "/flushdns") != 0) throw new InvalidOperationException(); }
        /// <summary>Laisse Windows choisir : TRIM pour un SSD, défragmentation pour un disque dur.</summary>
        public static void Optimize(string drive) { if (Exec("defrag.exe", drive.Substring(0, 2) + " /O") != 0) throw new InvalidOperationException(); }

        /// <summary>Windows.old appartient au système : on laisse l'outil de Windows le retirer.</summary>
        public static void RemoveWindowsOld()
        {
            const string caches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Previous Installations";
            using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(caches, true)) k?.SetValue("StateFlags0088", 2, RegistryValueKind.DWord);
            Exec("cleanmgr.exe", "/sagerun:88");
        }
    }

    static class Duplicates
    {
        static string Hash(string path, bool full)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan))
            using (var h = SHA256.Create())
            {
                if (full) return Convert.ToBase64String(h.ComputeHash(f));
                var b = new byte[3 << 16]; int n = 0;
                foreach (var at in new[] { 0L, f.Length / 2, Math.Max(0, f.Length - (1 << 16)) })
                { f.Position = at; int got, end = n + (1 << 16); while (n < end && (got = f.Read(b, n, end - n)) > 0) n += got; }
                return Convert.ToBase64String(h.ComputeHash(b, 0, n));
            }
        }

        /// <summary>Les pièces de programmes existent souvent en plusieurs copies, toutes nécessaires : elles ne sont pas proposées.</summary>
        public static bool Personal(string path)
        {
            if (Regex.IsMatch(path, @"\.(dll|so|sys|pyd|node|lib|pdb|pak|jar|rlib|ocx)$", RegexOptions.IgnoreCase)) return false;
            if (Regex.IsMatch(path, @"\\(AppData|node_modules|site-packages|_internal|win-unpacked|steamapps|\.[^\\]+)\\", RegexOptions.IgnoreCase)) return false;
            return Places.CanDelete(path);
        }

        /// <summary>Fichiers strictement identiques, contenu vérifié en entier. Seuls les fichiers supprimables à la main sont regardés.</summary>
        public static List<List<FileItem>> Find(Node root, Action<string> progress, CancellationToken ct, Func<string, bool> keep = null)
        {
            keep = keep ?? Personal;
            var same = root.AllBig().Where(f => !f.Cloud).GroupBy(f => f.Size).Where(g => g.Count() > 1)
                .Select(g => g.Where(f => keep(f.Path)).ToList()).Where(g => g.Count > 1).OrderByDescending(g => g[0].Size).ToList();
            var result = new List<List<FileItem>>();
            int i = 0;
            foreach (var g in same)
            {
                ct.ThrowIfCancellationRequested();
                progress(++i + " / " + same.Count);
                // Deux noms pour un même fichier ne prennent la place qu'une fois : ce n'est pas un doublon.
                var seen = new HashSet<string>();
                var files = g.Where(f => { Native.Links(f.Path, out var id); return id != null && seen.Add(id); }).ToList();
                foreach (var full in new[] { false, true })
                {
                    if (files.Count < 2) break;
                    var keyed = files.Select(f => { ct.ThrowIfCancellationRequested(); try { return new { f, h = new FileInfo(f.Path).Length + Hash(f.Path, full) }; } catch (Exception e) when (!(e is OperationCanceledException)) { return null; } }).Where(x => x != null).ToList();
                    var groups = keyed.GroupBy(x => x.h).Where(x => x.Count() > 1).Select(x => x.Select(y => y.f).ToList()).ToList();
                    if (full) result.AddRange(groups); else files = groups.SelectMany(x => x).ToList();
                }
            }
            return result.OrderByDescending(g => g[0].Size * (g.Count - 1)).ToList();
        }
    }
}
