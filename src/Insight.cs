using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Ampleur
{
    enum Cat { Jeux, Applications, Donnees, Perso, Telechargements, Windows, Systeme, Autres, Cache }

    sealed class Culprit { public string Title, Path; public long Size; public Node Node; public FileItem File; }
    sealed class Growth { public string Path; public long Delta; }

    /// <summary>Transforme une arborescence en réponse claire : à quoi sert la place, et qui la prend.</summary>
    static class Insight
    {
        static HashSet<string> Set(params string[] l) => new HashSet<string>(l, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> GameDirs = Set("steamapps", "SteamLibrary", "XboxGames", "Epic Games", "EpicGames", "EA Games", "Origin Games", "Riot Games",
            "Rockstar Games", "Ubisoft Game Launcher", "Battle.net", "GOG Games", "GOG Galaxy", "Games", "Jeux", ".minecraft", "Roblox", "FiveM", "FortniteGame", "Call of Duty");
        static readonly HashSet<string> Opened = Set("steamapps", "common", "Steam", "SteamLibrary", "XboxGames", "Epic Games", "EpicGames", "EA Games", "Origin Games",
            "Riot Games", "Rockstar Games", "Ubisoft Game Launcher", "games", "GOG Games", "Jeux", "Ubisoft", "Electronic Arts");
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "hiberfil.sys", "Veille prolongée de Windows" }, { "pagefile.sys", "Mémoire virtuelle de Windows" }, { "swapfile.sys", "Mémoire virtuelle de Windows" },
            { "$Recycle.Bin", "Corbeille" }, { "Windows.old", "Ancienne version de Windows" }, { "Temp", "Fichiers temporaires" },
            { "workshop", "Workshop Steam" }, { "downloading", "Téléchargements Steam en cours" }, { "shadercache", "Shaders Steam" },
            { ".gradle", "Cache Gradle (Android)" }, { ".android", "Émulateurs Android" }, { ".lmstudio", "Modèles d'IA LM Studio" }, { ".ollama", "Modèles d'IA Ollama" },
            { "npm-cache", "Cache npm" }, { "uv", "Cache Python uv" }, { "pip", "Cache Python pip" }, { ".cache", "Caches d'outils" },
            { ".nuget", "Paquets NuGet" }, { ".cargo", "Paquets Rust" }, { "System Volume Information", "Points de restauration" }, { "D3DSCache", "Shaders DirectX" },
            { "$WinREAgent", "Récupération de Windows" }, { "Package Cache", "Installeurs conservés par Windows" }, { "wsl", "Linux sous Windows" } };
        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        public static string Label(string name) => Known.TryGetValue(name, out var k) ? k : name;

        public static Dictionary<Cat, long> Categories(ScanResult s)
        {
            var sum = Enum.GetValues(typeof(Cat)).Cast<Cat>().ToDictionary(c => c, c => 0L);
            var games = new HashSet<string>(Apps.GameFolders(), StringComparer.OrdinalIgnoreCase);
            var personal = new HashSet<string>(Places.PersonalDirs, StringComparer.OrdinalIgnoreCase);
            void Walk(Node n, string path, Cat cat, int depth)
            {
                if (depth > 0 && depth <= 8 && cat != Cat.Windows && cat != Cat.Jeux)
                {
                    var up = Places.Up(path);
                    bool generic = Eq(n.Name, "Games") || Eq(n.Name, "Jeux");
                    if (games.Contains(path) || (GameDirs.Contains(n.Name) && (!generic || depth <= 2))) cat = Cat.Jeux;
                    else if (Eq(path, Places.Windows) || (depth == 1 && Eq(n.Name, "Windows.old"))) cat = Cat.Windows;
                    else if (depth == 1 && (n.Name.StartsWith("$") || Eq(n.Name, "Recovery") || Eq(n.Name, "System Volume Information"))) cat = Cat.Systeme;
                    else if (Eq(path, Places.Pf) || Eq(path, Places.Pf86) || Eq(path, Places.ProgramData)) cat = Cat.Applications;
                    else if (Eq(path, Places.Users)) cat = Cat.Donnees;
                    else if (Eq(n.Name, "Programs") && Eq(Places.Last(up), "Local")) cat = Cat.Applications;
                    else if (Eq(n.Name, "Downloads") && Eq(Places.Up(up), Places.Users)) cat = Cat.Telechargements;
                    else if (personal.Contains(path) || (Eq(Places.Up(up), Places.Users) &&
                        (n.Name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) || PersoNames.Contains(n.Name)))) cat = Cat.Perso;
                }
                long own = n.Own;
                if (depth == 0)
                    foreach (var f in n.Big.Where(f => Eq(f.Name, "hiberfil.sys") || Eq(f.Name, "pagefile.sys") || Eq(f.Name, "swapfile.sys"))) { sum[Cat.Systeme] += f.Size; own -= f.Size; }
                sum[cat] += own;
                foreach (var d in n.Dirs) Walk(d, Places.Join(path, d.Name), cat, depth + 1);
            }
            Walk(s.Root, s.Root.Name, Cat.Autres, 0);
            sum[Cat.Cache] = s.Hidden;
            return sum;
        }
        static readonly HashSet<string> PersoNames = Set("Desktop", "Documents", "Videos", "Pictures", "Music");

        /// <summary>Les responsables : on ouvre les dossiers fourre-tout jusqu'à tomber sur quelque chose qui a un sens.</summary>
        public static List<Culprit> Culprits(ScanResult s, int max)
        {
            var list = new List<Culprit>();
            long min = Math.Max(300L << 20, s.Used / 400);
            var open = Set(s.Root.Name, Places.Users, Places.Profile, Path.Combine(Places.Profile, "AppData"), Places.Local, Places.Roaming,
                Path.Combine(Places.Profile, @"AppData\LocalLow"), Path.Combine(Places.Local, "Packages"), Path.Combine(Places.Local, "Programs"),
                Places.Pf, Places.Pf86, Places.ProgramData);
            foreach (var p in Places.PersonalDirs) open.Add(p);
            void Walk(Node n)
            {
                foreach (var f in n.Big.Where(f => f.Size >= min)) list.Add(new Culprit { Title = Label(f.Name), Path = f.Path, Size = f.Size, File = f });
                foreach (var d in n.Dirs.Where(d => d.Total >= min))
                {
                    var p = d.Path;
                    if (open.Contains(p) || Opened.Contains(d.Name)) Walk(d);
                    else list.Add(new Culprit { Title = Label(d.Name), Path = p, Size = d.Total, Node = d });
                }
            }
            Walk(s.Root);
            return list.OrderByDescending(c => c.Size).Take(max).ToList();
        }

        /* Historique : une photo des dossiers à chaque analyse, pour montrer ce qui grossit. */
        static string Folder => Path.Combine(Places.Data, "historique");
        // Avec les droits administrateur on voit plus de dossiers : les deux séries ne se comparent pas entre elles.
        static string Prefix(string root) => new string(root.Where(char.IsLetterOrDigit).ToArray()) + (Places.Admin ? "-admin" : "");
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static List<Growth> Compare(ScanResult s, out DateTime? since)
        {
            since = null;
            try
            {
                if (!Directory.Exists(Folder)) return new List<Growth>();
                var last = Directory.GetFiles(Folder, Prefix(s.Root.Name) + "_*.json").OrderByDescending(f => f).FirstOrDefault();
                if (last == null) return new List<Growth>();
                var r = Diff(s.Root, Json.Deserialize<Dictionary<string, long>>(File.ReadAllText(last)));
                since = DateTime.ParseExact(Path.GetFileNameWithoutExtension(last).Split('_')[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                return r;
            }
            catch { return new List<Growth>(); }
        }

        /// <summary>Les dossiers qui ont pris au moins 100 Mo, au niveau le plus précis possible.</summary>
        public static List<Growth> Diff(Node root, Dictionary<string, long> old)
        {
            const long min = 100L << 20;
            var list = new List<Growth>();
            void Walk(Node n, string path)
            {
                long delta = n.Total - (old.TryGetValue(path, out var o) ? o : 0);
                int before = list.Count;
                foreach (var d in n.Dirs.Where(d => d.Total >= min)) Walk(d, Places.Join(path, d.Name));
                if (delta < min) return;
                long told = list.Skip(before).Sum(g => g.Delta);
                if (told >= delta * 0.5) return;
                list.RemoveRange(before, list.Count - before);
                list.Add(new Growth { Path = path, Delta = delta });
            }
            Walk(root, root.Name);
            return list.OrderByDescending(g => g.Delta).Take(8).ToList();
        }

        public static Dictionary<string, long> Photo(Node root)
        {
            var map = new Dictionary<string, long>();
            // Seuil plus bas que celui de la comparaison : un dossier absent de la photo était donc vraiment petit.
            void Walk(Node n, string p)
            {
                if (n.Total < 20L << 20 && n.Parent != null) return;
                map[p] = n.Total;
                foreach (var d in n.Dirs) Walk(d, Places.Join(p, d.Name));
            }
            Walk(root, root.Name);
            return map;
        }

        public static void Save(ScanResult s)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                // Une photo par demi-journée : relancer l'analyse ne doit pas effacer le point de comparaison.
                if (Directory.GetFiles(Folder, Prefix(s.Root.Name) + "_*.json").Any(f => File.GetLastWriteTime(f) > DateTime.Now.AddHours(-12))) return;
                File.WriteAllText(Path.Combine(Folder, Prefix(s.Root.Name) + "_" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".json"), Json.Serialize(Photo(s.Root)));
                foreach (var f in Directory.GetFiles(Folder, Prefix(s.Root.Name) + "_*.json").OrderByDescending(f => f).Skip(10)) File.Delete(f);
            }
            catch { }
        }
    }

    static class Fmt
    {
        static readonly CultureInfo Fr = new CultureInfo("fr-FR");
        public static string Size(long b)
        {
            if (b < 0) return "-" + Size(-b);
            if (b >= 1L << 40) return (b / (double)(1L << 40)).ToString("0.00", Fr) + " To";
            if (b >= 1L << 30) { var g = b / (double)(1L << 30); return g.ToString(g >= 100 ? "0" : "0.0", Fr) + " Go"; }
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0", Fr) + " Mo";
            if (b >= 1024) return (b / 1024).ToString("0", Fr) + " Ko";
            return b + " o";
        }
    }
}
