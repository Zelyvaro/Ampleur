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
        string sub, value; double ratio = -1;
        public string Sub { get => sub; set { if (sub == value) return; sub = value; Raise(nameof(Sub)); } }
        public string Value { get => value; set { if (this.value == value) return; this.value = value; Raise(nameof(Value)); } }
        public double Ratio { get => ratio; set { if (ratio == value) return; ratio = value; Raise(nameof(Ratio)); } }
        /// <summary>Petite précision sous la valeur.</summary>
        public string Note { get; set; }
        public Visibility ShowNote => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;
        public Brush ValueTint { get; set; } = Ui.Ink;
        public double BarWidth { get; set; } = 110;
        public double ValueWidth { get; set; } = 78;
        /// <summary>Famille de lignes : plus grande, avec une flèche pour l'ouvrir.</summary>
        public bool Group, Selected; public int Level;
        public string Chevron { get; set; }
        public Visibility ShowChevron => Chevron != null ? Visibility.Visible : Visibility.Collapsed;
        public double TitleSize => Group ? 15.5 : 14;
        public Thickness Pad => new Thickness(12 + Level * 26, Group ? 12 : 8, 12, Group ? 12 : 8);
        public Brush Back => Selected ? Ui.Picked : Brushes.Transparent;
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
        public Visibility ShowDelete => DeleteIt != null ? Visibility.Visible : ActionText != null || Toggle ? Visibility.Collapsed : Gap;
        public Visibility ShowAct => ActionText != null ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>Élément protégé : la case disparaît mais garde sa place.</summary>
        public bool Locked;
        public Visibility ShowCheck => Locked ? Visibility.Hidden : Checked != null && !Toggle ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ShowToggle => Checked != null && Toggle ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ShowIcon => Icon == "" ? Visibility.Collapsed : Visibility.Visible;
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
        public static readonly SolidColorBrush Accent = B("#C8F169"), Ink = B("#F2F4EC"), Dim = B("#969C8A"), Dark = B("#12140F"), Picked = B("#23281B"), Good = B("#7FD89A"), Warn = B("#FFD84D"), Bad = B("#FF8A70");
        public static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        public sealed class CatLook { public string Name, Icon, Sub; public Brush Tint; }
        static CatLook L(string n, string icon, string c, string sub) => new CatLook { Name = n, Icon = icon, Tint = B(c), Sub = sub };
        public static readonly Dictionary<Cat, CatLook> Cats = new Dictionary<Cat, CatLook> {
            { Cat.Jeux, L("Jeux", "\uE7FC", "#C8F169", "Jeux, mods, sauvegardes et lanceurs") }, { Cat.Applications, L("Applications", "\uE71D", "#5CC8FF", "Programmes et leurs données") },
            { Cat.Navigateurs, L("Navigateurs", "\uE774", "#4FD6C0", "Programmes, profils et caches") }, { Cat.Dev, L("Développement", "\uE943", "#FF9F5A", "Outils, paquets et modèles d'IA") },
            { Cat.Perso, L("Fichiers personnels", "\uE77B", "#F277B6", "Bureau, documents, photos, vidéos") }, { Cat.Temp, L("Temporaire et corbeille", "\uEA99", "#FFD84D", "Restes, rapports de plantage, shaders") },
            { Cat.Windows, L("Windows", "\uE7F8", "#8C7BFF", "Système, mises à jour et services") }, { Cat.Systeme, L("Mémoire et veille", "\uE950", "#6E8BFF", "Réservé par Windows") },
            { Cat.Autres, L("Autres dossiers", "\uE8B7", "#A9AE9D", "À la racine du disque") }, { Cat.Cache, L("Caché par Windows", "\uE72E", "#6C7260", "Illisible sans les droits complets") } };
        public static string KindIcon(string k) => k == "Vidéos" ? "\uE714" : k == "Images" ? "\uEB9F" : k == "Musique et sons" ? "\uE8D6" : k == "Archives" ? "\uE7B8" : k.StartsWith("Installeurs") ? "\uE958" : k == "Programmes" ? "\uE756"
            : k == "Documents" ? "\uE8A5" : k == "Données de jeux" ? "\uE7FC" : k == "3D et création" ? "\uE790" : k == "Modèles d'IA" ? "\uE945" : k.StartsWith("Code") ? "\uE943" : k.StartsWith("Bases") ? "\uE9F9" : "\uE7C3";
        public static Brush Mood(Mood m) => m == Ampleur.Mood.Good ? Good : m == Ampleur.Mood.Warn ? Warn : m == Ampleur.Mood.Bad ? Bad : Dim;
    }

    /// <summary>Petit graphique des deux dernières minutes.</summary>
    sealed class Spark : FrameworkElement
    {
        readonly List<double> values = new List<double>(); public string Line { get; set; } = "#C8F169";
        /// <summary>Échelle fixe de 0 à 1, sinon calée sur le plus haut point.</summary>
        public bool Auto;
        public void Add(double v) { values.Add(v); if (values.Count > 60) values.RemoveAt(0); InvalidateVisual(); }
        protected override void OnRender(DrawingContext g)
        {
            double w = ActualWidth, h = ActualHeight; if (w <= 0 || values.Count < 2) return;
            double max = Auto ? Math.Max(1, values.Max()) : 1, step = w / 59, x0 = w - (values.Count - 1) * step;
            Point P(int i) => new Point(x0 + i * step, h - 2 - Math.Min(1, values[i] / max) * (h - 4));
            var line = new StreamGeometry(); using (var c = line.Open()) { c.BeginFigure(P(0), false, false); for (int i = 1; i < values.Count; i++) c.LineTo(P(i), true, true); }
            var fill = new StreamGeometry(); using (var c = fill.Open()) { c.BeginFigure(new Point(x0, h), true, true); for (int i = 0; i < values.Count; i++) c.LineTo(P(i), false, false); c.LineTo(new Point(w, h), false, false); }
            var b = Ui.B(Line); g.PushOpacity(0.14); g.DrawGeometry(b, null, fill); g.Pop(); g.DrawGeometry(null, new Pen(b, 2) { LineJoin = PenLineJoin.Round }, line);
        }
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
