using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ampleur
{
    /// <summary>Comprendre : vue d'ensemble, origine de chaque Go, dossiers et fichiers.</summary>
    public partial class MainWindow
    {
        /* ───────── Vue d'ensemble ───────── */
        void ShowHome()
        {
            FreeText.Text = Fmt.Size(scan.Free); UsedText.Text = Fmt.Size(scan.Used) + " utilisés sur " + Fmt.Size(scan.Size);
            var shown = Families().Where(c => c.Value > 0).ToList();
            double all = Math.Max(1, Math.Max(scan.Size, shown.Sum(c => c.Value)));
            Bar.Show(shown.Select(c => Tuple.Create(c.Value / all, Ui.Cats[c.Key].Tint)));
            Legend.ItemsSource = shown.Select(c => new Row { Title = Ui.Cats[c.Key].Name, Value = Fmt.Size(c.Value), Tint = Ui.Cats[c.Key].Tint, Click = () => { open.Clear(); open.Add(c.Key); source = null; Show(1); } }).ToList();
            var top = sources.Where(x => x.Cat != Cat.Cache).Take(30).ToList(); double max = top.Count > 0 ? top[0].Size : 1;
            TopList.ItemsSource = top.Select(x => new Row { Icon = Ui.Cats[x.Cat].Icon, Tint = Ui.Cats[x.Cat].Tint, Title = x.Name, Sub = Ui.Cats[x.Cat].Name + Where(x), Value = Fmt.Size(x.Size), Ratio = x.Size / max,
                Click = () => { open.Add(x.Cat); source = x; Show(1); } }).ToList();
            long safe = rules.Where(r => r.Safe && Usable(r) && !r.IsBusy).Sum(r => r.Size), maybe = rules.Where(r => !r.Safe && Usable(r) && !r.IsBusy).Sum(r => r.Size);
            GainText.Text = Fmt.Size(safe); MaybeText.Text = "+ " + Fmt.Size(maybe) + " à vérifier";
            HomeHealthRow();
            GrowTitle.Text = since == null ? "" : "A grossi depuis le " + since.Value.ToString("d MMMM");
            GrowTitle.Visibility = GrowPanel.Visibility = since != null && growth.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            GrowList.ItemsSource = growth.Select(g => new Row { Icon = "", Title = Insight.Label(Places.Last(g.Path.TrimEnd('\\'))), Sub = g.Path, Value = "+" + Fmt.Size(g.Delta),
                Click = () => { var n = scan.Root.Find(g.Path); if (n != null) { dir = n; Show(2); } } }).ToList();
        }
        /// <summary>Les plus grosses familles d'abord, ce que Windows cache en dernier.</summary>
        IEnumerable<KeyValuePair<Cat, long>> Families() => sources.GroupBy(x => x.Cat).Select(g => new KeyValuePair<Cat, long>(g.Key, g.Sum(x => x.Size))).OrderByDescending(c => c.Key == Cat.Cache ? -1 : c.Value);
        static string Where(Source x) => x.Parts.Count > 1 ? "  ·  " + x.Parts.Count + " emplacements" : x.Parts[0].Path != "" ? "  ·  " + x.Parts[0].Path : "";
        void HomeHealthRow()
        {
            if (facts == null) { HomeHealth.ItemsSource = new[] { new Row { Icon = "", Title = "Santé du PC", Sub = "Contrôle en cours", ValueWidth = 0 } }; return; }
            int n = facts.Count(f => f.Mood == Mood.Warn || f.Mood == Mood.Bad); var worst = facts.FirstOrDefault(f => f.Mood == Mood.Bad) ?? facts.FirstOrDefault(f => f.Mood == Mood.Warn);
            HomeHealth.ItemsSource = new[] { new Row { Icon = "", Tint = n == 0 ? Ui.Good : Ui.Mood(worst.Mood), Title = "Santé du PC", Sub = n == 0 ? "Tout va bien" : n + (n > 1 ? " points à surveiller" : " point à surveiller") + " : " + string.Join(", ", facts.Where(f => f.Mood == Mood.Warn || f.Mood == Mood.Bad).Select(f => f.Title)), ValueWidth = 0, Chevron = "", Click = () => Show(9) } };
        }

        /* ───────── D'où ça vient ───────── */
        readonly HashSet<Cat> open = new HashSet<Cat>(), full = new HashSet<Cat>(); Source source;
        void ShowSources()
        {
            var find = Find.Text.Trim(); double used = Math.Max(1, sources.Sum(x => x.Size));
            PageNote.Text = Fmt.Size((long)used) + " utilisés, 100 % rangés";
            bool Match(Source x) => find == "" || Has(x.Name, find) || x.Parts.Any(p => Has(p.Path, find));
            if (open.Count == 0 && find == "" && source == null) open.Add(Families().First().Key);
            if (source == null || !sources.Contains(source)) source = sources.FirstOrDefault(x => source != null ? x.Name == source.Name && x.Cat == source.Cat : open.Contains(x.Cat)) ?? sources.FirstOrDefault();
            if (find != "" && source != null && !Match(source)) source = sources.FirstOrDefault(Match) ?? source;
            var rows = new List<Row>();
            foreach (var f in Families())
            {
                var k = f.Key; var look = Ui.Cats[k]; var l = sources.Where(x => x.Cat == k && Match(x)).ToList(); if (l.Count == 0) continue;
                bool on = find != "" || open.Contains(k);
                rows.Add(new Row { Group = true, Icon = look.Icon, Tint = look.Tint, Title = look.Name, Sub = look.Sub, Value = Fmt.Size(l.Sum(x => x.Size)), Note = (l.Sum(x => x.Size) / used).ToString("0.0 %"), Ratio = l.Sum(x => x.Size) / used, Chevron = on ? "" : "",
                    Click = () => { if (!open.Remove(k)) open.Add(k); Keep(SourceList, ShowSources); } });
                if (!on) continue;
                var big = full.Contains(k) || find != "" ? l : l.Where((x, i) => i < 6 || x.Size >= 100L << 20).ToList(); var rest = l.Except(big).ToList();
                foreach (var x in big) rows.Add(new Row { Level = 1, Selected = x == source, Title = x.Name, Sub = string.Join(" + ", x.Parts.OrderByDescending(p => p.Size).Select(p => p.Label).Distinct().Take(3)), Tint = look.Tint, Value = Fmt.Size(x.Size), Ratio = x.Size / Math.Max(1.0, l[0].Size), BarWidth = 70, Click = () => { source = x; Keep(SourceList, ShowSources); } });
                if (rest.Count > 0) rows.Add(new Row { Level = 1, Title = rest.Count + " plus petits", Sub = string.Join(", ", rest.Take(6).Select(x => x.Name)), Value = Fmt.Size(rest.Sum(x => x.Size)), Chevron = "", Click = () => { full.Add(k); Keep(SourceList, ShowSources); } });
            }
            SourceList.ItemsSource = rows; ShowSource(used);
        }
        void ShowSource(double used)
        {
            SourcePane.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible; if (source == null) return;
            var x = source; var look = Ui.Cats[x.Cat];
            SrcCat.Text = look.Name; SrcCat.Foreground = look.Tint; SrcName.Text = x.Name; SrcName.ToolTip = x.Name; SrcSize.Text = Fmt.Size(x.Size); SrcShare.Text = (x.Size / used).ToString("0.0 %") + " du disque utilisé";
            var nodes = x.Parts.Where(p => p.Node != null).ToList(); var last = nodes.Where(p => !p.Loose).Select(p => p.Node.Newest).Concat(x.Parts.Where(p => p.File != null).Select(p => p.File.Write)).DefaultIfEmpty().Max();
            int files = nodes.Sum(p => p.Loose ? p.Node.Files : p.Node.AllFiles) + x.Parts.Count(p => p.File != null);
            var info = new List<string>(); if (files > 0) info.Add(files.ToString("N0") + (files > 1 ? " fichiers" : " fichier")); if (last.Year > 1990) info.Add("Dernier changement le " + last.ToLocalTime().ToString("d MMM yyyy"));
            if (x.Cat == Cat.Applications && x.App == null) info.Add("Aucune appli installée trouvée à ce nom");
            SrcInfo.Text = string.Join("  ·  ", info); SrcRemove.Visibility = x.App != null ? Visibility.Visible : Visibility.Collapsed;
            double max = Math.Max(1, x.Parts.Max(p => p.Size));
            PartList.ItemsSource = x.Parts.OrderByDescending(p => p.Size).Take(300).Select(p =>
            {
                bool del = !p.Loose && p.Path != "" && Places.CanDelete(p.Path);
                return new Row { Align = true, Title = p.Label, Sub = p.Path, Value = Fmt.Size(p.Size), Ratio = p.Size / max, BarWidth = 60, Tint = look.Tint, Click = p.Node != null || p.File != null ? () => { dir = p.Node ?? p.File.Dir ?? scan.Root; if (scan.Root.Find(dir.Path) == null) dir = scan.Root; Show(2); } : (Action)null,
                    OpenIt = p.Path != "" ? () => Reveal(p.Path) : (Action)null, DeleteIt = del ? () => Remove(new List<Target> { Aim(p.Node, p.Loose ? null : p.File, p.Path) }) : (Action)null };
            }).ToList();
        }
        void SrcRemoveClick(object s, RoutedEventArgs e) { if (source?.App != null) Uninstall(source.App); }

        /* ───────── Explorer ───────── */
        void OpenDir(Node n)
        {
            if (n == null) return;
            if (n != dir) { Unpick(); if (Find.Text != "") { dir = n; Find.Text = ""; return; } }
            dir = n; Crumbs.Children.Clear();
            var chain = new List<Node>(); for (var x = n; x != null; x = x.Parent) chain.Insert(0, x);
            foreach (var x in chain)
            {
                if (x != chain[0]) Crumbs.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 10, Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Style = (Style)FindResource("Flat"), Padding = new Thickness(8, 5, 8, 5), Content = new TextBlock { Text = x == chain[0] ? x.Name.TrimEnd('\\') : x.Name }, Foreground = x == n ? Ui.Ink : Ui.Dim };
                b.Click += (s, e) => OpenDir(x); Crumbs.Children.Add(b);
            }
            PageNote.Text = Fmt.Size(n.Total) + "  ·  " + n.AllFiles.ToString("N0") + " fichiers";
            var tiles = n.Dirs.Select(d => new Tile { Name = d.Name, Size = d.Total, Node = d }).Concat(n.Big.Select(f => new Tile { Name = f.Name, Size = f.Size, File = f })).OrderByDescending(t => t.Size).ToList();
            long rest = n.Own - n.Big.Sum(f => f.Size); var all = tiles.Where(t => Has(t.Name, Find.Text.Trim())).ToList();
            if (rest > 0) tiles.Add(new Tile { Name = "Petits fichiers", Size = rest, File = new FileItem() });
            Map.Show(tiles);
            double max = Math.Max(1, n.Total);
            var rows = all.Take(5000).Select(t =>
            {
                var path = t.Node?.Path ?? t.File.Path; var known = Insight.Label(t.Name);
                var r = new Row { Align = true, Icon = t.Node != null ? "" : Ui.KindIcon(Kinds.OfFile(t.Name)), Title = t.Name, Value = Fmt.Size(t.Size), Note = (t.Size / max).ToString("0.0 %"), Ratio = t.Size / max,
                    Sub = t.Node?.Denied == true ? "Accès refusé par Windows" : (known != t.Name ? known + "  ·  " : "") + (t.Node != null ? t.Node.AllFiles.ToString("N0") + " fichiers  ·  " : "") + "Modifié le " + (t.Node?.Newest ?? t.File.Write).ToLocalTime().ToString("d MMM yyyy"),
                    Click = t.Node != null ? () => OpenDir(t.Node) : (Action)null, OpenIt = () => Reveal(path) };
                return Pickable(r, Aim(t.Node, t.File, path));
            }).ToList();
            if (rest > 0 && Find.Text == "") rows.Add(new Row { Icon = "", Align = true, Checked = _ => { }, Locked = true, Enabled = false, Title = "Petits fichiers", Sub = "Moins de 10 Mo chacun", Value = Fmt.Size(rest), Note = (rest / max).ToString("0.0 %"), Ratio = rest / max });
            DirList.ItemsSource = rows; AllState();
        }

        /* ───────── Fichiers ───────── */
        string kind = "Tous", sort = "Plus gros";
        void ShowFiles()
        {
            var groups = scan.Types.GroupBy(t => Kinds.Of(t.Key)).Select(g => new { g.Key, Size = g.Sum(t => t.Value[0]), Count = g.Sum(t => t.Value[1]), Ext = string.Join(" ", g.Where(t => t.Key != "").OrderByDescending(t => t.Value[0]).Take(4).Select(t => t.Key.ToLower())) }).OrderByDescending(g => g.Size).ToList();
            double all = Math.Max(1, groups.Sum(g => g.Size));
            Row K(string name, string icon, long size, string sub) => new Row { Icon = icon, Title = name, Sub = sub, Value = Fmt.Size(size), Note = (size / all).ToString("0.0 %"), ValueWidth = 60, Selected = name == kind, Tint = name == kind ? Ui.Accent : Ui.Dim, Click = () => { kind = name; Keep(KindList, ShowFiles); } };
            KindList.ItemsSource = new[] { K("Tous", "", (long)all, scan.Files.ToString("N0") + " fichiers") }.Concat(groups.Select(g => K(g.Key, Ui.KindIcon(g.Key), g.Size, g.Ext))).ToList();
            var find = Find.Text.Trim();
            var big = scan.Root.AllBig().Where(f => (kind == "Tous" || Kinds.OfFile(f.Name) == kind) && (find == "" || Has(f.Path, find)));
            if (sort == "Pas touchés depuis un an") big = big.Where(f => f.Write < DateTime.UtcNow.AddYears(-1));
            var l = (sort == "Plus récents" ? big.OrderByDescending(f => f.Write) : big.OrderByDescending(f => f.Size)).ToList(); double max = Math.Max(1, l.Count > 0 ? l.Max(f => f.Size) : 1);
            PageNote.Text = l.Count.ToString("N0") + " de plus de 10 Mo  ·  " + Fmt.Size(l.Sum(f => f.Size));
            FileList.ItemsSource = l.Take(20000).Select(f =>
            {
                var p = f.Path;
                return Pickable(new Row { Align = true, Icon = Ui.KindIcon(Kinds.OfFile(f.Name)), Title = f.Name, Sub = Places.Up(p), Value = Fmt.Size(f.Size), Note = f.Write.ToLocalTime().ToString("d MMM yyyy"), Ratio = f.Size / max, BarWidth = 80, OpenIt = () => Reveal(p) }, Aim(null, f, p));
            }).ToList();
            AllState();
        }
    }
}
