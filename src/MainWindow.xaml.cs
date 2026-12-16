using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ampleur
{
    public partial class MainWindow : Window
    {
        static readonly string[] Titles = { "Vue d'ensemble", "Nettoyage", "Explorer", "Gros fichiers", "Doublons", "Jeux et applis", "Windows" };
        int page; string drive = Places.SystemDrive; string kind = "Tout";
        ScanResult scan; Node dir; List<Rule> rules = new List<Rule>(); List<Growth> growth = new List<Growth>(); DateTime? since;
        List<List<FileItem>> dups; CancellationTokenSource cts; bool busy; TaskCompletionSource<bool> answer;
        readonly HashSet<string> picked = new HashSet<string>(), seen = new HashSet<string>();
        readonly string capture;

        public MainWindow(string captureDir)
        {
            InitializeComponent();
            capture = captureDir;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/ampleur.ico"));
            VersionText.Text = "Version " + Updater.Current;
            AdminBtn.Visibility = Places.Admin ? Visibility.Collapsed : Visibility.Visible;
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)))
            {
                var n = d.Name;
                var c = new RadioButton { Style = (Style)FindResource("Chip"), Content = n.TrimEnd('\\'), IsChecked = n == drive, GroupName = "disques", ToolTip = Fmt.Size(d.TotalFreeSpace) + " libres" };
                c.Click += async (s, e) => { if (busy) { Chips(); return; } if (drive == n && scan != null) return; drive = n; await Scan(); };
                Drives.Children.Add(c);
            }
            if (Drives.Children.Count < 2) Drives.Visibility = Visibility.Collapsed;
            foreach (var k in new[] { "Tout", "Vidéos", "Archives", "Installeurs", "Autres" })
            {
                var c = new RadioButton { Style = (Style)FindResource("Chip"), Content = k, IsChecked = k == kind, GroupName = "types" };
                c.Click += (s, e) => { kind = k; ShowFiles(); };
                Kinds.Children.Add(c);
            }
            Map.Picked += t => { if (t.Node != null) OpenDir(t.Node); };
            SourceInitialized += (s, e) => Native.DarkFrame(new WindowInteropHelper(this).Handle);
            StateChanged += (s, e) => Shell.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
            PreviewKeyDown += (s, e) => { if (Ask.Visibility == Visibility.Visible && e.Key == Key.Escape) { AskNoClick(null, null); e.Handled = true; } };
            Closing += (s, e) => { if (busy && cleaning) { e.Cancel = true; Toast("Nettoyage en cours"); } else cts?.Cancel(); };
            if (capture != null) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -6000; ShowInTaskbar = false; ShowActivated = false; }
            Loaded += async (s, e) => { LookForUpdate(); await Scan(); if (capture != null) await Capture(); };
        }
        void Chips() { foreach (RadioButton c in Drives.Children) c.IsChecked = (string)c.Content == drive.TrimEnd('\\'); }

        /* ───────── Analyse ───────── */
        async Task Scan()
        {
            if (busy) return;
            busy = true; ScanBtn.IsEnabled = false; cts = new CancellationTokenSource();
            var sc = new Scanner();
            long used = 1; try { var d = new DriveInfo(drive); used = Math.Max(1, d.TotalSize - d.TotalFreeSpace); } catch { }
            Load("0 %", "", 0, true);
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            tick.Tick += (s, e) => { double p = Math.Min(0.99, sc.Bytes / (double)used); Load(p.ToString("0 %"), sc.Files.ToString("N0") + " fichiers", p, true); };
            tick.Start();
            try
            {
                var r = await sc.Run(drive, cts.Token);
                tick.Stop(); Load("Presque fini", "Calcul du nettoyage possible", 1, false);
                var ct = cts.Token;
                var done = await Task.Run(() =>
                {
                    var g = Insight.Compare(r, out var since2); Insight.Save(r);
                    var l = Cleaner.Rules(); l.AddRange(Cleaner.Unknown(r.Root, l));
                    MeasureAll(l, ct);
                    Places.SetInstalled(Apps.All(null).Select(a => a.Folder));
                    return Tuple.Create(g, since2, l, Insight.Categories(r), Insight.Culprits(r, 40));
                });
                scan = r; dir = r.Root; dups = null; growth = done.Item1; since = done.Item2; SetRules(done.Item3);
                cats = done.Item4; top = done.Item5;
            }
            catch (OperationCanceledException) { if (!IsLoaded) return; }
            finally { tick.Stop(); busy = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
            if (scan != null) { drive = scan.Root.Name; Chips(); }
            Show(page);
        }
        Dictionary<Cat, long> cats; List<Culprit> top;
        static void MeasureAll(List<Rule> l, CancellationToken ct) => Parallel.ForEach(l, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, r =>
        { try { Cleaner.Measure(r, ct); } catch (OperationCanceledException) { throw; } catch { r.Found.Clear(); r.Size = 0; } });
        void SetRules(List<Rule> l)
        {
            rules = l.Where(r => r.Size >= 1 << 20).ToList();
            // Les choix déjà faits à l'écran sont conservés d'une analyse à l'autre.
            foreach (var r in rules) if (seen.Add(r.Id) && r.Safe) picked.Add(r.Id);
        }
        void Load(string big, string sub, double p, bool stop) { LoadBig.Text = big; LoadSub.Text = sub; LoadBar.Value = p; StopBtn.Visibility = stop ? Visibility.Visible : Visibility.Collapsed; Loading.Visibility = Visibility.Visible; }

        /* ───────── Pages ───────── */
        void Show(int p)
        {
            page = p; PageTitle.Text = Titles[p];
            for (int i = 0; i < 7; i++) { Pages.Children[i].Visibility = i == p ? Visibility.Visible : Visibility.Collapsed; ((RadioButton)Menu.Children[i]).IsChecked = i == p; }
            if (p == 6) ShowSystem();
            if (scan == null) return;
            if (p == 0) ShowHome(); else if (p == 1) ShowClean(); else if (p == 2) OpenDir(dir); else if (p == 3) ShowFiles(); else if (p == 4) ShowDups(); else if (p == 5) ShowApps();
        }

        void ShowHome()
        {
            FreeText.Text = Fmt.Size(scan.Free); UsedText.Text = Fmt.Size(scan.Used) + " utilisés sur " + Fmt.Size(scan.Size);
            var shown = cats.Where(c => c.Value >= 10 << 20).OrderByDescending(c => c.Key == Cat.Cache ? -1 : c.Value).ToList();
            double all = Math.Max(1, Math.Max(scan.Size, shown.Sum(c => c.Value)));
            Bar.Show(shown.Select(c => Tuple.Create(c.Value / all, Ui.Cats[c.Key].Item2)));
            Legend.ItemsSource = shown.Select(c => new Row { Title = Ui.Cats[c.Key].Item1, Value = Fmt.Size(c.Value), Tint = Ui.Cats[c.Key].Item2 }).ToList();
            double max = top.Count > 0 ? top[0].Size : 1;
            TopList.ItemsSource = top.Select(c => new Row { Icon = c.File != null ? "" : "", Title = c.Title, Sub = c.Path, Value = Fmt.Size(c.Size), Ratio = c.Size / max,
                Click = () => { dir = c.Node ?? c.File.Dir; Show(2); }, OpenIt = () => Reveal(c.Path) }).ToList();
            long safe = rules.Where(r => r.Safe && Usable(r) && !r.IsBusy).Sum(r => r.Size), maybe = rules.Where(r => !r.Safe && Usable(r) && !r.IsBusy).Sum(r => r.Size);
            GainText.Text = Fmt.Size(safe); MaybeText.Text = "+ " + Fmt.Size(maybe) + " à vérifier";
            GrowTitle.Text = since == null ? "" : "A grossi depuis le " + since.Value.ToString("d MMMM");
            GrowPanel.Visibility = since != null && growth.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            GrowTitle.Visibility = GrowPanel.Visibility;
            GrowList.ItemsSource = growth.Select(g => new Row { Icon = "", Title = Insight.Label(Places.Last(g.Path.TrimEnd('\\'))), Sub = g.Path, Value = "+" + Fmt.Size(g.Delta),
                Click = () => { var n = scan.Root.Find(g.Path); if (n != null) { dir = n; Show(2); } } }).ToList();
        }

        /* Nettoyage */
        bool Usable(Rule r) => Places.Admin || !r.NeedsAdmin;
        void ShowClean()
        {
            var rows = new List<Row>();
            // L'appli a pu être fermée ou ouverte depuis l'analyse.
            foreach (var r in rules) r.IsBusy = r.Busy();
            void Add(string icon, string title, string sub, List<Rule> l)
            {
                bool ok = l.Any(Usable), open = l.All(r => r.IsBusy);
                var row = new Row { Title = title, Sub = open ? "Ouvert : ferme-le pour le nettoyer" : !ok ? "Demande les droits administrateur" : sub, Value = Fmt.Size(l.Where(r => open || !r.IsBusy).Sum(r => r.Size)), Enabled = ok && !open, Data = l };
                if (l.Count == 1 && l[0].Id.StartsWith("cache:")) row.OpenIt = () => Reveal(l[0].Sub);
                row.Init(ok && !open && l.All(r => picked.Contains(r.Id)));
                row.Checked = on => { foreach (var r in l) if (on) picked.Add(r.Id); else picked.Remove(r.Id); CleanSum(); };
                rows.Add(row);
            }
            foreach (var safe in new[] { true, false })
            {
                var l = rules.Where(r => r.Safe == safe).OrderByDescending(r => r.Size).ToList();
                if (l.Count == 0) continue;
                rows.Add(new Row { Header = true, Title = safe ? "Sans risque" : "À vérifier" });
                // Une vingtaine d'applis à quelques Mo chacune : une seule ligne suffit.
                var small = l.Where(r => r.Id.StartsWith("appli:") && r.Size < 60 << 20).ToList();
                foreach (var r in l.Except(small)) Add("", r.Name, r.Sub, new List<Rule> { r });
                if (small.Count > 0) Add("", "Petites applications", string.Join(", ", small.Select(r => r.Name)), small);
            }
            CleanList.ItemsSource = rows; CleanSum();
        }
        List<Rule> Chosen() => rules.Where(r => picked.Contains(r.Id) && Usable(r) && !r.IsBusy).ToList();
        void CleanSum() { var c = Chosen(); CleanTotal.Text = Fmt.Size(c.Sum(r => r.Size)); CleanInfo.Text = rules.Count == 0 ? "Rien à nettoyer" : "sélectionnés"; CleanBtn.IsEnabled = c.Count > 0; }
        bool cleaning;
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

        /* Explorer */
        void OpenDir(Node n)
        {
            if (n == null) return;
            dir = n; Crumbs.Children.Clear();
            var chain = new List<Node>(); for (var x = n; x != null; x = x.Parent) chain.Insert(0, x);
            foreach (var x in chain)
            {
                if (x != chain[0]) Crumbs.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 10, Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Style = (Style)FindResource("Flat"), Padding = new Thickness(8, 5, 8, 5), Content = new TextBlock { Text = x == chain[0] ? x.Name.TrimEnd('\\') : x.Name }, Foreground = x == n ? Ui.Ink : Ui.Dim };
                b.Click += (s, e) => OpenDir(x); Crumbs.Children.Add(b);
            }
            Crumbs.Children.Add(new TextBlock { Text = Fmt.Size(n.Total), Foreground = Ui.Accent, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            var tiles = n.Dirs.Select(d => new Tile { Name = d.Name, Size = d.Total, Node = d }).Concat(n.Big.Select(f => new Tile { Name = f.Name, Size = f.Size, File = f })).ToList();
            long rest = n.Own - n.Big.Sum(f => f.Size);
            var all = tiles.OrderByDescending(t => t.Size).ToList();
            if (rest > 0) tiles.Add(new Tile { Name = "Petits fichiers", Size = rest, File = new FileItem() });
            Map.Show(tiles);
            double max = Math.Max(1, n.Total);
            var rows = all.Take(400).Select(t =>
            {
                var path = t.Node?.Path ?? t.File.Path;
                return new Row { Align = true, Icon = t.Node != null ? "" : "", Title = t.Name, Sub = t.Node?.Denied == true ? "Accès refusé par Windows" : Insight.Label(t.Name) != t.Name ? Insight.Label(t.Name) : t.File != null ? "Modifié le " + t.File.Write.ToLocalTime().ToString("d MMM yyyy") : Count(t.Node),
                    Value = Fmt.Size(t.Size), Ratio = t.Size / max, Click = t.Node != null ? () => OpenDir(t.Node) : (Action)null, OpenIt = () => Reveal(path),
                    DeleteIt = Places.CanDelete(path) ? () => Trash(path, t.Size, () => { if (t.Node != null) t.Node.Detach(); else n.Detach(t.File); }) : (Action)null };
            }).ToList();
            if (rest > 0) rows.Add(new Row { Icon = "", Align = true, Title = "Petits fichiers", Sub = "Moins de 10 Mo chacun", Value = Fmt.Size(rest), Ratio = rest / max });
            DirList.ItemsSource = rows;
        }
        static string Count(Node n) { int f = 0; var s = new Stack<Node>(); s.Push(n); while (s.Count > 0) { var x = s.Pop(); f += x.Files; foreach (var d in x.Dirs) s.Push(d); } return f.ToString("N0") + (f > 1 ? " fichiers" : " fichier"); }

        /* Gros fichiers */
        static readonly Dictionary<string, HashSet<string>> Ext = new Dictionary<string, HashSet<string>> {
            { "Vidéos", E(".mp4 .mkv .avi .mov .webm .wmv .ts .m4v .flv") }, { "Archives", E(".zip .rar .7z .tar .gz .bak .xz .zst") }, { "Installeurs", E(".iso .exe .msi .msix .img .cab .apk") } };
        static HashSet<string> E(string s) => new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase);
        static string KindOf(string name) { int i = name.LastIndexOf('.'); var x = i < 0 ? "" : name.Substring(i); return Ext.FirstOrDefault(k => k.Value.Contains(x)).Key ?? "Autres"; }
        void ShowFiles()
        {
            if (scan == null) return;
            var l = scan.Root.AllBig().Where(f => f.Size >= 50 << 20 && (kind == "Tout" || KindOf(f.Name) == kind)).OrderByDescending(f => f.Size).Take(400).ToList();
            double max = l.Count > 0 ? l[0].Size : 1;
            FileList.ItemsSource = l.Select(f => { var p = f.Path; var k = KindOf(f.Name); return new Row { Align = true, Icon = k == "Vidéos" ? "" : k == "Archives" ? "" : k == "Installeurs" ? "" : "", Title = f.Name, Sub = Places.Up(p), Value = Fmt.Size(f.Size), Ratio = f.Size / max,
                OpenIt = () => Reveal(p), DeleteIt = Places.CanDelete(p) ? () => Trash(p, f.Size, () => f.Dir.Detach(f)) : (Action)null }; }).ToList();
        }

        /* Doublons */
        void ShowDups()
        {
            DupInfo.Text = dups == null ? "Fichiers identiques de 10 Mo et plus" : dups.Count == 0 ? "Aucun doublon" : Fmt.Size(dups.Sum(g => g[0].Size * (g.Count - 1))) + " en double";
            var rows = new List<Row>();
            foreach (var g in (dups ?? new List<List<FileItem>>()).Take(200))
            {
                rows.Add(new Row { Header = true, Title = g[0].Name + "  ·  " + g.Count + " × " + Fmt.Size(g[0].Size) });
                foreach (var f in g)
                {
                    var p = f.Path;
                    rows.Add(new Row { Icon = "", Align = true, Title = f.Name, Sub = Places.Up(p), Value = Fmt.Size(f.Size), OpenIt = () => Reveal(p),
                        // La dernière copie n'est jamais proposée à la suppression.
                        DeleteIt = g.Count > 1 ? () => Trash(p, f.Size, () => { f.Dir.Detach(f); g.Remove(f); if (g.Count < 2) dups.Remove(g); }) : (Action)null });
                }
            }
            DupList.ItemsSource = rows;
        }
        async void DupClick(object s, RoutedEventArgs e)
        {
            if (busy || scan == null) return;
            busy = true; ScanBtn.IsEnabled = false; cts = new CancellationTokenSource(); var ct = cts.Token; Load("Doublons", "", 0, true);
            try
            {
                dups = await Task.Run(() => Duplicates.Find(scan.Root, t => Dispatcher.BeginInvoke((Action)(() => { if (busy) { var q = t.Split('/'); Load("Doublons", t, double.Parse(q[0]) / double.Parse(q[1]), true); } })), ct));
            }
            catch (OperationCanceledException) { }
            finally { busy = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
            ShowDups();
        }

        /* Jeux et applis */
        async void ShowApps()
        {
            var root = scan.Root; var l = await Task.Run(() => Apps.All(root));
            if (scan == null || scan.Root != root) return;
            double max = Math.Max(1, l.Count > 0 ? l[0].Size : 1);
            AppList.ItemsSource = l.Select(a => new Row { Align = true, Icon = a.Game ? "" : "", Title = a.Name, Value = a.Size > 0 ? Fmt.Size(a.Size) : "", Ratio = a.Size / max,
                Sub = (a.Source != "" ? a.Source : a.Folder) + (a.Played != null ? "  ·  Dernière partie le " + a.Played.Value.ToString("d MMM yyyy") : ""), OpenIt = a.Folder != null ? () => Reveal(a.Folder) : (Action)null, ActionText = "Désinstaller",
                Act = async () => { if (await Confirm("Désinstaller " + a.Name + " ?", a.Uninstall.StartsWith("com.epic") ? "Epic Games va s'ouvrir sur ta bibliothèque : la désinstallation se fait depuis le jeu." : "Le programme de désinstallation va s'ouvrir.", "Continuer")) try { Apps.Remove(a); } catch { Toast("Le désinstalleur est introuvable"); } } }).ToList();
        }

        /* Windows */
        async void ShowSystem()
        {
            var d = await Task.Run(() => new { h = SystemTools.Hibernation, p = SystemTools.RestorePoints(), s = Startup.All() });
            bool ad = Places.Admin;
            var rows = new List<Row> { new Row { Header = true, Title = "Place réservée" } };
            var hib = new Row { Icon = "", Title = "Veille prolongée", Sub = ad ? "Désactivée, elle libère sa place ; le démarrage rapide s'arrête aussi" : "Demande les droits administrateur", Value = d.h > 0 ? Fmt.Size(d.h) : "", Toggle = true, Enabled = ad };
            hib.Init(d.h > 0);
            hib.Checked = async on => { try { await Task.Run(() => SystemTools.SetHibernation(on)); Toast(on ? "Veille prolongée activée" : Fmt.Size(d.h) + " libérés"); } catch { Toast("Windows a refusé le changement"); } ShowSystem(); };
            rows.Add(hib);
            rows.Add(new Row { Icon = "", Title = "Points de restauration", Sub = d.p < 0 ? "Taille visible en administrateur" : "Limite réglable dans la protection du système", Value = d.p >= 0 ? Fmt.Size(d.p) : "", ActionText = "Régler", Act = () => Process.Start(new ProcessStartInfo(Places.Sys("SystemPropertiesProtection.exe")) { UseShellExecute = true }) });
            rows.Add(new Row { Icon = "", Title = "Anciens composants de Windows", Sub = ad ? "Restes de mises à jour, quelques minutes" : "Demande les droits administrateur", ActionText = "Nettoyer", Enabled = ad, Act = async () =>
            {
                if (busy || !await Confirm("Nettoyer les anciens composants ?", "Les mises à jour Windows déjà installées ne pourront plus être retirées. Compte quelques minutes.", "Nettoyer")) return;
                busy = cleaning = true; ScanBtn.IsEnabled = false; Load("Windows", "Nettoyage des composants", 0.5, false);
                var di = new DriveInfo(Places.SystemDrive); long was = di.TotalFreeSpace; bool ok = true;
                try { await Task.Run(() => SystemTools.CleanComponents()); } catch { ok = false; }
                finally { busy = cleaning = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
                Toast(ok ? Fmt.Size(Math.Max(0, di.TotalFreeSpace - was)) + " libérés" : "Windows n'a pas terminé le nettoyage");
            } });
            rows.Add(new Row { Header = true, Title = "Au démarrage du PC" });
            foreach (var x in d.s)
            {
                bool can = ad || x.Place == "Ce compte";
                var r = new Row { Icon = "", Title = x.Name, Sub = x.Command, Toggle = true, Enabled = can, Tint = x.On ? Ui.Accent : Ui.Dim };
                r.Init(x.On);
                r.Checked = on => { try { x.Set(on); } catch { Toast("Windows a refusé le changement"); } ShowSystem(); };
                rows.Add(r);
            }
            SysList.ItemsSource = rows;
        }

        /* ───────── Mise à jour ───────── */
        Release release;
        async void LookForUpdate()
        {
            var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            // L'ancienne version met un instant à se fermer après une mise à jour.
            await Task.Delay(1500); Updater.CleanUp(exe);
            try { release = await Task.Run(() => Updater.Check(Updater.Current)); } catch { return; }
            if (release == null) return;
            UpdateBtn.Content = "Installer la " + release.Version; UpdateBtn.Visibility = Visibility.Visible;
        }
        async void UpdateClick(object s, RoutedEventArgs e)
        {
            if (busy || release == null) return;
            busy = true; UpdateBtn.IsEnabled = false; UpdateBtn.Content = "Téléchargement";
            try
            {
                var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                await Task.Run(() => Updater.Swap(exe, Updater.Download(release), release.Sha256));
                Process.Start(new ProcessStartInfo(exe, "--profil \"" + Places.Profile.TrimEnd('\\') + "\" --sid " + Places.Sid + (Places.Admin ? "" : " --sans-admin")) { UseShellExecute = false });
                Application.Current.Shutdown();
            }
            catch { busy = false; UpdateBtn.IsEnabled = true; UpdateBtn.Content = "Installer la " + release.Version; Toast("Mise à jour impossible : vérifie la connexion et le dossier du logiciel"); }
        }

        /* ───────── Actions communes ───────── */
        void Reveal(string path) { if (Native.Exists(path)) Process.Start(Path.Combine(Places.Windows, "explorer.exe"), "/select,\"" + path + "\""); else Toast("Cet élément n'existe plus"); }

        async void Trash(string path, long size, Action done)
        {
            if (busy || !Places.CanDelete(path)) return;
            if (!await Confirm("Mettre à la corbeille ?", path + "\n" + Fmt.Size(size), "Mettre à la corbeille")) return;
            busy = true;
            var owner = new WindowInteropHelper(this).Handle; var t = new TaskCompletionSource<bool>();
            var th = new Thread(() => { try { t.SetResult(Native.Recycle(owner, path)); } catch (Exception x) { t.SetException(x); } }); th.SetApartmentState(ApartmentState.STA); th.IsBackground = true; th.Start();
            bool ok = false; try { ok = await t.Task; } catch { } finally { busy = false; }
            if (!ok) { Toast("Pas supprimé en entier : un fichier est utilisé ou protégé"); return; }
            done(); top = Insight.Culprits(scan, 40);
            // La place n'est rendue qu'une fois la corbeille vidée : elle apparaît donc aussitôt dans le nettoyage.
            var bin = rules.FirstOrDefault(r => r.Id == "bin");
            if (bin == null) { bin = Cleaner.Rules().First(r => r.Id == "bin"); rules.Add(bin); }
            bin.Size = Native.BinSize();
            try { scan.Free = new DriveInfo(drive).TotalFreeSpace; } catch { }
            if (dir != null && scan.Root.Find(dir.Path) != dir) dir = scan.Root;
            Show(page); Toast("À la corbeille : vide-la dans Nettoyage pour libérer la place");
        }

        Task<bool> Confirm(string title, string text, string yes) { AskTitle.Text = title; AskText.Text = text; AskYes.Content = yes; Ask.Visibility = Visibility.Visible; AskNo.Focus(); answer = new TaskCompletionSource<bool>(); return answer.Task; }
        void AskNoClick(object s, RoutedEventArgs e) { Ask.Visibility = Visibility.Collapsed; answer?.TrySetResult(false); }
        void AskYesClick(object s, RoutedEventArgs e) { Ask.Visibility = Visibility.Collapsed; answer?.TrySetResult(true); }
        DispatcherTimer toast;
        internal void Toast(string t) { ToastText.Text = t; ToastBox.Visibility = Visibility.Visible; toast?.Stop(); toast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) }; toast.Tick += (s, e) => { toast.Stop(); ToastBox.Visibility = Visibility.Collapsed; }; toast.Start(); }

        static Row Of(object s) => (Row)((FrameworkElement)s).DataContext;
        void RowClick(object s, RoutedEventArgs e) { e.Handled = true; var r = Of(s); if (r.Click != null) r.Click(); else if (r.Enabled && r.Checked != null && !r.Toggle) r.On = !r.On; }
        void OpenClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).OpenIt?.Invoke(); }
        void DeleteClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).DeleteIt?.Invoke(); }
        void ActClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).Act?.Invoke(); }
        void NavClick(object s, RoutedEventArgs e) { int i = Menu.Children.IndexOf((UIElement)s); if (busy) { ((RadioButton)Menu.Children[page]).IsChecked = true; return; } Show(i); }
        void GoClean(object s, RoutedEventArgs e) => Show(1);
        async void ScanClick(object s, RoutedEventArgs e) => await Scan();
        void StopClick(object s, RoutedEventArgs e) => cts?.Cancel();
        void AdminClick(object s, RoutedEventArgs e) { if (!busy && Entry0.Elevate()) Close(); }
        void MinClick(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void MaxClick(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void CloseClick(object s, RoutedEventArgs e) => Close();

        /// <summary>Images de chaque page pour contrôler l'interface, sans toucher à quoi que ce soit.</summary>
        async Task Capture()
        {
            Directory.CreateDirectory(capture);
            for (int i = 0; i < 8; i++)
            {
                if (i < 7) Show(i); else { var t = Confirm("Nettoyer 5,9 Go ?", "La suppression est définitive.", "Nettoyer"); }
                await Task.Delay(1800);
                var b = new RenderTargetBitmap((int)Shell.ActualWidth, (int)Shell.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var v = new DrawingVisual(); using (var g = v.RenderOpen()) { var r = new Rect(0, 0, Shell.ActualWidth, Shell.ActualHeight); g.DrawRectangle(Background, null, r); g.DrawRectangle(new VisualBrush(Shell) { Stretch = Stretch.None }, null, r); }
                b.Render(v);
                var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
                using (var f = File.Create(Path.Combine(capture, i + ".png"))) p.Save(f);
            }
            Close();
        }
    }
}
