using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace Ampleur
{
    sealed class Entry { public string Path; public long Size; }

    /// <summary>Une ligne du nettoyage : ce qu'elle vise, et ce qui a été trouvé.</summary>
    sealed class Rule
    {
        public string Id, Name, Sub;
        /// <summary>Se recrée tout seul, sans rien perdre : coché d'office.</summary>
        public bool Safe;
        public bool NeedsAdmin;
        /// <summary>Âge minimum : un élément touché depuis moins longtemps est laissé tranquille.</summary>
        public int Days;
        /// <summary>Dossiers dont on vide le contenu.</summary>
        public List<string> Roots = new List<string>();
        /// <summary>Fichiers précis à supprimer.</summary>
        public List<string> FilesOnly = new List<string>();
        /// <summary>Dossiers de profil (navigateur, appli) à ne pas toucher tant que l'appli tourne.</summary>
        public Func<bool> Busy = () => false;
        public Func<long> Measure; public Action Act;

        public List<Entry> Found = new List<Entry>();
        public long Size; public bool IsBusy;
    }

    static class Cleaner
    {
        /// <summary>Développe les « * » d'un chemin, dossier par dossier.</summary>
        public static IEnumerable<string> Glob(string pattern)
        {
            var parts = pattern.Split('\\');
            IEnumerable<string> at = new[] { parts[0] + "\\" };
            foreach (var part in parts.Skip(1))
            {
                at = at.SelectMany(b =>
                {
                    if (!part.Contains("*")) { var p = Places.Join(b, part); return Native.Exists(p) ? new[] { p } : new string[0]; }
                    try { return Directory.GetDirectories(b, part).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0); }
                    catch { return new string[0]; }
                }).ToList();
            }
            return at;
        }

        static bool Running(params string[] names) => names.Any(n => { try { var p = Process.GetProcessesByName(n); foreach (var x in p) x.Dispose(); return p.Length > 0; } catch { return false; } });

        public static List<Rule> Rules()
        {
            string L = Places.Local, R = Places.Roaming, W = Places.Windows, D = Places.ProgramData, P = Places.Profile, S = Places.SystemDrive;
            var list = new List<Rule>();
            Rule Add(string id, string name, string sub, bool safe, int days, params string[] globs)
            {
                var r = new Rule { Id = id, Name = name, Sub = sub, Safe = safe, Days = days };
                foreach (var g in globs) r.Roots.AddRange(Glob(g));
                list.Add(r);
                return r;
            }

            Add("temp", "Fichiers temporaires", "Inutilisés depuis plus de 3 jours", true, 3, L + @"\Temp");
            Add("wintemp", "Fichiers temporaires de Windows", "Inutilisés depuis plus de 3 jours", true, 3, W + @"\Temp", W + @"\SystemTemp").NeedsAdmin = true;
            Add("wu", "Mises à jour Windows déjà téléchargées", "Plus de 7 jours", true, 7, W + @"\SoftwareDistribution\Download",
                W + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache").NeedsAdmin = true;
            var dumps = Add("dumps", "Rapports de plantage", "Copies de mémoire et erreurs envoyées à Microsoft", true, 1, L + @"\CrashDumps", L + @"\Microsoft\Windows\WER\ReportArchive", L + @"\Microsoft\Windows\WER\ReportQueue");
            if (Places.Admin)
            {
                foreach (var g in new[] { W + @"\Minidump", W + @"\LiveKernelReports", D + @"\Microsoft\Windows\WER\ReportArchive", D + @"\Microsoft\Windows\WER\ReportQueue" }) dumps.Roots.AddRange(Glob(g));
                dumps.FilesOnly.Add(W + @"\MEMORY.DMP");
            }

            // Navigateurs : uniquement le cache. Mots de passe, historique, cookies et onglets ne sont pas visés.
            void Browser(string id, string name, params string[] datas)
            {
                var found = datas.SelectMany(Glob).ToList();
                if (found.Count == 0) return;
                var r = Add(id, name, "Cache du navigateur", true, 0);
                foreach (var b in found)
                    foreach (var c in new[] { "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "DawnGraphiteCache", "DawnWebGPUCache" })
                    { r.Roots.AddRange(Glob(b + "\\" + c)); r.Roots.AddRange(Glob(b + @"\*\" + c)); }
                r.Busy = () => found.Any(b => Native.Exists(b + @"\lockfile"));
            }
            Browser("chrome", "Google Chrome", L + @"\Google\Chrome\User Data");
            Browser("edge", "Microsoft Edge", L + @"\Microsoft\Edge\User Data");
            Browser("brave", "Brave", L + @"\BraveSoftware\Brave-Browser\User Data");
            Browser("vivaldi", "Vivaldi", L + @"\Vivaldi\User Data");
            var opera = Glob(L + @"\Opera Software\*").ToList();
            if (opera.Count > 0)
            {
                var r = Add("opera", "Opera", "Cache du navigateur", true, 0);
                foreach (var b in opera) foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) { r.Roots.AddRange(Glob(b + "\\" + c)); r.Roots.AddRange(Glob(b + @"\*\" + c)); }
                r.Busy = () => Running("opera");
            }
            var fox = Glob(L + @"\Mozilla\Firefox\Profiles\*\cache2").ToList();
            if (fox.Count > 0) { var r = Add("firefox", "Firefox", "Cache du navigateur", true, 0); r.Roots = fox; r.Busy = () => Running("firefox"); }

            // Applis bâties sur Chromium (Discord, Slack, Teams…) : reconnues à leur fichier « Local State ».
            foreach (var b in Glob(R + @"\*").Where(b => File.Exists(b + @"\Local State")))
            {
                var name = Path.GetFileName(b);
                if (name.StartsWith("Opera", StringComparison.OrdinalIgnoreCase)) continue;
                var r = Add("appli:" + name, char.ToUpper(name[0]) + name.Substring(1), "Cache de l'application", true, 0);
                foreach (var c in new[] { "Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache" }) r.Roots.AddRange(Glob(b + "\\" + c));
                r.Busy = () => Native.Exists(b + @"\lockfile") || Running(name);
            }

            // À vérifier : rien de personnel, mais à retélécharger ou à recalculer.
            list.Add(new Rule { Id = "bin", Name = "Corbeille", Sub = "Définitif, sur tous les disques", Measure = Native.BinSize, Act = Native.EmptyBin });
            if (Directory.Exists(S + "Windows.old"))
                list.Add(new Rule { Id = "winold", Name = "Ancienne version de Windows", Sub = "Empêche de revenir à la version précédente", NeedsAdmin = true,
                    Measure = () => SizeOf(S + "Windows.old", out _, CancellationToken.None), Act = SystemTools.RemoveWindowsOld });
            Add("shaders", "Shaders des jeux", "Recalculés au prochain lancement, avec des saccades au début", false, 0, L + @"\D3DSCache", L + @"\NVIDIA\DXCache", L + @"\NVIDIA\GLCache",
                P + @"\AppData\LocalLow\NVIDIA\PerDriverVersion\DXCache", L + @"\AMD\DxCache", L + @"\AMD\DxcCache", L + @"\AMD\VkCache", L + @"\Intel\ShaderCache");
            Add("drivers", "Installeurs de pilotes graphiques", "Restes laissés après installation", false, 7, S + @"NVIDIA\DisplayDriver", S + @"AMD", D + @"\NVIDIA Corporation\Downloader").NeedsAdmin = true;
            var fivem = Add("fivem", "FiveM : cache des serveurs", "Retéléchargé en rejoignant un serveur", false, 0, L + @"\FiveM\FiveM.app\data\server-cache", L + @"\FiveM\FiveM.app\data\server-cache-priv");
            fivem.Busy = () => Running("FiveM");
            Add("npm", "Cache npm", "Développement", false, 0, L + @"\npm-cache\_cacache", R + @"\npm-cache\_cacache");
            Add("pip", "Caches Python", "Développement : pip et uv", false, 0, L + @"\pip\cache", L + @"\uv\cache");
            Add("gradle", "Cache Gradle", "Développement Android", false, 0, P + @"\.gradle\caches").Busy = () => Running("studio64");
            Add("nuget", "Cache NuGet", "Développement .NET", false, 0, P + @"\.nuget\packages", L + @"\NuGet\v3-cache");
            Add("cargo", "Cache Rust", "Développement", false, 0, P + @"\.cargo\registry\cache", P + @"\.cargo\registry\src");
            Add("yarn", "Caches Yarn et pnpm", "Développement", false, 0, L + @"\Yarn\Cache", L + @"\pnpm-cache");

            return list;
        }

        /// <summary>Les gros dossiers « cache » d'applis inconnues, repérés dans l'analyse. Jamais cochés d'office.</summary>
        public static List<Rule> Unknown(Node root, List<Rule> known)
        {
            var list = new List<Rule>();
            foreach (var b in new[] { Places.Local, Places.Roaming, Path.Combine(Places.Profile, @"AppData\LocalLow") })
            {
                var top = root.Find(b);
                if (top == null) continue;
                foreach (var app in top.Dirs.ToList())
                {
                    if (new[] { "Microsoft", "Packages", "Temp", "Programs", "Ampleur" }.Contains(app.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    void Walk(Node n, int depth)
                    {
                        var name = n.Name.ToLowerInvariant();
                        if (name == "cache" || name == "caches" || name == ".cache")
                        {
                            var p = n.Path;
                            if (n.Total >= 200L << 20 && !known.Any(k => k.Roots.Any(r => Places.Under(r, p) || Places.Under(p, r))))
                                list.Add(new Rule { Id = "cache:" + p, Name = "Cache " + app.Name, Sub = p, Roots = { p } });
                            return;
                        }
                        if (depth < 3) foreach (var d in n.Dirs) Walk(d, depth + 1);
                    }
                    Walk(app, 0);
                }
            }
            return list;
        }

        /// <summary>Taille réelle et date la plus récente de tout ce que contient un élément.</summary>
        public static long SizeOf(string path, out DateTime newest, CancellationToken ct)
        {
            long sum = 0; var last = DateTime.MinValue;
            var todo = new Stack<string>(); todo.Push(path);
            var items = new List<Native.FindData>();
            while (todo.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var p = todo.Pop();
                // Un dossier illisible ne peut pas être jugé vieux : on le considère comme récent.
                if (!Native.List(p, items)) { last = DateTime.MaxValue; continue; }
                foreach (var d in items)
                {
                    if (d.Newest > last) last = d.Newest;
                    if (d.IsLink) continue;
                    if (d.IsDir) todo.Push(Places.Join(p, d.Name));
                    else sum += d.IsSpecial ? Native.DiskSize(Places.Join(p, d.Name), d.Size) : d.Size;
                }
            }
            newest = last;
            return sum;
        }

        public static void Measure(Rule r, CancellationToken ct)
        {
            r.Found.Clear(); r.Size = 0; r.IsBusy = r.Busy();
            if (r.Measure != null) { r.Size = r.Measure(); return; }
            var limit = DateTime.UtcNow.AddDays(-r.Days);
            var self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var items = new List<Native.FindData>();
            foreach (var root in r.Roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Native.ThroughLink(root) || !Native.List(root, items)) continue;
                foreach (var d in items.ToList())
                {
                    if (d.IsLink) continue;
                    var p = Places.Join(root, d.Name);
                    if (Places.Under(self, p)) continue;
                    long size = d.IsSpecial ? Native.DiskSize(p, d.Size) : d.Size;
                    var newest = d.Newest;
                    if (d.IsDir) { size = SizeOf(p, out var inside, ct); if (inside > newest) newest = inside; }
                    if (r.Days > 0 && newest > limit) continue;
                    r.Found.Add(new Entry { Path = p, Size = size }); r.Size += size;
                }
            }
            foreach (var f in r.FilesOnly)
                if (File.Exists(f)) { var s = new FileInfo(f).Length; r.Found.Add(new Entry { Path = f, Size = s }); r.Size += s; }
        }

        /// <summary>Exécute une ligne. Renvoie la place réellement rendue ; ce qui est utilisé reste en place.</summary>
        public static long Clean(Rule r, CancellationToken ct)
        {
            if (r.Busy()) return 0;
            if (r.Act != null) { long was = r.Measure(); r.Act(); long got = Math.Max(0, was - r.Measure()); if (got > 0) Journal.Add("Nettoyage", r.Name, r.Sub, got); return got; }
            long freed = 0;
            // Nouvelle mesure juste avant de supprimer : l'état du disque a pu changer depuis l'affichage.
            Measure(r, ct);
            foreach (var e in r.Found.ToList())
            {
                ct.ThrowIfCancellationRequested();
                if (Native.ThroughLink(e.Path)) continue;
                int kept = Native.Delete(e.Path, ct);
                if (kept == 0) { freed += e.Size; continue; }
                long left = Directory.Exists(e.Path) ? SizeOf(e.Path, out _, ct) : File.Exists(e.Path) ? e.Size : 0;
                freed += Math.Max(0, e.Size - left);
            }
            if (freed > 0) Journal.Add("Nettoyage", r.Name, r.Sub, freed);
            return freed;
        }
    }
}
