using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Ampleur
{
    /* ───────── Suppression directe ───────── */
    sealed class Target { public string Path, Name; public long Size; public Node Node; public FileItem File; }

    static class Remover
    {
        /// <summary>Supprime sans passer par la corbeille. Met l'analyse à jour et renvoie la place rendue ; « kept » compte ce qui a résisté.</summary>
        public static long Run(List<Target> list, Action<int, string> progress, CancellationToken ct, out int kept, ScanResult scan = null)
        {
            long freed = 0; kept = 0; int i = 0;
            foreach (var t in list)
            {
                if (ct.IsCancellationRequested) break;
                progress(i++, t.Name);
                if (!Places.CanDelete(t.Path) || Native.ThroughLink(t.Path)) { kept++; continue; }
                // Le fichier a changé depuis l'analyse : ce n'est peut-être plus celui que la personne a choisi.
                if (t.File != null && File.Exists(t.Path) && Math.Abs((File.GetLastWriteTimeUtc(t.Path) - t.File.Write).TotalSeconds) > 2) { kept++; continue; }
                var was = t.Node != null && scan != null ? new Scanner().Run(t.Path, CancellationToken.None).Result.Types : null;
                try { Native.Delete(t.Path, ct); } catch (OperationCanceledException) { }
                long now = 0;
                if (Native.Exists(t.Path))
                {
                    kept++; now = t.Size;
                    if (t.Node != null) { var r = new Scanner().Run(t.Path, CancellationToken.None).Result; now = r.Root.Total; t.Node.Replace(r.Root); scan?.Count(r.Types, 1); }
                }
                else if (t.File != null) t.File.Dir.Detach(t.File); else t.Node?.Detach();
                if (was != null) scan.Count(was, -1);
                else if (t.File != null && now == 0 && scan != null) { int dot = t.File.Name.LastIndexOf('.'); scan.Count(new Dictionary<string, long[]> { { dot <= 0 || t.File.Name.Length - dot > 12 ? "" : t.File.Name.Substring(dot), new[] { t.File.Size, 1L } } }, -1); }
                long got = Math.Max(0, t.Size - now); freed += got;
                if (got > 0) Journal.Add("Suppression", t.Name, t.Path, got);
            }
            return freed;
        }
    }

    /* ───────── Journal ───────── */
    sealed class Deed { public DateTime Date { get; set; } public string Kind { get; set; } public string Name { get; set; } public string Path { get; set; } public long Size { get; set; } }

    static class Journal
    {
        static string FilePath => Path.Combine(Places.Data, "journal.txt");
        static readonly object Lock = new object();
        public static void Add(string kind, string name, string path, long size)
        {
            lock (Lock) try { Directory.CreateDirectory(Places.Data); File.AppendAllText(FilePath, new JavaScriptSerializer().Serialize(new Deed { Date = DateTime.UtcNow, Kind = kind, Name = name, Path = path, Size = size }) + "\n"); } catch { }
        }
        public static List<Deed> All()
        {
            var l = new List<Deed>(); var j = new JavaScriptSerializer();
            lock (Lock) try { if (File.Exists(FilePath)) foreach (var x in File.ReadAllLines(FilePath)) try { if (x != "") l.Add(j.Deserialize<Deed>(x)); } catch { } } catch { }
            l.Reverse(); return l;
        }
    }

    /* ───────── Mesures en direct ───────── */
    sealed class Proc { public string Name, Title, Path; public int Count; public long Memory; public double Cpu; public List<int> Ids = new List<int>(); public bool Vital; }

    sealed class Live
    {
        [StructLayout(LayoutKind.Sequential)] struct MemStatus { public uint Len, Load; public ulong Total, Free, PageTotal, PageFree, VTotal, VFree, Ext; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        long idle0, all0, net0, up0; DateTime at0; Dictionary<int, double> cpu0 = new Dictionary<int, double>(); DateTime procAt;
        static readonly Dictionary<string, Tuple<string, string>> info = new Dictionary<string, Tuple<string, string>>();
        public double Cpu; public long MemTotal, MemUsed, Down, Up;

        public void Tick()
        {
            GetSystemTimes(out var i, out var k, out var u); long all = k + u;
            if (all0 > 0 && all > all0) Cpu = Math.Max(0, Math.Min(1, 1 - (i - idle0) / (double)(all - all0)));
            idle0 = i; all0 = all;
            var m = new MemStatus { Len = 64 }; GlobalMemoryStatusEx(ref m); MemTotal = (long)m.Total; MemUsed = (long)(m.Total - m.Free);
            long d = 0, s = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                && !n.Description.Contains("Virtual") && !n.Description.Contains("Filter") && !n.Description.Contains("-0000")))
                try { var st = n.GetIPStatistics(); d += st.BytesReceived; s += st.BytesSent; } catch { }
            var now = DateTime.UtcNow; double sec = (now - at0).TotalSeconds;
            if (at0 != default(DateTime) && sec > 0.2) { Down = (long)(Math.Max(0, d - net0) / sec); Up = (long)(Math.Max(0, s - up0) / sec); }
            net0 = d; up0 = s; at0 = now;
        }

        static readonly HashSet<string> Core = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Idle", "System", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso",
            "svchost", "fontdrvhost", "dwm", "explorer", "sihost", "ctfmon", "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg", "spoolsv", "taskhostw", "RuntimeBroker", "conhost", "WUDFHost", "dllhost", "WmiPrvSE", "Ampleur" };
        public static bool Vital(string name, string path) => Core.Contains(name) || (path != null && Places.Under(path, Places.Windows));

        public List<Proc> Processes()
        {
            var map = new Dictionary<string, Proc>(StringComparer.OrdinalIgnoreCase); var cpu = new Dictionary<int, double>();
            var now = DateTime.UtcNow; double span = (now - procAt).TotalMilliseconds * Environment.ProcessorCount;
            foreach (var p in Process.GetProcesses())
                using (p)
                    try
                    {
                        if (p.Id <= 4) continue;
                        var n = p.ProcessName;
                        if (!map.TryGetValue(n, out var g))
                        {
                            if (!info.TryGetValue(n, out var t))
                            {
                                string path = null, title = null;
                                try { path = p.MainModule.FileName; title = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
                                info[n] = t = Tuple.Create(path, string.IsNullOrWhiteSpace(title) ? n : title.Trim());
                            }
                            map[n] = g = new Proc { Name = n, Title = t.Item2, Path = t.Item1, Vital = Vital(n, t.Item1) };
                        }
                        g.Count++; g.Ids.Add(p.Id); g.Memory += p.WorkingSet64;
                        try { var c = p.TotalProcessorTime.TotalMilliseconds; cpu[p.Id] = c; if (cpu0.TryGetValue(p.Id, out var was) && span > 100) g.Cpu += Math.Max(0, (c - was) / span); } catch { }
                    }
                    catch { }
            cpu0 = cpu; procAt = now;
            return map.Values.ToList();
        }
        public static int Stop(Proc g)
        {
            int failed = 0;
            foreach (var id in g.Ids) try { using (var p = Process.GetProcessById(id)) if (string.Equals(p.ProcessName, g.Name, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch (ArgumentException) { } catch { failed++; }
            return failed;
        }
    }

    /* ───────── Santé du PC ───────── */
    enum Mood { Good, Warn, Bad, Info }
    sealed class Fact { public string Group, Icon, Title, Detail, Value; public Mood Mood = Mood.Info; }

    static class Health
    {
        static List<Dictionary<string, object>> Wmi(string scope, string query)
        {
            var l = new List<Dictionary<string, object>>();
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query), new EnumerationOptions { Timeout = TimeSpan.FromSeconds(12) }))
                    foreach (ManagementBaseObject o in s.Get()) using (o) { var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); foreach (var p in o.Properties) d[p.Name] = p.Value; l.Add(d); }
            }
            catch { }
            return l;
        }
        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? Convert.ToString(v)?.Trim() ?? "" : "";
        static long N(Dictionary<string, object> d, string k) { try { return d.TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v) : 0; } catch { return 0; } }
        static string Plural(long n, string one, string many) => n + " " + (n > 1 ? many : one);

        static int Events(string query)
        {
            try { int n = 0; using (var r = new EventLogReader(new EventLogQuery("System", PathType.LogName, query))) for (EventRecord e; n < 500 && (e = r.ReadEvent()) != null; n++) e.Dispose(); return n; } catch { return -1; }
        }

        public static List<Fact> All()
        {
            var l = new List<Fact>(); const string cim = @"\\.\root\cimv2", sto = @"\\.\root\Microsoft\Windows\Storage";
            void Add(string g, string icon, string t, string d, string v, Mood m = Mood.Info) => l.Add(new Fact { Group = g, Icon = icon, Title = t, Detail = d, Value = v, Mood = m });

            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            {
                double free = d.TotalFreeSpace / (double)Math.Max(1, d.TotalSize);
                Add("Disques", "\uEDA2", "Place libre sur " + d.Name.TrimEnd('\\'), free < 0.1 ? "Windows ralentit et les mises à jour échouent sous 10 %" : "Sur " + Fmt.Size(d.TotalSize), Fmt.Size(d.TotalFreeSpace) + " · " + free.ToString("0 %"), free < 0.05 ? Mood.Bad : free < 0.1 ? Mood.Warn : Mood.Good);
            }
            var wear = Wmi(sto, "SELECT * FROM MSFT_StorageReliabilityCounter").ToDictionary(x => S(x, "DeviceId"), x => x);
            foreach (var d in Wmi(sto, "SELECT DeviceId, FriendlyName, MediaType, HealthStatus, Size FROM MSFT_PhysicalDisk"))
            {
                long h = N(d, "HealthStatus"), type = N(d, "MediaType"); var extra = new List<string> { type == 4 ? "SSD" : type == 3 ? "Disque dur" : "Disque", Fmt.Size(N(d, "Size")) };
                long used = 0;
                if (wear.TryGetValue(S(d, "DeviceId"), out var w))
                {
                    used = N(w, "Wear"); if (type == 4) extra.Add("usure " + used + " %");
                    if (N(w, "Temperature") > 0) extra.Add(N(w, "Temperature") + " °C");
                    if (N(w, "PowerOnHours") > 0) extra.Add(N(w, "PowerOnHours").ToString("N0") + " h allumé");
                }
                Add("Disques", "\uEDA2", S(d, "FriendlyName"), string.Join(" · ", extra), h == 0 ? "En bonne santé" : h == 1 ? "À surveiller" : h == 2 ? "Défaillant" : "Inconnu", h == 2 || used >= 95 ? Mood.Bad : h == 1 || used >= 80 ? Mood.Warn : h == 0 ? Mood.Good : Mood.Info);
            }

            var os = Wmi(cim, "SELECT Caption, BuildNumber, LastBootUpTime, InstallDate FROM Win32_OperatingSystem").FirstOrDefault();
            if (os != null)
            {
                Add("Windows", "\uE7F8", S(os, "Caption").Replace("Microsoft ", ""), "Version " + S(os, "BuildNumber") + When(os, "InstallDate", " · installé le "), "");
                try { var up = DateTime.Now - ManagementDateTimeConverter.ToDateTime(S(os, "LastBootUpTime")); Add("Windows", "\uE823", "Allumé depuis", "Un redémarrage règle beaucoup de lenteurs", up.TotalDays >= 1 ? Plural((long)up.TotalDays, "jour", "jours") : Plural((long)up.TotalHours, "heure", "heures"), up.TotalDays > 14 ? Mood.Warn : Mood.Good); } catch { }
            }
            bool reboot = false;
            try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) foreach (var k in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending", @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired" }) using (var x = b.OpenSubKey(k)) reboot |= x != null; } catch { }
            Add("Windows", "\uE895", "Redémarrage en attente", reboot ? "Une mise à jour attend le prochain redémarrage" : "Aucune mise à jour en attente", reboot ? "Oui" : "Non", reboot ? Mood.Warn : Mood.Good);
            int cuts = Events("*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]");
            if (cuts >= 0) Add("Windows", "\uE7BA", "Arrêts brutaux", "Plantages ou coupures sur 30 jours", cuts.ToString(), cuts == 0 ? Mood.Good : cuts > 3 ? Mood.Bad : Mood.Warn);
            int disk = Events("*[System[Provider[@Name='disk' or @Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and (Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]");
            if (disk >= 0) Add("Windows", "\uE7BA", "Erreurs de disque", "Signalées par Windows sur 30 jours", disk.ToString(), disk == 0 ? Mood.Good : Mood.Warn);

            foreach (var a in Wmi(@"\\.\root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            {
                long st = N(a, "productState"); bool on = (st & 0x1000) != 0, fresh = (st & 0x10) == 0;
                Add("Protection", "\uE83D", S(a, "displayName"), on ? fresh ? "Actif et à jour" : "Définitions trop anciennes" : "En retrait", on ? fresh ? "Actif" : "À mettre à jour" : "Inactif", on ? fresh ? Mood.Good : Mood.Warn : Mood.Info);
            }

            var cpu = Wmi(cim, "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor").FirstOrDefault();
            if (cpu != null) Add("Matériel", "\uE950", S(cpu, "Name"), N(cpu, "NumberOfCores") + " cœurs · " + N(cpu, "NumberOfLogicalProcessors") + " threads", "Processeur");
            var ram = Wmi(cim, "SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
            if (ram.Count > 0)
            {
                long max = ram.Min(r => N(r, "Speed")), now = ram.Min(r => N(r, "ConfiguredClockSpeed")); bool slow = now > 0 && max > now + 100;
                Add("Matériel", "\uE964", "Mémoire", Plural(ram.Count, "barrette", "barrettes") + " à " + now + " MT/s" + (slow ? " au lieu de " + max + " : profil XMP / EXPO à activer dans le BIOS" : ""), Fmt.Size(ram.Sum(r => N(r, "Capacity"))), slow ? Mood.Warn : Mood.Good);
            }
            foreach (var g in Wmi(cim, "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController").Where(g => !S(g, "Name").Contains("Basic") && S(g, "DriverVersion") != ""))
            {
                bool old = false; try { old = (DateTime.Now - ManagementDateTimeConverter.ToDateTime(S(g, "DriverDate"))).TotalDays > 365; } catch { }
                Add("Matériel", "\uE7F4", S(g, "Name"), "Pilote " + S(g, "DriverVersion") + When(g, "DriverDate", " du "), old ? "Pilote ancien" : "Carte graphique", old ? Mood.Warn : Mood.Good);
            }
            var mb = Wmi(cim, "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault(); var bios = Wmi(cim, "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
            if (mb != null) Add("Matériel", "\uE964", S(mb, "Product"), S(mb, "Manufacturer") + (bios != null ? " · BIOS " + S(bios, "SMBIOSBIOSVersion") + When(bios, "ReleaseDate", " du ") : ""), "Carte mère");
            var bat = Wmi(cim, "SELECT EstimatedChargeRemaining FROM Win32_Battery").FirstOrDefault();
            if (bat != null) Add("Matériel", "\uE83F", "Batterie", "Charge actuelle", N(bat, "EstimatedChargeRemaining") + " %");
            foreach (var p in Wmi(cim, "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0 AND ConfigManagerErrorCode <> 22 AND ConfigManagerErrorCode <> 45").Take(10))
                Add("Matériel", "\uE7BA", S(p, "Name") == "" ? "Périphérique inconnu" : S(p, "Name"), "Windows signale un problème de pilote (code " + N(p, "ConfigManagerErrorCode") + ")", "Pilote à vérifier", Mood.Warn);
            return l;
        }
        static string When(Dictionary<string, object> d, string k, string before) { try { return before + ManagementDateTimeConverter.ToDateTime(S(d, k)).ToString("d MMM yyyy"); } catch { return ""; } }

        /* Services des logiciels installés (ceux de Windows ne sont pas montrés). */
        public static List<Service> Services()
        {
            var l = new List<Service>();
            foreach (var s in Wmi(@"\\.\root\cimv2", "SELECT Name, DisplayName, PathName, StartMode, State FROM Win32_Service WHERE StartMode <> 'Disabled'"))
                try
                {
                    var path = S(s, "PathName"); if (path == "") continue;
                    path = path.StartsWith("\"") ? path.Split('"')[1] : path.ToLowerInvariant().Contains(".exe") ? path.Substring(0, path.ToLowerInvariant().IndexOf(".exe") + 4) : path;
                    if (Places.Under(path, Places.Windows) || path.IndexOf(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string by = ""; try { by = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() ?? ""; } catch { }
                    if (by.StartsWith("Microsoft")) continue;
                    l.Add(new Service { Name = S(s, "Name"), Title = S(s, "DisplayName"), Company = by, Path = path, Auto = S(s, "StartMode") == "Auto", Running = S(s, "State") == "Running" });
                }
                catch { }
            return l.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    sealed class Service
    {
        public string Name, Title, Company, Path; public bool Auto, Running;
        /// <summary>Automatique ou à la demande. Rien n'est désactivé : le logiciel peut toujours lancer son service.</summary>
        public void Set(bool auto) { if (Name.Contains("\"") || SystemTools.Exec("sc.exe", "config \"" + Name + "\" start= " + (auto ? "auto" : "demand")) != 0) throw new InvalidOperationException(); }
    }
}
