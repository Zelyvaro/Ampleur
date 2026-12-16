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
    /// <summary>La fenêtre : menu, analyse, passage d'une page à l'autre et actions communes. Les pages sont dans PagesEspace, PagesNettoyer et PagesControle.</summary>
    public partial class MainWindow : Window
    {
        static readonly string[][] Nav = {
            new[] { "Comprendre", "Vue d'ensemble", "\uE80F" }, new[] { "", "D'où ça vient", "\uEB05" }, new[] { "", "Explorer", "\uE8B7" }, new[] { "", "Fichiers", "\uE8A5" },
            new[] { "Faire de la place", "Nettoyage", "\uEA99" }, new[] { "", "Doublons", "\uE8C8" }, new[] { "", "Jeux et applis", "\uE71D" },
            new[] { "Contrôler", "Performances", "\uE9D9" }, new[] { "", "Démarrage", "\uE768" }, new[] { "", "Santé du PC", "\uE95E" }, new[] { "", "Outils Windows", "\uE90F" }, new[] { "", "Journal", "\uE81C" } };
        readonly List<RadioButton> navs = new List<RadioButton>();
        int page; string drive = Places.SystemDrive;
        ScanResult scan; Node dir; List<Source> sources = new List<Source>(); List<AppItem> apps = new List<AppItem>(); List<Rule> rules = new List<Rule>(); List<Growth> growth = new List<Growth>(); DateTime? since;
        List<List<FileItem>> dups; CancellationTokenSource cts; bool busy, cleaning; TaskCompletionSource<bool> answer;
        readonly HashSet<string> picked = new HashSet<string>(), seen = new HashSet<string>();
        readonly string capture;

        public MainWindow(string captureDir)
        {
            InitializeComponent();
            capture = captureDir;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/ampleur.ico"));
            VersionText.Text = "Version " + Updater.Current;
            AdminBtn.Visibility = Places.Admin ? Visibility.Collapsed : Visibility.Visible;
            foreach (var n in Nav)
            {
                int i = navs.Count;
                if (n[0] != "") Menu.Children.Add(new TextBlock { Text = n[0], Foreground = Ui.Dim, FontSize = 12, Margin = new Thickness(13, i == 0 ? 8 : 16, 0, 5) });
                var b = new RadioButton { Style = (Style)FindResource("Nav"), Tag = n[2], Content = n[1], GroupName = "pages" };
                b.Click += (s, e) => { if (busy) navs[page].IsChecked = true; else Show(i); };
                navs.Add(b); Menu.Children.Add(b);
            }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)))
            {
                var n = d.Name;
                var c = new RadioButton { Style = (Style)FindResource("Chip"), Content = n.TrimEnd('\\'), IsChecked = n == drive, GroupName = "disques", ToolTip = Fmt.Size(d.TotalFreeSpace) + " libres" };
                c.Click += async (s, e) => { if (busy) { Chips(); return; } if (drive == n && scan != null) return; drive = n; await Scan(); };
                Drives.Children.Add(c);
            }
            if (Drives.Children.Count < 2) Drives.Visibility = Visibility.Collapsed;
            Choice(Sorts, new[] { "Plus gros", "Plus récents", "Pas touchés depuis un an" }, k => { sort = k; ShowFiles(); });
            Choice(AppKinds, new[] { "Tout", "Jeux", "Applications" }, k => { appKind = k; ShowApps(); });
            Choice(ProcSorts, new[] { "Mémoire", "Processeur" }, k => { procSort = k; Beat(); });
            Map.Picked += t => { if (t.Node != null) OpenDir(t.Node); };
            SourceInitialized += (s, e) => Native.DarkFrame(new WindowInteropHelper(this).Handle);
            StateChanged += (s, e) => Shell.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
            PreviewKeyDown += (s, e) =>
            {
                if (Ask.Visibility == Visibility.Visible) { if (e.Key == Key.Escape) { AskNoClick(null, null); e.Handled = true; } return; }
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && Find.IsVisible) { Find.Focus(); Find.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape && Find.Text != "") { Find.Text = ""; e.Handled = true; }
                else if (e.Key == Key.Back && !Find.IsKeyboardFocused && page == 2 && !busy && dir?.Parent != null) { OpenDir(dir.Parent); e.Handled = true; }
            };
            Closing += (s, e) => { if (busy && cleaning) { e.Cancel = true; Toast("Opération en cours"); } else cts?.Cancel(); };
            if (capture != null) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -6000; ShowInTaskbar = false; ShowActivated = false; }
            Loaded += async (s, e) => { LookForUpdate(); var h = LoadHealth(); await Scan(); if (capture != null) { await h; await Capture(); } };
        }
        void Choice(Panel box, string[] names, Action<string> then)
        {
            foreach (var k in names)
            {
                var c = new RadioButton { Style = (Style)FindResource("Chip"), Content = k, IsChecked = k == names[0], GroupName = box.Name };
                c.Click += (s, e) => { if (!busy) then(k); }; box.Children.Add(c);
            }
        }
        void Chips() { foreach (RadioButton c in Drives.Children) c.IsChecked = (string)c.Content == drive.TrimEnd('\\'); }

        /* ───────── Analyse ───────── */
        async Task Scan()
        {
            if (busy) return;
            busy = true; Unpick(); ScanBtn.IsEnabled = false; cts = new CancellationTokenSource();
            var sc = new Scanner();
            long used = 1; try { var d = new DriveInfo(drive); used = Math.Max(1, d.TotalSize - d.TotalFreeSpace); } catch { }
            Load("0 %", "", 0, true);
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            tick.Tick += (s, e) => { double p = Math.Min(0.99, sc.Bytes / (double)used); Load(p.ToString("0 %"), sc.Files.ToString("N0") + " fichiers", p, true); };
            tick.Start();
            try
            {
                var r = await sc.Run(drive, cts.Token);
                tick.Stop(); Load("Presque fini", "Rangement de chaque dossier", 1, false);
                var ct = cts.Token;
                await Task.Run(() =>
                {
                    var g = Insight.Compare(r, out var since2); Insight.Save(r);
                    var l = Cleaner.Rules(); l.AddRange(Cleaner.Unknown(r.Root, l));
                    MeasureAll(l, ct);
                    var a = Apps.All(r.Root); Places.SetInstalled(a.Select(x => x.Folder));
                    var src = Sources.Build(r, a);
                    Dispatcher.Invoke(() => { scan = r; dir = r.Root; dups = null; source = null; growth = g; since = since2; SetRules(l); apps = a; sources = src; });
                });
            }
            catch (OperationCanceledException) { if (!IsLoaded) return; }
            finally { tick.Stop(); busy = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
            if (scan != null) { drive = scan.Root.Name; Chips(); }
            Show(page);
        }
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
        bool quiet;
        void Show(int p)
        {
            if (p != page) Unpick();
            page = p; PageTitle.Text = Nav[p][1]; PageNote.Text = ""; quiet = true; Find.Text = ""; quiet = false;
            Find.Visibility = new[] { 0, 4, 9, 10 }.Contains(p) ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < navs.Count; i++) { Pages.Children[i].Visibility = i == p ? Visibility.Visible : Visibility.Collapsed; navs[i].IsChecked = i == p; }
            if (p != 7) pulse?.Stop();
            AllBtn.Visibility = Visibility.Collapsed;
            Refresh();
        }
        void Refresh()
        {
            switch (page) { case 7: ShowPerf(); return; case 8: ShowStart(); return; case 9: ShowHealth(); return; case 10: ShowTools(); return; case 11: ShowLog(); return; }
            if (scan == null) return;
            switch (page) { case 0: ShowHome(); break; case 1: ShowSources(); break; case 2: OpenDir(dir); break; case 3: ShowFiles(); break; case 4: ShowClean(); break; case 5: ShowDups(); break; case 6: ShowApps(); break; }
        }
        /// <summary>Recherche : la page se met à jour une fois la frappe finie.</summary>
        DispatcherTimer typing;
        void FindChanged(object s, TextChangedEventArgs e)
        {
            if (quiet) return;
            if (typing == null) { typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; typing.Tick += (x, y) => { typing.Stop(); if (!busy) Refresh(); }; }
            typing.Stop(); typing.Start();
        }
        static bool Has(string text, string find) => find == "" || (text ?? "").IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0;

        /// <summary>Redessine une liste sans perdre l'endroit où l'on était.</summary>
        static void Keep(ItemsControl list, Action draw)
        {
            ScrollViewer V(DependencyObject o) { if (o is ScrollViewer v) return v; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var r = V(VisualTreeHelper.GetChild(o, i)); if (r != null) return r; } return null; }
            var view = V(list); double at = view?.VerticalOffset ?? 0; draw(); list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => view?.ScrollToVerticalOffset(at)));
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

        Task<bool> Confirm(string title, string text, string yes, bool danger = false) { AskTitle.Text = title; AskText.Text = text; AskYes.Content = yes; AskYes.Style = (Style)FindResource(danger ? "Danger" : "Primary"); Ask.Visibility = Visibility.Visible; AskNo.Focus(); answer = new TaskCompletionSource<bool>(); return answer.Task; }
        void AskNoClick(object s, RoutedEventArgs e) { Ask.Visibility = Visibility.Collapsed; answer?.TrySetResult(false); }
        void AskYesClick(object s, RoutedEventArgs e) { Ask.Visibility = Visibility.Collapsed; answer?.TrySetResult(true); }
        DispatcherTimer toast;
        internal void Toast(string t) { ToastText.Text = t; ToastBox.Visibility = Visibility.Visible; toast?.Stop(); toast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) }; toast.Tick += (s, e) => { toast.Stop(); ToastBox.Visibility = Visibility.Collapsed; }; toast.Start(); }

        static Row Of(object s) => (Row)((FrameworkElement)s).DataContext;
        void RowClick(object s, RoutedEventArgs e) { e.Handled = true; if (busy || e.OriginalSource != s) return; var r = Of(s); if (r.Click != null) r.Click(); else if (r.Enabled && r.Checked != null && !r.Toggle) r.On = !r.On; }
        void OpenClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).OpenIt?.Invoke(); }
        void DeleteClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).DeleteIt?.Invoke(); }
        void ActClick(object s, RoutedEventArgs e) { e.Handled = true; Of(s).Act?.Invoke(); }
        void GoClean(object s, RoutedEventArgs e) => Show(4);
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
            async Task Shot(string name)
            {
                await Task.Delay(1800); UpdateLayout();
                var b = new RenderTargetBitmap((int)Shell.ActualWidth, (int)Shell.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var v = new DrawingVisual(); using (var g = v.RenderOpen()) { var r = new Rect(0, 0, Shell.ActualWidth, Shell.ActualHeight); g.DrawRectangle(Background, null, r); g.DrawRectangle(new VisualBrush(Shell) { Stretch = Stretch.None }, null, r); }
                b.Render(v);
                var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
                using (var f = File.Create(Path.Combine(capture, name + ".png"))) p.Save(f);
            }
            var said = new List<string>();
            // Clic sur neuf points de la zone de la case : chacun doit la changer, une seule fois.
            async Task Press(string name, ItemsControl list)
            {
                await Task.Delay(700); UpdateLayout(); int ok = 0, n = 0;
                CheckBox Box(DependencyObject o) { if (o is CheckBox c && c.IsVisible && c.IsEnabled && c.ActualWidth == 50) return c; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var r = Box(VisualTreeHelper.GetChild(o, i)); if (r != null) return r; } return null; }
                var box = Box(list); if (box == null) { said.Add(name + " : aucune case"); return; }
                var row = (Row)box.DataContext; var at = dir; bool start = row.On;
                foreach (var y in new[] { 0.08, 0.5, 0.92 }) foreach (var x in new[] { 0.08, 0.45, 0.9 })
                {
                    n++; bool was = row.On; DependencyObject hit = InputHitTest(box.TranslatePoint(new Point(box.ActualWidth * x, box.ActualHeight * y), this)) as DependencyObject;
                    while (hit != null && !(hit is System.Windows.Controls.Primitives.ButtonBase)) hit = VisualTreeHelper.GetParent(hit);
                    if (hit != null) typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(hit, null);
                    if (row.On != was && dir == at) ok++;
                }
                if (row.On != start) row.On = start;
                AllClick(null, null); int on = list.Items.Cast<Row>().Count(r => r.On), can = list.Items.Cast<Row>().Count(Pickable); string after = (string)AllBtn.Content;
                await Shot("tout-" + name); AllClick(null, null);
                said.Add(name + " : " + ok + "/" + n + " clics justes, zone " + box.ActualWidth + "x" + (int)box.ActualHeight + ", tout sélectionner " + on + "/" + can + " puis « " + after + " », ensuite " + list.Items.Cast<Row>().Count(r => r.On));
            }
            dir = scan.Root.Find(Places.Profile) ?? scan.Root;
            Show(2); await Press("explorer", DirList); Show(3); Find.Text = "appdata"; await Task.Delay(500); await Press("fichiers", FileList); Show(4); await Press("nettoyage", CleanList);
            foreach (var r in rules) if (r.Safe) picked.Add(r.Id); else picked.Remove(r.Id);
            File.WriteAllLines(Path.Combine(capture, "clics.txt"), said);
            for (int i = 0; i < navs.Count; i++) { Show(i); if (i == 7) await Task.Delay(9000); await Shot(i.ToString("00")); }
            // Sélection puis question, refusée : rien n'est supprimé.
            Show(3); foreach (var r in ((IEnumerable<Row>)FileList.ItemsSource).Where(r => r.Enabled).Take(3)) r.On = true; await Shot("12");
            Remove(chosen.Values.ToList()); await Shot("13"); AskNoClick(null, null);
            Show(1); Find.Text = "chrome"; await Shot("14");
            await Task.Delay(400);
            // Fichiers témoins posés par le test : une vraie suppression, du choix jusqu'au total remis à jour.
            var own = scan.Root.AllBig().Where(f => f.Name.StartsWith("ampleur-temoin") && f.Path.StartsWith(capture, StringComparison.OrdinalIgnoreCase)).ToList();
            if (own.Count > 1)
            {
                dups = new List<List<FileItem>> { own }; Show(5); AllClick(null, null); await Shot("15"); Unpick();
                Show(3); Find.Text = "ampleur-temoin"; await Task.Delay(600);
                foreach (var r in ((IEnumerable<Row>)FileList.ItemsSource).Take(own.Count)) if (chosen.Count < own.Count) r.On = true;
                if (chosen.Count == own.Count && chosen.Keys.All(p => p.StartsWith(capture, StringComparison.OrdinalIgnoreCase)))
                {
                    Remove(chosen.Values.ToList()); await Shot("16"); AskYesClick(null, null); await Task.Delay(1500); await Shot("17"); Show(11); await Shot("18");
                }
            }
            Close();
        }
    }
}
