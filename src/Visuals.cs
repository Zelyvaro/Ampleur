using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ampleur
{
    /// <summary>Une ligne de liste, commune à toutes les pages.</summary>
    sealed class Row : INotifyPropertyChanged
    {
        public string Icon { get; set; } = "";
        public string Title { get; set; }
        public string Sub { get; set; }
        public string Value { get; set; }
        public double Ratio { get; set; } = -1;
        public Brush Tint { get; set; } = Ui.Accent;
        public bool Header { get; set; }
        public string ActionText { get; set; }
        public bool Toggle { get; set; }
        public Action Click, OpenIt, DeleteIt, Act;
        public Action<bool> Checked;
        public object Data;
        public bool CanClick => Click != null;
        public Visibility ShowBar => Ratio >= 0 ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>Garde la place des boutons absents, pour que les colonnes restent alignées.</summary>
        public bool Align;
        Visibility Gap => Align ? Visibility.Hidden : Visibility.Collapsed;
        public Visibility ShowSub => string.IsNullOrEmpty(Sub) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ShowOpen => OpenIt != null ? Visibility.Visible : Gap;
        public Visibility ShowDelete => DeleteIt != null ? Visibility.Visible : ActionText != null ? Visibility.Collapsed : Gap;
        public Visibility ShowAct => ActionText != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ShowCheck => Checked != null && !Toggle ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ShowToggle => Checked != null && Toggle ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ShowIcon => Checked != null && !Toggle ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ShowRow => Header ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ShowHeader => Header ? Visibility.Visible : Visibility.Collapsed;
        public bool Enabled { get; set; } = true;
        bool on;
        public bool On { get => on; set { if (on == value) return; on = value; Checked?.Invoke(value); Raise(nameof(On)); } }
        public void Init(bool v) { on = v; Raise(nameof(On)); }
        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    static class Ui
    {
        public static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        public static readonly SolidColorBrush Accent = B("#C8F169"), Ink = B("#F2F4EC"), Dim = B("#969C8A"), Dark = B("#12140F");
        public static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        public static readonly Dictionary<Cat, Tuple<string, Brush>> Cats = new Dictionary<Cat, Tuple<string, Brush>> {
            { Cat.Jeux, T("Jeux", "#C8F169") }, { Cat.Applications, T("Applications", "#5CC8FF") }, { Cat.Donnees, T("Données des applis", "#FF9F5A") },
            { Cat.Perso, T("Fichiers personnels", "#F277B6") }, { Cat.Telechargements, T("Téléchargements", "#FFD84D") }, { Cat.Windows, T("Windows", "#8C7BFF") },
            { Cat.Systeme, T("Mémoire et veille", "#3FC79A") }, { Cat.Autres, T("Autres dossiers", "#A9AE9D") }, { Cat.Cache, T("Caché par Windows", "#5A5F50") } };
        static Tuple<string, Brush> T(string n, string c) => Tuple.Create(n, (Brush)B(c));
    }

    /// <summary>Barre du disque, un segment par usage.</summary>
    sealed class SegBar : FrameworkElement
    {
        List<Tuple<double, Brush>> parts = new List<Tuple<double, Brush>>();
        public void Show(IEnumerable<Tuple<double, Brush>> p) { parts = p.ToList(); InvalidateVisual(); }
        protected override void OnRender(DrawingContext g)
        {
            double w = ActualWidth, h = ActualHeight, x = 0;
            if (w <= 0) return;
            g.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 8, 8));
            g.DrawRectangle(Ui.B("#23261F"), null, new Rect(0, 0, w, h));
            foreach (var p in parts)
            {
                double s = p.Item1 * w;
                if (s >= 1) g.DrawRectangle(p.Item2, null, new Rect(x, 0, Math.Max(1, s - 2), h));
                x += s;
            }
            g.Pop();
        }
    }

    sealed class Tile { public string Name; public long Size; public Node Node; public FileItem File; public Rect Box; }

    /// <summary>Carte du dossier : la surface de chaque bloc est proportionnelle à la place prise.</summary>
    sealed class TreeMap : FrameworkElement
    {
        List<Tile> tiles = new List<Tile>(); Tile over;
        public event Action<Tile> Picked;
        public TreeMap() { ClipToBounds = true; ToolTip = new System.Windows.Controls.ToolTip { Visibility = Visibility.Collapsed }; }
        public void Show(IEnumerable<Tile> t) { tiles = t.Where(x => x.Size > 0).OrderByDescending(x => x.Size).Take(60).ToList(); over = null; InvalidateMeasure(); InvalidateVisual(); }

        void Layout(Rect area)
        {
            double total = tiles.Sum(t => (double)t.Size);
            if (total <= 0 || area.Width < 4 || area.Height < 4) return;
            double scale = area.Width * area.Height / total;
            int i = 0;
            while (i < tiles.Count)
            {
                double side = Math.Min(area.Width, area.Height);
                if (side < 1) { for (; i < tiles.Count; i++) tiles[i].Box = Rect.Empty; return; }
                double sum = 0, best = double.MaxValue; int n = i;
                while (n < tiles.Count)
                {
                    double s = sum + tiles[n].Size * scale;
                    double big = tiles[i].Size * scale, small = tiles[n].Size * scale;
                    double worst = Math.Max(side * side * big / (s * s), s * s / (side * side * small));
                    if (worst > best) break;
                    best = worst; sum = s; n++;
                }
                double thick = sum / side, at = 0;
                bool tall = area.Width >= area.Height;
                for (; i < n; i++)
                {
                    double len = tiles[i].Size * scale / thick;
                    tiles[i].Box = tall ? new Rect(area.X, area.Y + at, thick, len) : new Rect(area.X + at, area.Y, len, thick);
                    at += len;
                }
                area = tall ? new Rect(area.X + thick, area.Y, Math.Max(0, area.Width - thick), area.Height) : new Rect(area.X, area.Y + thick, area.Width, Math.Max(0, area.Height - thick));
            }
        }

        protected override void OnRender(DrawingContext g)
        {
            g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            Layout(new Rect(RenderSize));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, max = tiles.Count > 0 ? tiles[0].Size : 1;
            foreach (var t in tiles)
            {
                if (t.Box.IsEmpty || t.Box.Width < 3 || t.Box.Height < 3) continue;
                double k = 0.16 + 0.84 * Math.Sqrt(t.Size / max);
                Color a = Color.FromRgb(0x2A, 0x2F, 0x22), b = t.File != null ? Color.FromRgb(0x9F, 0xB8, 0xC8) : Color.FromRgb(0xC8, 0xF1, 0x69);
                byte M(byte x, byte y) => (byte)(x + (y - x) * k * k);
                var c = Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
                if (t == over) c = Color.FromRgb((byte)Math.Min(255, c.R + 22), (byte)Math.Min(255, c.G + 22), (byte)Math.Min(255, c.B + 22));
                var r = new Rect(t.Box.X + 1, t.Box.Y + 1, Math.Max(0, t.Box.Width - 2), Math.Max(0, t.Box.Height - 2));
                g.DrawRoundedRectangle(new SolidColorBrush(c), null, r, 5, 5);
                if (r.Width < 54 || r.Height < 24) continue;
                var ink = 0.3 * c.R + 0.59 * c.G + 0.11 * c.B > 125 ? Ui.Dark : Ui.Ink;
                FormattedText F(string s, double size) => new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui.Face, size, ink, dpi) { MaxTextWidth = r.Width - 14, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                g.DrawText(F(t.Name, 12.5), new Point(r.X + 8, r.Y + 5));
                if (r.Height > 42) g.DrawText(F(Fmt.Size(t.Size), 11.5), new Point(r.X + 8, r.Y + 22));
            }
        }
        Tile At(Point p) => tiles.FirstOrDefault(t => !t.Box.IsEmpty && t.Box.Contains(p));
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var t = At(e.GetPosition(this));
            if (t == over) return;
            over = t;
            Cursor = t?.Node != null ? Cursors.Hand : Cursors.Arrow;
            var tip = (System.Windows.Controls.ToolTip)ToolTip;
            tip.Content = t == null ? null : t.Name + "\n" + Fmt.Size(t.Size); tip.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
            InvalidateVisual();
        }
        protected override void OnMouseLeave(MouseEventArgs e) { over = null; InvalidateVisual(); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { var t = At(e.GetPosition(this)); if (t != null) Picked?.Invoke(t); }
    }
}
