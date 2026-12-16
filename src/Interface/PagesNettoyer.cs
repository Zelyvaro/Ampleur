using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Ampleur
{
    /// <summary>Faire de la place : nettoyage, doublons, désinstallation, et toute suppression choisie à la main.</summary>
    public partial class MainWindow
    {
        /* ───────── Sélection et suppression directe ───────── */
        readonly Dictionary<string, Target> chosen = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        static Target Aim(Node n, FileItem f, string path) => new Target { Node = n, File = n == null ? f : null, Path = path, Name = Places.Last(path), Size = n?.Total ?? f?.Size ?? 0 };

        /// <summary>Ajoute la case de sélection et la poubelle, ou grise la ligne si elle est protégée.</summary>
        Row Pickable(Row r, Target t, Func<bool> allow = null)
        {
            bool can = t.Size > 0 && Places.CanDelete(t.Path);
            r.Enabled = can; r.Locked = !can; r.Init(can && chosen.ContainsKey(t.Path));
            r.Checked = on =>
            {
                if (on && allow != null && !allow()) { Dispatcher.BeginInvoke((Action)(() => r.Init(false))); return; }
                if (on) chosen[t.Path] = t; else chosen.Remove(t.Path);
                PickSum();
            };
            if (can) r.DeleteIt = () => { if (allow != null && !chosen.ContainsKey(t.Path) && !allow()) return; Remove(new List<Target> { t }); };
            return r;
        }
        /* Tout sélectionner : les lignes affichées, ou toutes les copies sauf une pour les doublons. */
        bool bulk;
        static bool Pickable(Row r) => r.Checked != null && r.Enabled && !r.Toggle && !r.Locked && !r.Header;
        List<Row> PickRows() => ((page == 2 ? DirList : page == 3 ? FileList : page == 4 ? CleanList : null)?.ItemsSource as IEnumerable<Row>)?.Where(Pickable).ToList() ?? new List<Row>();
        IEnumerable<List<FileItem>> DupGroups() { var find = Find.Text.Trim(); return (dups ?? new List<List<FileItem>>()).Where(g => find == "" || g.Any(f => Has(f.Path, find))).Take(2000); }
        bool AllPicked() => page == 5 ? DupGroups().All(g => g.Count(f => !chosen.ContainsKey(f.Path) && Places.CanDelete(f.Path)) <= 1) : PickRows().All(r => r.On);
        void AllState()
        {
            if (bulk) return;
            AllBtn.Visibility = page == 5 ? (DupGroups().Any() ? Visibility.Visible : Visibility.Collapsed) : PickRows().Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            AllBtn.Content = AllPicked() ? "Tout désélectionner" : "Tout sélectionner";
        }
        void AllClick(object s, RoutedEventArgs e)
        {
            if (busy) return;
            bool on = !AllPicked();
            if (page == 5)
            {
                // La copie la plus ancienne de chaque groupe est gardée.
                chosen.Clear();
                if (on) foreach (var g in DupGroups()) foreach (var f in g.OrderBy(f => f.Write).ThenBy(f => f.Path.Length).Skip(1)) if (Places.CanDelete(f.Path)) chosen[f.Path] = Aim(null, f, f.Path);
                PickSum(); Keep(DupList, ShowDups); if (on) Toast("Une copie de chaque est gardée"); return;
            }
            bulk = true; try { foreach (var r in PickRows()) r.On = on; } finally { bulk = false; }
            if (page == 4) CleanSum(); else PickSum();
        }
        void PickSum()
        {
            if (bulk) return; AllState();
            PickBar.Visibility = chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            PickTotal.Text = Fmt.Size(chosen.Values.Sum(t => t.Size)); PickInfo.Text = chosen.Count + (chosen.Count > 1 ? " éléments" : " élément");
        }
        void Unpick() { chosen.Clear(); PickSum(); }
        void PickClearClick(object s, RoutedEventArgs e) { Unpick(); Refresh(); }
        void PickDeleteClick(object s, RoutedEventArgs e) => Remove(chosen.Values.ToList());

        async void Remove(List<Target> l)
        {
            if (busy || l.Count == 0) return;
            long size = l.Sum(t => t.Size); var names = l.OrderByDescending(t => t.Size).Take(6).Select(t => (l.Count == 1 ? t.Path : t.Name) + "  ·  " + Fmt.Size(t.Size)).ToList(); if (l.Count > 6) names.Add("et " + (l.Count - 6) + " de plus");
            bool data = l.Any(t => t.Path.IndexOf(@"\AppData\", StringComparison.OrdinalIgnoreCase) >= 0 && t.Path.IndexOf(@"\Temp\", StringComparison.OrdinalIgnoreCase) < 0);
            if (!await Confirm("Supprimer " + Fmt.Size(size) + " ?", string.Join("\n", names) + "\n\nDéfinitif, sans passer par la corbeille." + (data ? " Les réglages et comptes enregistrés par l'appli partent aussi." : ""), "Supprimer", true)) return;
            busy = cleaning = true; ScanBtn.IsEnabled = false; cts = new CancellationTokenSource(); var ct = cts.Token; long freed = 0; int kept = 0;
            Load("Suppression", "", 0, true);
            try { await Task.Run(() => { freed = Remover.Run(l, (i, name) => Dispatcher.BeginInvoke((Action)(() => { if (cleaning) Load("Suppression", name, i / (double)l.Count, true); })), ct, out kept, scan); }); }
            catch { kept = Math.Max(1, kept); }
            finally { busy = cleaning = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
            Unpick();
            if (dups != null) foreach (var g in dups.ToList()) { g.RemoveAll(f => !Native.Exists(f.Path)); if (g.Count < 2) dups.Remove(g); }
            await Settle();
            Toast(Fmt.Size(freed) + " libérés" + (kept > 0 ? ", " + kept + (kept > 1 ? " éléments gardés : utilisés ou modifiés" : " élément gardé : utilisé ou modifié") : ""));
        }
        /// <summary>Remet tous les totaux à jour après une suppression, sans refaire l'analyse.</summary>
        async Task Settle()
        {
            var s = scan; if (s == null) return;
            try { s.Free = new System.IO.DriveInfo(drive).TotalFreeSpace; } catch { }
            var r = await Task.Run(() => { var a = Apps.All(s.Root); return Tuple.Create(a, Sources.Build(s, a)); });
            if (scan != s) return;
            apps = r.Item1; sources = r.Item2; if (dir == null || s.Root.Find(dir.Path) != dir) dir = s.Root;
            Refresh();
        }

        /* ───────── Nettoyage ───────── */
        bool Usable(Rule r) => Places.Admin || !r.NeedsAdmin;
        void ShowClean()
        {
            var rows = new List<Row>();
            // L'appli a pu être fermée ou ouverte depuis l'analyse.
            foreach (var r in rules) r.IsBusy = r.Busy();
            void Add(string title, string sub, List<Rule> l)
            {
                bool ok = l.Any(Usable), run = l.All(r => r.IsBusy);
                var row = new Row { Icon = Section(l[0]) == "Navigateurs" ? "\uE774" : Section(l[0]) == "Applications" ? "\uE71D" : l[0].Id.StartsWith("cache:") ? "\uE8B7" : "\uEA99", Title = title, Sub = run ? "Ouvert : ferme-le pour le nettoyer" : !ok ? "Demande les droits administrateur" : sub, Value = Fmt.Size(l.Where(r => run || !r.IsBusy).Sum(r => r.Size)), Enabled = ok && !run };
                if (l.Count == 1 && l[0].Id.StartsWith("cache:")) row.OpenIt = () => Reveal(l[0].Sub);
                row.Init(ok && !run && l.All(r => picked.Contains(r.Id)));
                row.Checked = on => { foreach (var r in l) if (on) picked.Add(r.Id); else picked.Remove(r.Id); CleanSum(); };
                rows.Add(row);
            }
            foreach (var g in new[] { "Système", "Navigateurs", "Applications", "À vérifier" })
            {
                var l = rules.Where(r => Section(r) == g).OrderByDescending(r => r.Size).ToList(); if (l.Count == 0) continue;
                rows.Add(new Row { Header = true, Title = g, Value = Fmt.Size(l.Sum(r => r.Size)) });
                // Une vingtaine d'applis à quelques Mo chacune : une seule ligne suffit.
                var small = l.Where(r => r.Id.StartsWith("appli:") && r.Size < 60 << 20).ToList();
                foreach (var r in l.Except(small)) Add(r.Name, r.Sub, new List<Rule> { r });
                if (small.Count > 0) Add("Petites applications", string.Join(", ", small.Select(r => r.Name)), small);
            }
            CleanList.ItemsSource = rows; CleanSum();
        }
        static string Section(Rule r) => !r.Safe ? "À vérifier" : r.Id.StartsWith("appli:") ? "Applications" : r.Sub == "Cache du navigateur" ? "Navigateurs" : "Système";
        List<Rule> Chosen() => rules.Where(r => picked.Contains(r.Id) && Usable(r) && !r.IsBusy).ToList();
        void CleanSum() { if (bulk) return; AllState(); var c = Chosen(); CleanTotal.Text = Fmt.Size(c.Sum(r => r.Size)); CleanInfo.Text = rules.Count == 0 ? "Rien à nettoyer" : "sélectionnés"; CleanBtn.IsEnabled = c.Count > 0; }
        async void CleanClick(object s, RoutedEventArgs e)
        {
            var l = Chosen(); if (busy || l.Count == 0) return;
            var risky = l.Where(r => !r.Safe).Select(r => r.Name).ToList();
            if (!await Confirm("Nettoyer " + Fmt.Size(l.Sum(r => r.Size)) + " ?", "La suppression est définitive." + (risky.Count > 0 ? "\n\nÀ vérifier : " + string.Join(", ", risky) + "." : ""), "Nettoyer")) return;
            busy = cleaning = true; ScanBtn.IsEnabled = false; cts = new CancellationTokenSource(); var ct = cts.Token; long freed = 0;
            try
            {
                for (int i = 0; i < l.Count; i++)
                {
                    var r = l[i]; Load(Fmt.Size(freed), r.Name, i / (double)l.Count, true);
                    freed += await Task.Run(() => { try { return Cleaner.Clean(r, ct); } catch (OperationCanceledException) { throw; } catch { return 0; } });
                }
            }
            catch (OperationCanceledException) { }
            finally { busy = cleaning = false; }
            await Scan();
            Toast(Fmt.Size(freed) + " libérés");
        }

        /* ───────── Doublons ───────── */
        void ShowDups()
        {
            PageNote.Text = dups == null ? "Fichiers identiques de 10 Mo et plus" : dups.Count == 0 ? "Aucun doublon" : Fmt.Size(dups.Sum(g => g[0].Size * (g.Count - 1))) + " en double";
            DupPanel.Visibility = dups?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var rows = new List<Row>();
            foreach (var g in DupGroups())
            {
                rows.Add(new Row { Header = true, Title = g[0].Name, Value = g.Count + " copies de " + Fmt.Size(g[0].Size) });
                foreach (var f in g)
                {
                    var p = f.Path;
                    // Il reste toujours au moins une copie.
                    rows.Add(Pickable(new Row { Icon = Ui.KindIcon(Kinds.OfFile(f.Name)), Align = true, Title = f.Name, Sub = Places.Up(p), Value = Fmt.Size(f.Size), Note = f.Write.ToLocalTime().ToString("d MMM yyyy"), OpenIt = () => Reveal(p) }, Aim(null, f, p),
                        () => { if (g.Any(o => o != f && !chosen.ContainsKey(o.Path))) return true; Toast("Garde au moins une copie"); return false; }));
                }
            }
            DupList.ItemsSource = rows; AllState();
        }
        async void DupClick(object s, RoutedEventArgs e)
        {
            if (busy || scan == null) return;
            Unpick(); busy = true; ScanBtn.IsEnabled = false; cts = new CancellationTokenSource(); var ct = cts.Token; Load("Doublons", "", 0, true);
            try
            {
                dups = await Task.Run(() => Duplicates.Find(scan.Root, t => Dispatcher.BeginInvoke((Action)(() => { if (busy) { var q = t.Split('/'); Load("Doublons", t, double.Parse(q[0]) / double.Parse(q[1]), true); } })), ct));
            }
            catch (OperationCanceledException) { }
            finally { busy = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
            Show(5);
        }

        /* ───────── Jeux et applis ───────── */
        string appKind = "Tout";
        void ShowApps()
        {
            var find = Find.Text.Trim(); var by = new Dictionary<AppItem, Source>(); foreach (var x in sources) if (x.App != null) by[x.App] = x;
            // Taille complète : le programme, plus les données qu'il a laissées ailleurs.
            long Full(AppItem a) => Math.Max(a.Size, by.TryGetValue(a, out var x) ? x.Size : 0);
            bool Game(AppItem a) => a.Game || (by.TryGetValue(a, out var x) && x.Cat == Cat.Jeux);
            var l = apps.Where(a => (appKind == "Tout" || Game(a) == (appKind == "Jeux")) && Has(a.Name + " " + a.Source, find)).OrderByDescending(Full).ToList();
            PageNote.Text = l.Count + " installés  ·  " + Fmt.Size(l.Sum(Full)); double max = Math.Max(1, l.Count > 0 ? Full(l[0]) : 1);
            AppList.ItemsSource = l.Select(a =>
            {
                long f = Full(a); bool split = by.TryGetValue(a, out var x) && a.Folder != null && x.Size > a.Size + (50 << 20);
                return new Row { Align = true, Icon = Game(a) ? "" : "", Title = a.Name, Value = f > 0 ? Fmt.Size(f) : "", Note = split ? "dont " + Fmt.Size(f - a.Size) + " ailleurs" : null, Ratio = f / max, ValueWidth = 110,
                    Sub = (a.Source != "" ? a.Source : a.Folder) + (a.Played != null ? "  ·  Dernière partie le " + a.Played.Value.ToString("d MMM yyyy") : ""), Click = x != null ? () => { open.Add(x.Cat); source = x; Show(1); } : (Action)null,
                    OpenIt = a.Folder != null ? () => Reveal(a.Folder) : (Action)null, ActionText = "Désinstaller", Act = () => Uninstall(a) };
            }).ToList();
        }
        async void Uninstall(AppItem a)
        {
            if (busy || !await Confirm("Désinstaller " + a.Name + " ?", a.Uninstall.StartsWith("com.epic") ? "Epic Games va s'ouvrir sur ta bibliothèque : la désinstallation se fait depuis le jeu." : "Le programme de désinstallation va s'ouvrir.", "Continuer")) return;
            try { Apps.Remove(a); } catch { Toast("Le désinstalleur est introuvable"); }
        }
    }
}
