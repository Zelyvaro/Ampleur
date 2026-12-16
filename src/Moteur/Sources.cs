using System;
using System.Collections.Generic;
using System.Linq;

namespace Ampleur
{
    enum Cat { Jeux, Applications, Navigateurs, Dev, Perso, Temp, Windows, Systeme, Autres, Cache }

    /// <summary>Un morceau de disque : un dossier ou un fichier, et le rôle qu'il joue pour sa source.</summary>
    sealed class Part
    {
        public string Label, Path; public long Size; public Node Node; public FileItem File;
        /// <summary>Seulement les fichiers posés directement dans le dossier, pas ses sous-dossiers.</summary>
        public bool Loose;
    }

    /// <summary>D'où vient la place prise : une appli, un jeu, un dossier personnel, une partie de Windows.</summary>
    sealed class Source
    {
        public string Name; public Cat Cat; public List<Part> Parts = new List<Part>(); public AppItem App;
        public long Size => Parts.Sum(p => p.Size);
    }

    /// <summary>Rattache chaque octet du disque à une source, une seule fois : le total des sources est exactement la place utilisée.</summary>
    sealed class Sources
    {
        static HashSet<string> Set(string l) => new HashSet<string>(l.Split('|'), StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> GameDirs = Set("steamapps|SteamLibrary|XboxGames|Epic Games|EpicGames|EA Games|Origin Games|Riot Games|Rockstar Games|Ubisoft Game Launcher|Battle.net|GOG Games|GOG Galaxy|Games|Jeux|Call of Duty");
        /// <summary>Dossiers d'éditeurs : ils regroupent plusieurs applis, on regarde donc à l'intérieur.</summary>
        static readonly HashSet<string> Publishers = Set("Google|Microsoft|Mozilla|Adobe|BraveSoftware|Electronic Arts|Ubisoft|JetBrains|NVIDIA Corporation|NVIDIA|AMD|Intel|Autodesk|Blizzard Entertainment|Logitech|Valve|Programs|Unity|Opera Software|Corsair|Razer|ASUS|MSI|Oracle|Apple|Apple Computer|Wondershare|Native Instruments");
        public static bool IsGameDir(string n) => GameDirs.Contains(n);

        static readonly Dictionary<string, Tuple<string, Cat>> Alias = new Dictionary<string, Tuple<string, Cat>>();
        static void Name(string name, Cat cat, string keys) { foreach (var k in (keys + "|" + name).Split('|')) Alias[Norm(k)] = Tuple.Create(name, cat); }
        static Sources()
        {
            Name("Google Chrome", Cat.Navigateurs, "Chrome|Update|GoogleUpdater"); Name("Microsoft Edge", Cat.Navigateurs, "Edge|EdgeUpdate|EdgeWebView|EdgeCore|Temp Edge|MicrosoftEdge");
            Name("Brave", Cat.Navigateurs, "Brave-Browser|BraveUpdate"); Name("Firefox", Cat.Navigateurs, "Mozilla|Mozilla Firefox|Mozilla Maintenance Service");
            Name("Opera", Cat.Navigateurs, "Opera Stable|Opera Software"); Name("Opera GX", Cat.Navigateurs, "Opera GX Stable"); Name("Vivaldi", Cat.Navigateurs, "Vivaldi");
            Name("Fortnite", Cat.Jeux, "FortniteGame"); Name("FiveM", Cat.Jeux, "CitizenFX|FiveM.app"); Name("Steam", Cat.Jeux, "Steam"); Name("Minecraft", Cat.Jeux, ".minecraft|Minecraft Launcher|Microsoft.4297127D64EC6|MinecraftUWP");
            Name("Roblox", Cat.Jeux, "Roblox"); Name("Epic Games", Cat.Jeux, "EpicGamesLauncher|Epic Games Launcher|Epic|UnrealEngine|UnrealEngineLauncher|Launcher Epic"); Name("Riot Games", Cat.Jeux, "Riot Client|Riot Vanguard");
            Name("EA", Cat.Jeux, "EA Desktop|Origin|EADesktop"); Name("Battle.net", Cat.Jeux, "Battle.net|Blizzard"); Name("Ubisoft Connect", Cat.Jeux, "Ubisoft Game Launcher"); Name("Xbox", Cat.Jeux, "Microsoft.GamingApp|GamingApp|XboxLive|GamingServices");
            Name("Visual Studio Code", Cat.Dev, "Code|.vscode|Microsoft VS Code"); Name("Visual Studio", Cat.Dev, "Microsoft Visual Studio|VisualStudio|Windows Kits|Microsoft SDKs|VSApplicationInsights"); Name(".NET", Cat.Dev, "dotnet|.dotnet|Reference Assemblies|.nuget|NuGet|MSBuild");
            Name("Android", Cat.Dev, ".android|Android|.gradle"); Name("Node.js", Cat.Dev, "nodejs|npm|npm-cache|.npm|node-gyp|pnpm|pnpm-cache|Yarn|electron|electron-builder"); Name("Python", Cat.Dev, "pip|uv|Python|.conda|anaconda3|miniconda3|pypoetry");
            Name("Rust", Cat.Dev, ".cargo|.rustup"); Name("Java", Cat.Dev, ".m2|Java|Eclipse Adoptium|.jdks"); Name("Docker", Cat.Dev, "Docker|.docker|DockerDesktop"); Name("Git", Cat.Dev, "Git|GitHubDesktop|GitHub CLI"); Name("Flutter et Dart", Cat.Dev, "Pub|.dartServer|.pub-cache|flutter");
            Name("Linux (WSL)", Cat.Dev, "wsl|lxss"); Name("Modèles d'IA LM Studio", Cat.Dev, ".lmstudio|LM Studio"); Name("Modèles d'IA Ollama", Cat.Dev, ".ollama|Ollama"); Name("Caches d'outils", Cat.Dev, ".cache"); Name("XAMPP", Cat.Dev, "xampp");
            Name("Pilotes NVIDIA", Cat.Applications, "DXCache|GLCache|NvBackend|NVIDIA App|Installer2|DisplayDriver|Downloader|NVIDIA GeForce Experience"); Name("OneDrive", Cat.Applications, "Microsoft OneDrive"); Name("Microsoft Office", Cat.Applications, "Office|Microsoft Office|Office16|Outlook");
            Name("Spotify", Cat.Applications, "SpotifyMusic|SpotifyAB"); Name("Logitech G HUB", Cat.Applications, "LGHUB|LG HUB"); Name("Microsoft Teams", Cat.Applications, "Teams|MSTeams"); Name("Installeurs gardés par Windows", Cat.Applications, "Package Cache"); Name("Fichiers partagés entre applis", Cat.Applications, "Common Files");
        }
        /// <summary>Noms trop courants pour reconnaître une appli.</summary>
        static readonly HashSet<string> Vague = Set("launcher|client|application|community|update|installer|common|server|desktop|system|tools|runtime|data|cache|files|setup");
        /// <summary>Retrouve un nom connu à partir du nom complet d'une appli : « Microsoft Visual Studio Code (User) ».</summary>
        static bool Known(string name, out Tuple<string, Cat> k)
        {
            if (Alias.TryGetValue(Norm(name), out k)) return true;
            var s = name; int i = s.IndexOf('('); if (i > 0) s = s.Substring(0, i); if (s.StartsWith("Microsoft ")) s = s.Substring(10);
            if (s.StartsWith("Visual Studio ") && !s.StartsWith("Visual Studio Code")) s = "Visual Studio";
            return Alias.TryGetValue(Norm(s), out k);
        }
        static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        readonly Dictionary<string, Source> map = new Dictionary<string, Source>();
        readonly Dictionary<string, AppItem> folders = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> above = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, AppItem> names = new Dictionary<string, AppItem>(), ids = new Dictionary<string, AppItem>();
        readonly List<KeyValuePair<string, AppItem>> ordered;

        Sources(List<AppItem> apps)
        {
            foreach (var a in apps)
            {
                if (a.Id != null) ids[a.Id] = a;
                var k = Norm(a.Name); if (k.Length > 1 && !names.ContainsKey(k)) names[k] = a;
                if (a.Folder == null || Places.Under(Places.Profile, a.Folder)) continue;
                if (!folders.ContainsKey(a.Folder)) folders[a.Folder] = a;
                var last = Norm(Places.Last(a.Folder)); if (last.Length > 3 && !Vague.Contains(last) && !names.ContainsKey(last) && !Alias.ContainsKey(last)) names[last] = a;
                for (var p = Places.Up(a.Folder); p.Length > 3; p = Places.Up(p)) above.Add(p);
            }
            ordered = names.Where(n => n.Key.Length >= 5).OrderBy(n => n.Key.Length).ToList();
        }

        public static List<Source> Build(ScanResult s, List<AppItem> apps)
        {
            var b = new Sources(apps);
            b.Root(s.Root);
            if (s.Hidden > 0) b.Put("Caché ou protégé par Windows", Cat.Cache, "Points de restauration, index du disque, dossiers sans accès", null, null, s.Hidden, "", true);
            return b.map.Values.Where(x => x.Size > 0).OrderByDescending(x => x.Size).ToList();
        }

        /* ───────── Rangement ───────── */
        void Put(string name, Cat cat, string label, Node n, FileItem f, long size, string path, bool loose = false, AppItem app = null)
        {
            if (size <= 0) return;
            // Deux sources de même nom mais de nature différente (appli « Documents », dossier Documents) ne se mélangent pas.
            bool soft = cat == Cat.Applications || cat == Cat.Jeux || cat == Cat.Dev || cat == Cat.Navigateurs || cat == Cat.Autres;
            var key = (soft ? "" : cat + ":") + (Norm(name) == "" ? name : Norm(name));
            if (!map.TryGetValue(key, out var s)) map[key] = s = new Source { Name = name, Cat = cat };
            else if ((s.Cat == Cat.Applications || s.Cat == Cat.Autres) && cat != Cat.Autres) s.Cat = cat;
            if (app != null && s.App == null) s.App = app;
            s.Parts.Add(new Part { Label = label, Node = n, File = f, Size = size, Path = path, Loose = loose });
        }
        void Whole(string name, Cat cat, string label, Node n, string path, AppItem app = null) => Put(name, cat, label, n, null, n.Total, path, false, app);
        void Loose(string name, Cat cat, string label, Node n, string path, AppItem app = null) => Put(name, cat, label, n, null, n.Own, path, true, app);

        /// <summary>À qui appartient un dossier d'après son nom : noms connus d'abord, puis applis installées.</summary>
        void Owned(Node n, string path, Cat fallback, string label, string name = null)
        {
            name = name ?? n.Name;
            var k = Norm(name);
            if (Alias.TryGetValue(k, out var a)) { Whole(a.Item1, a.Item2, label, n, path, names.TryGetValue(Norm(a.Item1), out var x) ? x : null); return; }
            if (!names.TryGetValue(k, out var app) && k.Length >= 5)
                app = ordered.FirstOrDefault(o => o.Key.StartsWith(k) || k.StartsWith(o.Key)).Value;
            if (app != null && Known(app.Name, out var known)) Whole(known.Item1, known.Item2, label, n, path, app);
            else if (app != null) Whole(app.Name, app.Game ? Cat.Jeux : Cat.Applications, label, n, path, app);
            else { name = name.TrimStart('.'); Whole(name.Length == 0 ? path : char.ToUpper(name[0]) + name.Substring(1), fallback, label, n, path); }
        }
        bool App(Node n, string path)
        {
            if (!folders.TryGetValue(path, out var a)) return false;
            var known = Known(a.Name, out var k);
            Whole(known ? k.Item1 : a.Name, known ? k.Item2 : a.Game ? Cat.Jeux : Cat.Applications, a.Game ? "Jeu" : "Programme", n, path, a);
            return true;
        }

        /* ───────── Parcours ───────── */
        void Root(Node r)
        {
            foreach (var f in r.Big)
                if (Eq(f.Name, "hiberfil.sys")) Put("Veille prolongée", Cat.Systeme, "Contenu de la mémoire pendant la veille", null, f, f.Size, f.Path);
                else if (Eq(f.Name, "pagefile.sys") || Eq(f.Name, "swapfile.sys")) Put("Mémoire virtuelle", Cat.Systeme, "Réserve quand la mémoire est pleine", null, f, f.Size, f.Path);
                else Put("Fichiers à la racine", Cat.Autres, f.Name, null, f, f.Size, f.Path);
            long rest = r.Own - r.Big.Sum(f => f.Size);
            Put("Fichiers à la racine", Cat.Autres, "Petits fichiers", r, null, rest, r.Name, true);
            foreach (var d in r.Dirs)
            {
                var p = Places.Join(r.Name, d.Name); var n = d.Name.ToLowerInvariant();
                if (Eq(p, Places.Windows)) WindowsDir(d, p);
                else if (Eq(p, Places.Pf) || Eq(p, Places.Pf86)) Programs(d, p, 0);
                else if (Eq(p, Places.ProgramData)) Data(d, p, "Données communes", 0);
                else if (Eq(p, Places.Users)) foreach (var u in Open(d, p, "Comptes", Cat.Windows)) { if (Eq(u.Item2, Places.Profile)) Profile(u.Item1, u.Item2); else Whole("Compte " + u.Item1.Name, Cat.Perso, "Autre compte de ce PC", u.Item1, u.Item2); }
                else if (n == "$recycle.bin") Whole("Corbeille", Cat.Temp, "Fichiers supprimés, pas encore effacés", d, p);
                else if (n == "system volume information") Whole("Points de restauration", Cat.Systeme, "Sauvegardes automatiques de Windows", d, p);
                else if (n == "windows.old") Whole("Ancienne version de Windows", Cat.Windows, "Gardée après une mise à niveau", d, p);
                else if (n.StartsWith("$") || n == "recovery" || n == "config.msi" || n == "perflogs") Whole("Récupération de Windows", Cat.Systeme, d.Name, d, p);
                else if (Places.PersonalDirs.Any(x => Eq(x, p))) Personal(d, p);
                else General(d, p, Cat.Autres, 0);
            }
        }
        IEnumerable<Tuple<Node, string>> Open(Node n, string path, string owner, Cat cat, string label = "Fichiers du dossier")
        {
            Loose(owner, cat, label, n, path);
            foreach (var d in n.Dirs) yield return Tuple.Create(d, Places.Join(path, d.Name));
        }

        void General(Node n, string path, Cat cat, int depth)
        {
            if (App(n, path)) return;
            if (Eq(n.Name, "steamapps")) { SteamApps(n, path); return; }
            bool game = GameDirs.Contains(n.Name);
            if (depth < 5 && (game || above.Contains(path))) foreach (var c in Open(n, path, n.Name, game ? Cat.Jeux : cat)) General(c.Item1, c.Item2, game ? Cat.Jeux : cat, depth + 1);
            else Owned(n, path, cat, path.Contains(@"\AppData\") || Places.Under(path, Places.ProgramData) ? "Données" : cat == Cat.Jeux ? "Jeu" : "Dossier");
        }

        void Programs(Node n, string path, int depth)
        {
            foreach (var c in Open(n, path, depth == 0 ? "Fichiers partagés entre applis" : n.Name, Cat.Applications))
            {
                var d = c.Item1; var p = c.Item2;
                if (App(d, p)) continue;
                if (Eq(d.Name, "WindowsApps")) { foreach (var x in Open(d, p, "Applis du Microsoft Store", Cat.Applications)) Owned(x.Item1, x.Item2, Cat.Applications, "Programme", Package(x.Item1.Name)); continue; }
                if (Eq(d.Name, "Steam")) { foreach (var x in Open(d, p, "Steam", Cat.Jeux, "Programme")) if (Eq(x.Item1.Name, "steamapps")) SteamApps(x.Item1, x.Item2); else Whole("Steam", Cat.Jeux, "Programme : " + x.Item1.Name, x.Item1, x.Item2); continue; }
                if (GameDirs.Contains(d.Name)) General(d, p, Cat.Jeux, 1);
                else if (depth < 3 && (Publishers.Contains(d.Name) || above.Contains(p))) Programs(d, p, depth + 1);
                else if (d.Name.StartsWith("Windows ") && !Eq(d.Name, "Windows Kits")) Whole("Applis intégrées à Windows", Cat.Windows, d.Name, d, p);
                else Owned(d, p, Cat.Applications, "Programme");
            }
        }

        void SteamApps(Node n, string path)
        {
            string Game(string id) => ids.TryGetValue(id, out var a) ? a.Name : "Steam";
            foreach (var c in Open(n, path, "Steam", Cat.Jeux))
            {
                var name = c.Item1.Name.ToLowerInvariant();
                if (name == "common") foreach (var g in Open(c.Item1, c.Item2, "Steam", Cat.Jeux)) { if (!App(g.Item1, g.Item2)) Whole(g.Item1.Name, Cat.Jeux, "Jeu Steam", g.Item1, g.Item2); }
                else if (name == "workshop") foreach (var w in Open(c.Item1, c.Item2, "Steam", Cat.Jeux))
                    if (Eq(w.Item1.Name, "content")) foreach (var g in Open(w.Item1, w.Item2, "Steam", Cat.Jeux)) Whole(Game(g.Item1.Name), Cat.Jeux, "Mods du Workshop", g.Item1, g.Item2);
                    else Whole("Steam", Cat.Jeux, "Workshop en cours", w.Item1, w.Item2);
                else if (name == "shadercache") foreach (var g in Open(c.Item1, c.Item2, "Steam", Cat.Jeux)) Whole(Game(g.Item1.Name), Cat.Jeux, "Shaders", g.Item1, g.Item2);
                else Whole("Steam", Cat.Jeux, name == "downloading" ? "Téléchargements en cours" : c.Item1.Name, c.Item1, c.Item2);
            }
        }

        void Profile(Node n, string path)
        {
            foreach (var c in Open(n, path, "Réglages du compte", Cat.Windows))
            {
                var d = c.Item1; var p = c.Item2;
                if (Eq(d.Name, "AppData"))
                    foreach (var a in Open(d, p, "Réglages du compte", Cat.Windows)) Data(a.Item1, a.Item2, "Données", 0);
                else if (Places.PersonalDirs.Any(x => Eq(x, p)) || d.Name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) Personal(d, p);
                else if (Places.PersonalDirs.Any(x => Places.Under(x, p)) || above.Contains(p)) foreach (var x in Open(d, p, d.Name, Cat.Perso)) General(x.Item1, x.Item2, Cat.Perso, 1);
                else if (Alias.ContainsKey(Norm(d.Name)) || d.Name.StartsWith(".")) Owned(d, p, Cat.Dev, "Données");
                else Whole(d.Name, Cat.Perso, "Dossier du compte", d, p);
            }
        }

        static readonly Dictionary<string, string> French = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "Desktop", "Bureau" }, { "Downloads", "Téléchargements" }, { "Videos", "Vidéos" }, { "Pictures", "Images" }, { "Music", "Musique" } };
        void Personal(Node n, string path)
        {
            var name = French.TryGetValue(n.Name, out var f) ? f : n.Name;
            foreach (var d in n.Dirs) Whole(name, Cat.Perso, d.Name, d, Places.Join(path, d.Name));
            foreach (var b in n.Big) Put(name, Cat.Perso, b.Name, null, b, b.Size, Places.Join(path, b.Name));
            Put(name, Cat.Perso, "Petits fichiers", n, null, n.Own - n.Big.Sum(b => b.Size), path, true);
        }

        void Data(Node n, string path, string label, int depth)
        {
            foreach (var c in Open(n, path, depth == 0 ? "Fichiers partagés entre applis" : n.Name, Cat.Applications, label))
            {
                var d = c.Item1; var p = c.Item2; var name = d.Name.ToLowerInvariant();
                if (App(d, p)) continue;
                if (depth == 0)
                {
                    if (name == "temp") { Whole("Fichiers temporaires", Cat.Temp, "Laissés par les applis et les installeurs", d, p); continue; }
                    if (name == "crashdumps") { Whole("Rapports de plantage", Cat.Temp, "Copies de mémoire après un plantage", d, p); continue; }
                    if (name == "d3dscache") { Whole("Shaders des jeux", Cat.Temp, "Recalculés par les jeux", d, p); continue; }
                    if (name == "packages") { foreach (var x in Open(d, p, "Applis du Microsoft Store", Cat.Applications)) Owned(x.Item1, x.Item2, Cat.Applications, label, Package(x.Item1.Name)); continue; }
                    if (name == "microsoft")
                    {
                        foreach (var x in Open(d, p, "Windows et services Microsoft", Cat.Windows, label))
                            if (Alias.ContainsKey(Norm(x.Item1.Name))) Owned(x.Item1, x.Item2, Cat.Applications, label);
                            else Whole("Windows et services Microsoft", Cat.Windows, x.Item1.Name, x.Item1, x.Item2);
                        continue;
                    }
                }
                if (name == "programs") Programs(d, p, 1);
                else if (GameDirs.Contains(d.Name)) General(d, p, Cat.Jeux, 1);
                else if (depth < 2 && (Publishers.Contains(d.Name) || above.Contains(p))) Data(d, p, label, depth + 1);
                else Owned(d, p, Cat.Applications, label);
            }
        }

        /// <summary>« Editeur.Appli_1.2_x64__abc » devient « Appli ».</summary>
        static string Package(string s)
        {
            s = s.Split('_')[0]; int i = s.IndexOf('.');
            if (Alias.ContainsKey(Norm(s)) || i < 0) return s;
            return s.Substring(i + 1).Length > 2 ? s.Substring(i + 1) : s;
        }

        static readonly Dictionary<string, string> Win = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "System32", "Cœur de Windows" }, { "SysWOW64", "Cœur de Windows" }, { "SystemApps", "Cœur de Windows" }, { "SystemResources", "Cœur de Windows" }, { "servicing", "Composants et mises à jour" }, { "WinSxS", "Composants et mises à jour" },
            { "SoftwareDistribution", "Composants et mises à jour" }, { "Installer", "Installeurs des applis" }, { "assembly", "Moteur .NET" }, { "Microsoft.NET", "Moteur .NET" }, { "Fonts", "Polices" } };
        static readonly Dictionary<string, string> WinPart = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "WinSxS", "Réserve de composants" }, { "SoftwareDistribution", "Mises à jour téléchargées" }, { "Installer", "Nécessaires pour désinstaller ou réparer" } };
        void WindowsDir(Node n, string path)
        {
            foreach (var c in Open(n, path, "Autres dossiers de Windows", Cat.Windows))
            {
                var d = c.Item1;
                if (Eq(d.Name, "Temp") || Eq(d.Name, "SystemTemp")) Whole("Fichiers temporaires", Cat.Temp, "Laissés par Windows", d, c.Item2);
                else if (Eq(d.Name, "LiveKernelReports") || Eq(d.Name, "Minidump")) Whole("Rapports de plantage", Cat.Temp, "Plantages de Windows", d, c.Item2);
                else Whole(Win.TryGetValue(d.Name, out var o) ? o : "Autres dossiers de Windows", Cat.Windows, WinPart.TryGetValue(d.Name, out var l) ? l : d.Name, d, c.Item2);
            }
        }
    }

    /// <summary>Les mêmes octets, vus par type de fichier.</summary>
    static class Kinds
    {
        static readonly string[][] Map = {
            new[] { "Vidéos", ".mp4 .mkv .avi .mov .webm .wmv .m4v .flv .bk2 .bik .usm" }, new[] { "Images", ".jpg .jpeg .png .gif .webp .bmp .tif .tiff .heic .psd .raw .cr2 .nef .svg .ico .avif" },
            new[] { "Musique et sons", ".mp3 .wav .flac .ogg .m4a .aac .opus .wma .aiff .bank .wem .awc" }, new[] { "Archives", ".zip .rar .7z .tar .gz .xz .zst .bz2 .cab .bak" },
            new[] { "Installeurs et images disque", ".iso .msi .msix .appx .img .apk .vhd .vhdx .vdi .vmdk .qcow2 .dmg .wim .esd" }, new[] { "Programmes", ".exe .dll .sys .so .pyd .node .lib .a .o .obj .pdb .ocx .jar .class .wasm .rlib .rmeta .msp .mui .winmd .pyc .dex" },
            new[] { "Documents", ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .odt .csv .md .rtf .epub" }, new[] { "Données de jeux", ".rpf .scs .pak .ucas .utoc .vpk .assets .ress .resource .bundle .package .forge .big .wad .bin .dat .unity3d .nsp .xci .ttpf .dds .ytd .ydr .yft .ymap .ydd .sig .psarc .bsa .ba2" },
            new[] { "3D et création", ".blend .blend1 .fbx .obj .glb .gltf .max .pim .pmg .pit .aep .prproj .veg .kra" }, new[] { "Modèles d'IA", ".gguf .safetensors .ckpt .onnx .pt .pth .ggml" },
            new[] { "Code et réglages", ".js .ts .tsx .jsx .py .cs .cpp .c .h .hpp .json .xml .html .css .map .lua .rs .go .java .kt .yml .yaml .toml .ini .cfg .sii .sui .ps1 .sh .mjs .cjs .dart" },
            new[] { "Bases et journaux", ".db .sqlite .log .etl .evtx .ldb .wal .db-wal .edb .tmp .dmp .cache .idx .pack .sst .jfm" } };
        static readonly Dictionary<string, string> By = Build();
        static Dictionary<string, string> Build() { var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var m in Map) foreach (var e in m[1].Split(' ')) if (!d.ContainsKey(e)) d[e] = m[0]; return d; }
        public static string Of(string ext) => By.TryGetValue(ext, out var k) ? k : "Autres";
        public static string OfFile(string name) { int i = name.LastIndexOf('.'); return i <= 0 ? "Autres" : Of(name.Substring(i)); }
    }
}
