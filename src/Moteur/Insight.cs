using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Ampleur
{
    sealed class Growth { public string Path; public long Delta; }

    /// <summary>Noms clairs des dossiers connus, et comparaison avec les analyses précédentes.</summary>
    static class Insight
    {
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "hiberfil.sys", "Veille prolongée de Windows" }, { "pagefile.sys", "Mémoire virtuelle de Windows" }, { "swapfile.sys", "Mémoire virtuelle de Windows" },
            { "$Recycle.Bin", "Corbeille" }, { "Windows.old", "Ancienne version de Windows" }, { "Temp", "Fichiers temporaires" },
            { "workshop", "Workshop Steam" }, { "downloading", "Téléchargements Steam en cours" }, { "shadercache", "Shaders Steam" },
            { ".gradle", "Cache Gradle (Android)" }, { ".android", "Émulateurs Android" }, { ".lmstudio", "Modèles d'IA LM Studio" }, { ".ollama", "Modèles d'IA Ollama" },
            { "npm-cache", "Cache npm" }, { "uv", "Cache Python uv" }, { "pip", "Cache Python pip" }, { ".cache", "Caches d'outils" },
            { ".nuget", "Paquets NuGet" }, { ".cargo", "Paquets Rust" }, { "System Volume Information", "Points de restauration" }, { "D3DSCache", "Shaders DirectX" },
            { "$WinREAgent", "Récupération de Windows" }, { "Package Cache", "Installeurs conservés par Windows" }, { "wsl", "Linux sous Windows" } };
        public static string Label(string name) => Known.TryGetValue(name, out var k) ? k : name;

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
