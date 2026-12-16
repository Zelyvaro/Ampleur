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
            Places.Profile = Path.Combine(root, "compte");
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

            var jete = ext + @"\test corbeille Ampleur.txt"; Make(jete, 100, 0);
            Is(Native.Recycle(IntPtr.Zero, jete) && File.Exists(ext + @"\precieux.txt"), "mise à la corbeille");

            Console.WriteLine(bad == 0 ? "TOUT EST BON" : bad + " ÉCHEC(S)");
            return bad == 0 ? 0 : 1;
        }

        static void Analyse()
        {
            var s = new Scanner().Run(Places.SystemDrive, CancellationToken.None).Result;
            Console.WriteLine($"{s.Time.TotalSeconds:0.0} s, {s.Files} fichiers, {s.Denied} refusés, compté {Fmt.Size(s.Root.Total)}, occupé {Fmt.Size(s.Used)}, caché {Fmt.Size(s.Hidden)}");
            foreach (var c in Insight.Categories(s)) Console.WriteLine("  " + c.Key + " " + Fmt.Size(c.Value));
            foreach (var c in Insight.Culprits(s, 25)) Console.WriteLine(Fmt.Size(c.Size).PadLeft(9) + "  " + c.Title + "  [" + c.Path + "]");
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
