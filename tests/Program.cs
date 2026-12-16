using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ampleur
{
    /// <summary>Vérifie le moteur sur un faux compte créé dans un dossier de test. « analyse » lit le vrai disque sans rien modifier.</summary>
    static class Tests
    {
        static int bad;
        static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "RATÉ ") + what); if (!ok) bad++; }
        static void Make(string p, int size, int days)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllBytes(p, Enumerable.Range(0, size).Select(i => (byte)(i * 7)).ToArray());
            var t = DateTime.UtcNow.AddDays(-days);
            File.SetCreationTimeUtc(p, t); File.SetLastWriteTimeUtc(p, t);
        }
        static void Age(string dir, int days)
        {
            var t = DateTime.UtcNow.AddDays(-days);
            foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).Reverse().Concat(new[] { dir })) { Directory.SetCreationTimeUtc(d, t); Directory.SetLastWriteTimeUtc(d, t); }
        }

        static int Main(string[] a)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (a.Length > 0 && a[0] == "analyse") { Analyse(); return 0; }
            // Vraie mise à jour d'une copie : « maj <copie d'Ampleur.exe> <version supposée> ».
            if (a.Length > 2 && a[0] == "maj")
            {
                var rel = Updater.Check(new Version(a[2]));
                if (rel == null) { Console.WriteLine("À jour"); return 0; }
                Updater.Swap(a[1], Updater.Download(rel), rel.Sha256);
                Console.WriteLine("Installée : " + rel.Version + " / " + FileVersionInfo.GetVersionInfo(a[1]).FileVersion);
                return 0;
            }
            var root = Path.GetFullPath(a[0]);
            if (Directory.Exists(root)) { Console.WriteLine("Le dossier de test existe déjà"); return 2; }
            Places.Only = root;
            var none = CancellationToken.None;

            // Les garde-fous, avec le vrai compte.
            foreach (var p in new[] { Places.SystemDrive, Places.Windows, Places.Windows + @"\System32\x", Places.Pf + @"\Jeu", Places.Users, Places.Profile, Places.Profile + @"\Desktop",
                Places.Profile + @"\AppData", Places.Local, Places.Roaming, Places.Local + @"\Microsoft\Windows\x", Places.Roaming + @"\Microsoft\Crypto", Places.Users + @"\AutreCompte\x",
                Places.SystemDrive + "pagefile.sys", Places.SystemDrive + "Recovery", Places.Profile + @"\NTUSER.DAT", Places.Profile + @"\Desktop\..\..", @"\\serveur\partage\x", "", null })
                Is(!Places.CanDelete(p), "protégé : " + p);
            foreach (var p in new[] { Places.Profile + @"\Downloads\film.mkv", Places.SystemDrive + @"Games\Un jeu", @"D:\Vidéos\a.mp4", Places.Local + @"\UneAppli\cache" })
                Is(Places.CanDelete(p), "autorisé : " + p);

            Places.SetInstalled(new[] { @"C:\Games\Installé", Places.Profile, Places.Local, null });
            Is(Places.Installed.Count == 1 && !Places.CanDelete(@"C:\Games\Installé\data\a.rpf") && !Places.CanDelete(@"C:\Games") && Places.CanDelete(@"C:\Games\Reste\a.rpf"), "un morceau de jeu installé ne se jette pas");

            // Un faux compte.
            Places.Profile = Path.Combine(root, "compte"); Environment.SetEnvironmentVariable("AMPLEUR_DATA", Path.Combine(root, "donnees"));
            string temp = Places.Local + @"\Temp", ext = Path.Combine(root, "ailleurs");
            Make(temp + @"\vieux\sous\a.bin", 500000, 10); Make(temp + @"\vieux.tmp", 300000, 10);
            Make(temp + @"\lecture seule.tmp", 1000, 10); File.SetAttributes(temp + @"\lecture seule.tmp", FileAttributes.ReadOnly);
            Make(temp + @"\melange\vieux.bin", 1000, 10); Make(temp + @"\melange\neuf.bin", 1000, 0);
            Make(temp + @"\ouvert\a.bin", 1000, 10); Make(temp + @"\ouvert\b.bin", 1000, 10);
            Make(ext + @"\precieux.txt", 1000, 10); Make(temp + @"\avecLien\x.bin", 1000, 10);
            Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + temp + "\\avecLien\\lien\" \"" + ext + "\" & mklink /J \"" + temp + "\\lienDirect\" \"" + ext + "\"") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit();
            foreach (var d in new[] { "vieux", "melange", "ouvert" }) Age(temp + "\\" + d, 10);
            string chrome = Places.Local + @"\Google\Chrome\User Data";
            Make(chrome + @"\Default\Cache\Cache_Data\f_1", 400000, 0); Make(chrome + @"\Default\Login Data", 5000, 0); Make(chrome + @"\Default\Network\Cookies", 5000, 0);
            string disc = Places.Roaming + @"\fauxdiscord";
            Make(disc + @"\Local State", 10, 0); Make(disc + @"\Cache\a", 2000, 0); Make(disc + @"\Local Storage\b", 2000, 0); Make(disc + @"\lockfile", 1, 0);

            var rules = Cleaner.Rules();
            Rule R(string id) => rules.First(r => r.Id == id);
            Is(rules.Where(r => r.Roots.Any()).All(r => r.NeedsAdmin || r.Id == "dumps" || r.Roots.All(x => Places.Under(x, root))), "toutes les cibles du compte sont dans le faux compte");
            Is(!R("bin").Safe, "la corbeille n'est pas cochée d'office");

            using (File.Open(temp + @"\ouvert\a.bin", FileMode.Open, FileAccess.Read, FileShare.None))
            {
                long freed = Cleaner.Clean(R("temp"), none);
                Is(freed >= 801000, "place rendue : " + freed);
            }
            Is(!Directory.Exists(temp + @"\vieux") && !File.Exists(temp + @"\vieux.tmp") && !File.Exists(temp + @"\lecture seule.tmp"), "vieux fichiers supprimés");
            Is(File.Exists(temp + @"\melange\vieux.bin"), "dossier contenant un fichier récent gardé en entier");
            Is(File.Exists(temp + @"\ouvert\a.bin"), "fichier ouvert gardé");
            Is(File.Exists(ext + @"\precieux.txt"), "les liens ne sont pas suivis");
            Is(Native.Delete(temp + @"\avecLien", none) == 0 && File.Exists(ext + @"\precieux.txt"), "supprimer un dossier contenant un lien garde la cible");

            Cleaner.Clean(R("chrome"), none);
            Is(!Directory.Exists(chrome + @"\Default\Cache\Cache_Data"), "cache Chrome vidé");
            Is(File.Exists(chrome + @"\Default\Login Data") && File.Exists(chrome + @"\Default\Network\Cookies"), "mots de passe et cookies intacts");
            Is(Cleaner.Clean(R("appli:fauxdiscord"), none) == 0 && File.Exists(disc + @"\Cache\a"), "appli ouverte : rien touché");
            File.Delete(disc + @"\lockfile");
            Is(Cleaner.Clean(R("appli:fauxdiscord"), none) > 0 && File.Exists(disc + @"\Local Storage\b"), "appli fermée : cache vidé, données gardées");

            // Analyse, gros caches inconnus, doublons, évolution.
            const int M = 1 << 20;
            void Big(string p, int mo, byte v, int change = -1) { Directory.CreateDirectory(Path.GetDirectoryName(p)); var b = Enumerable.Repeat(v, mo * M).ToArray(); if (change >= 0) b[change] ^= 1; File.WriteAllBytes(p, b); }
            var doc = Places.Profile + @"\Documents";
            Big(doc + @"\a.bin", 12, 1); Big(doc + @"\copie\a (1).bin", 12, 1); Big(doc + @"\presque.bin", 12, 1, 3 * M);
            Big(Places.Local + @"\Inconnu\data\cache\x", 210, 2);
            var scan = new Scanner().Run(root, none).Result;
            long real = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.Contains("lien")).Sum(f => new FileInfo(f).Length);
            Is(Math.Abs(scan.Root.Total - real) < 200000, "total analysé " + scan.Root.Total + " / réel " + real);
            var unk = Cleaner.Unknown(scan.Root, rules);
            Is(unk.Count == 1 && !unk[0].Safe && unk[0].Name == "Cache Inconnu", "cache inconnu repéré, non coché");
            var photo = Insight.Photo(scan.Root);
            Big(doc + @"\nouveau\gros.bin", 150, 5);
            var apres = new Scanner().Run(root, none).Result;
            var diff = Insight.Diff(apres.Root, photo);
            Is(diff.Count == 1 && diff[0].Path.EndsWith("nouveau"), "évolution : " + string.Join(", ", diff.Select(d => d.Path)));
            var dup = Duplicates.Find(scan.Root, _ => { }, none, Places.CanDelete);
            Is(Duplicates.Personal(@"D:\Films\a.mkv") && !Duplicates.Personal(@"D:\Projet\node_modules\x\a.bin") && !Duplicates.Personal(@"D:\Outil\a.dll") && !Duplicates.Personal(@"D:\.cache\a.bin"), "doublons : pièces de programmes écartées");
            Is(dup.Count == 1 && dup[0].Count == 2 && dup[0].All(f => !f.Name.Contains("presque")), "doublons : un groupe de deux, le presque identique écarté");
            var n = scan.Root.Find(doc); long before = scan.Root.Total, taille = n.Total; n.Detach();
            Is(scan.Root.Total == before - taille && scan.Root.Find(doc) == null, "retrait d'un dossier de l'analyse");

            // Sources : chaque octet compté une fois, et rangé au bon endroit.
            string pf = Places.Pf, pf86 = Places.Pf86, pd = Places.ProgramData, win = Places.Windows;
            var pc = Path.Combine(root, "pc"); Places.Profile = pc + @"\Users\moi"; Places.Pf = pc + @"\Program Files"; Places.Pf86 = pc + @"\Program Files (x86)"; Places.ProgramData = pc + @"\ProgramData"; Places.Windows = pc + @"\Windows";
            Big(Places.Pf86 + @"\Steam\steamapps\common\MonJeu\a.pak", 12, 1); Big(Places.Pf86 + @"\Steam\steamapps\workshop\content\42\1\m.scs", 11, 1); Big(Places.Pf86 + @"\Steam\steam.exe", 10, 1);
            Big(Places.Pf + @"\Super Outil\outil.exe", 10, 1); Big(Places.Roaming + @"\SuperOutil\donnees.db", 13, 1); Big(Places.Local + @"\Google\Chrome\User Data\x", 10, 1); Big(Places.Pf + @"\Google\Chrome\chrome.exe", 10, 1);
            Big(Places.Local + @"\Temp\t.tmp", 10, 1); Big(Places.Windows + @"\System32\a.dll", 10, 1); Big(pc + @"\hiberfil.sys", 14, 1); Big(pc + @"\Truc\b.bin", 10, 1);
            var vue = new Scanner().Run(pc, none).Result; vue.Size = vue.Root.Total; vue.Free = 0;
            var apps = new System.Collections.Generic.List<AppItem> { new AppItem { Name = "Mon Jeu", Id = "42", Game = true, Folder = Places.Pf86 + @"\Steam\steamapps\common\MonJeu", Uninstall = "x", Source = "Steam" }, new AppItem { Name = "Super Outil 3", Folder = Places.Pf + @"\Super Outil", Uninstall = "x", Source = "" } };
            var src = Sources.Build(vue, apps);
            long De(string nom, Cat cat) => (src.FirstOrDefault(x => x.Name == nom && x.Cat == cat)?.Size ?? 0) / M;
            Is(src.Sum(x => x.Size) == vue.Root.Total, "sources : total exact " + src.Sum(x => x.Size) + " / " + vue.Root.Total);
            Is(De("Mon Jeu", Cat.Jeux) == 23, "sources : jeu et ses mods réunis"); Is(De("Super Outil 3", Cat.Applications) == 23, "sources : programme et données réunis");
            Is(De("Google Chrome", Cat.Navigateurs) == 20 && De("Steam", Cat.Jeux) == 10, "sources : navigateur et Steam"); Is(De("Fichiers temporaires", Cat.Temp) == 10 && De("Veille prolongée", Cat.Systeme) == 14 && De("Truc", Cat.Autres) == 10, "sources : temporaires, veille, autres");
            Is(vue.Types.Sum(t => t.Value[0]) == vue.Root.Total, "types : total exact");
            Places.Pf = pf; Places.Pf86 = pf86; Places.ProgramData = pd; Places.Windows = win; Places.Profile = Path.Combine(root, "compte");

            // Suppression directe, uniquement dans le dossier de test.
            bool dehors = false; try { Native.Delete(Path.Combine(Path.GetTempPath(), "ampleur-" + Guid.NewGuid()), none); } catch (InvalidOperationException) { dehors = true; }
            Is(dehors, "verrou de test : rien hors du dossier de test");
            int lignes = Journal.All().Count;
            var interdit = Places.Roaming + @"\Microsoft\Crypto\cle"; Make(interdit, 5000, 1);
            var arbre = new Scanner().Run(root, none).Result.Root; Target Cible(string p) { var d = arbre.Find(p); var f = d == null ? arbre.Find(Places.Up(p)).Big.First(b => b.Name == Places.Last(p)) : null; return new Target { Path = p, Name = Places.Last(p), Node = d, File = f, Size = d?.Total ?? f.Size }; }
            var c1 = Cible(doc + @"\nouveau"); var c2 = Cible(doc + @"\presque.bin"); var c3 = Cible(doc + @"\a.bin"); long avant = arbre.Total, bac = Native.BinSize();
            File.SetLastWriteTimeUtc(doc + @"\a.bin", DateTime.UtcNow.AddHours(1));
            long rendu = Remover.Run(new System.Collections.Generic.List<Target> { c1, c2, c3, new Target { Path = Places.Up(interdit), Name = "Crypto" } }, (i, t) => { }, none, out int gardes);
            Is(rendu == 162L * M && gardes == 2 && !Directory.Exists(doc + @"\nouveau") && !File.Exists(doc + @"\presque.bin"), "suppression directe : " + rendu / M + " Mo, " + gardes + " gardés");
            Is(File.Exists(doc + @"\a.bin") && File.Exists(interdit), "fichier modifié depuis l'analyse et dossier protégé laissés en place");
            Is(arbre.Total == avant - rendu && Native.BinSize() == bac, "analyse à jour, rien dans la corbeille");
            Make(doc + @"\mixte\libre.bin", 50000, 1); Make(doc + @"\mixte\pris.bin", 50000, 1); arbre = new Scanner().Run(root, none).Result.Root;
            using (File.Open(doc + @"\mixte\pris.bin", FileMode.Open, FileAccess.Read, FileShare.None)) rendu = Remover.Run(new System.Collections.Generic.List<Target> { Cible(doc + @"\mixte") }, (i, t) => { }, none, out gardes);
            Is(gardes == 1 && File.Exists(doc + @"\mixte\pris.bin") && !File.Exists(doc + @"\mixte\libre.bin") && rendu > 0 && arbre.Find(doc + @"\mixte").Total < 60000, "dossier en partie utilisé : reste affiché à sa nouvelle taille");
            var jl = Journal.All(); Is(jl.Count == lignes + 3 && jl[0].Name == "mixte" && jl[2].Size == 150L * M, "journal des suppressions") ; Is(lignes > 0, "journal des nettoyages");
            Is(Live.Vital("lsass", null) && Live.Vital("truc", Places.Windows + @"\System32\truc.exe") && !Live.Vital("chrome", @"C:\Program Files\chrome.exe"), "processus de Windows protégés");

            // Mise à jour.
            string Json(string tag, string url, string digest) => "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"Ampleur.exe\",\"size\":5,\"browser_download_url\":\"" + url + "\",\"digest\":" + digest + "}]}";
            string bon = "https://github.com/" + Updater.Repo + "/releases/download/v2.0.0/Ampleur.exe", sha = "\"sha256:" + new string('a', 64) + "\""; var v1 = new Version(1, 0, 0);
            Is(Updater.Parse(Json("v2.0.0", bon, sha), v1)?.Version == new Version(2, 0, 0), "nouvelle version proposée");
            Is(Updater.Parse(Json("v1.0.0", bon, sha), v1) == null && Updater.Parse(Json("v0.9.0", bon, sha), v1) == null, "même version ou plus ancienne ignorée");
            Is(Updater.Parse(Json("v2.0.0", bon, "null"), v1) == null && Updater.Parse(Json("v2.0.0", "https://exemple.test/Ampleur.exe", sha), v1) == null, "release sans empreinte ou lien étranger refusés");
            var copie = Path.Combine(root, "copie.exe"); File.WriteAllText(copie, "ancien"); var data = new byte[] { 1, 2, 3 };
            bool refuse = false; try { Updater.Swap(copie, data, new string('0', 64)); } catch (InvalidDataException) { refuse = true; }
            Is(refuse && File.ReadAllText(copie) == "ancien", "fichier abîmé refusé, ancienne version intacte");
            Updater.Swap(copie, data, "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"); Updater.CleanUp(copie);
            Is(File.ReadAllBytes(copie).Length == 3 && !File.Exists(copie + ".ancien"), "remplacement du logiciel");

            Console.WriteLine(bad == 0 ? "TOUT EST BON" : bad + " ÉCHEC(S)");
            return bad == 0 ? 0 : 1;
        }

        static void Analyse()
        {
            var s = new Scanner().Run(Places.SystemDrive, CancellationToken.None).Result;
            Console.WriteLine($"{s.Time.TotalSeconds:0.0} s, {s.Files} fichiers, {s.Denied} refusés, compté {Fmt.Size(s.Root.Total)}, occupé {Fmt.Size(s.Used)}, caché {Fmt.Size(s.Hidden)}");
            var w0 = Stopwatch.StartNew(); var src = Sources.Build(s, Apps.All(s.Root));
            Console.WriteLine($"Sources : {src.Count}, total {Fmt.Size(src.Sum(x => x.Size))}, écart {src.Sum(x => x.Size) - s.Root.Total - s.Hidden} octets, {w0.ElapsedMilliseconds} ms");
            foreach (var g in src.GroupBy(x => x.Cat).OrderByDescending(g => g.Sum(x => x.Size)))
            {
                Console.WriteLine("== " + g.Key + " " + Fmt.Size(g.Sum(x => x.Size)) + " (" + g.Count() + ")");
                foreach (var x in g.Take(16)) Console.WriteLine(Fmt.Size(x.Size).PadLeft(10) + "  " + x.Name + (x.App != null ? " *" : "") + "  < " + string.Join(" | ", x.Parts.OrderByDescending(p => p.Size).Take(4).Select(p => p.Label + " " + Fmt.Size(p.Size) + " " + p.Path)));
            }
            foreach (var k in s.Types.GroupBy(t => Kinds.Of(t.Key)).OrderByDescending(k => k.Sum(t => t.Value[0]))) Console.WriteLine(Fmt.Size(k.Sum(t => t.Value[0])).PadLeft(10) + "  " + k.Key + "  " + string.Join(" ", k.OrderByDescending(t => t.Value[0]).Take(6).Select(t => t.Key + "=" + Fmt.Size(t.Value[0]))));
            foreach (var f in Health.All()) Console.WriteLine($"[{f.Mood}] {f.Group} | {f.Title} | {f.Detail} | {f.Value}");
            foreach (var v in Health.Services()) Console.WriteLine($"service {v.Title} | {v.Company} | auto {v.Auto} | actif {v.Running}");
            var live = new Live(); live.Tick(); live.Processes(); Thread.Sleep(1000); live.Tick();
            Console.WriteLine($"CPU {live.Cpu:0 %}, mémoire {Fmt.Size(live.MemUsed)} / {Fmt.Size(live.MemTotal)}, reçu {Fmt.Size(live.Down)}/s");
            foreach (var p in live.Processes().OrderByDescending(p => p.Memory).Take(10)) Console.WriteLine($"  {p.Title} x{p.Count} {Fmt.Size(p.Memory)} {p.Cpu:0.0 %} vital {p.Vital}");
            var rules = Cleaner.Rules(); rules.AddRange(Cleaner.Unknown(s.Root, rules));
            foreach (var r in rules) { Cleaner.Measure(r, CancellationToken.None); if (r.Size > 0) Console.WriteLine($"{Fmt.Size(r.Size),9}  {(r.Safe ? "[x]" : "[ ]")} {r.Name}{(r.IsBusy ? " (ouvert)" : "")} | {r.Sub}"); }
            foreach (var x in Apps.All(s.Root).Take(15)) Console.WriteLine(Fmt.Size(x.Size).PadLeft(9) + "  " + x.Name + " / " + x.Source + " / " + x.Played);
            var w = Stopwatch.StartNew(); Places.SetInstalled(Apps.All(null).Select(x => x.Folder));
            var dup = Duplicates.Find(s.Root, _ => { }, CancellationToken.None);
            Console.WriteLine($"Doublons : {dup.Count} groupes, {Fmt.Size(dup.Sum(g => g[0].Size * (g.Count - 1)))}, {w.Elapsed.TotalSeconds:0} s");
            foreach (var g in dup.Take(8)) Console.WriteLine(Fmt.Size(g[0].Size).PadLeft(9) + "  " + string.Join(" = ", g.Take(3).Select(f => f.Path)));
            foreach (var x in Startup.All()) Console.WriteLine((x.On ? "actif   " : "inactif ") + x.Name + " | " + x.Place);
        }
    }
}
