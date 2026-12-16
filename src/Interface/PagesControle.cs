using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Ampleur
{
    /// <summary>Contrôler le PC : performances, démarrage, santé, outils de Windows et journal.</summary>
    public partial class MainWindow
    {
        /* ───────── Performances ───────── */
        readonly Live live = new Live(); readonly ObservableCollection<Row> procs = new ObservableCollection<Row>(); DispatcherTimer pulse; bool beating; string procSort = "Mémoire";
        void ShowPerf()
        {
            NetGraph.Auto = true; if (ProcList.ItemsSource == null) ProcList.ItemsSource = procs;
            if (pulse == null) { pulse = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; pulse.Tick += (s, e) => Beat(); }
            pulse.Start(); Beat();
        }
        async void Beat()
        {
            if (beating) return; beating = true;
            try
            {
                var all = await Task.Run(() => { live.Tick(); return live.Processes(); });
                if (page != 7) return;
                CpuText.Text = live.Cpu.ToString("0 %"); CpuSub.Text = Environment.ProcessorCount + " threads"; CpuGraph.Add(live.Cpu);
                double mem = live.MemUsed / (double)Math.Max(1, live.MemTotal); MemText.Text = mem.ToString("0 %"); MemSub.Text = Fmt.Size(live.MemUsed) + " sur " + Fmt.Size(live.MemTotal); MemGraph.Add(mem);
                NetText.Text = Fmt.Size(live.Down) + "/s"; NetSub.Text = "Envoi " + Fmt.Size(live.Up) + "/s"; NetGraph.Add(live.Down);
                var find = Find.Text.Trim(); bool ram = procSort == "Mémoire"; PageNote.Text = all.Sum(p => p.Count) + " processus";
                var l = all.Where(p => Has(p.Title + " " + p.Name, find)).OrderByDescending(p => ram ? p.Memory : p.Cpu).ThenByDescending(p => p.Memory).Take(40).ToList();
                double max = Math.Max(1, l.Count > 0 ? l.Max(p => p.Memory) : 1);
                // Les lignes sont réutilisées : la liste ne saute pas sous la souris.
                for (int i = procs.Count - 1; i >= 0; i--) if (!l.Any(p => p.Name == (string)procs[i].Data)) procs.RemoveAt(i);
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i]; int at = -1; for (int k = i; k < procs.Count; k++) if ((string)procs[k].Data == p.Name) { at = k; break; }
                    if (at < 0) procs.Insert(i, new Row { Data = p.Name, Icon = p.Vital ? "" : "", Tint = p.Vital ? Ui.Dim : Ui.Accent, Title = p.Title, ValueWidth = 90, ActionText = "Arrêter", Enabled = !p.Vital });
                    else if (at != i) procs.Move(at, i);
                    var r = procs[i]; r.Act = () => Stop(p); r.Value = ram ? Fmt.Size(p.Memory) : p.Cpu.ToString("0.0 %"); r.Ratio = ram ? p.Memory / max : p.Cpu;
                    r.Sub = (p.Count > 1 ? p.Count + " processus  ·  " : "") + (ram ? "Processeur " + p.Cpu.ToString("0.0 %") : "Mémoire " + Fmt.Size(p.Memory)) + (p.Vital ? "  ·  Windows" : "");
                }
            }
            catch { }
            finally { beating = false; }
        }
        async void Stop(Proc p)
        {
            if (busy || !await Confirm("Arrêter " + p.Title + " ?", "Ce qui n'est pas enregistré sera perdu.", "Arrêter", true)) return;
            int failed = await Task.Run(() => Live.Stop(p)); Toast(failed == 0 ? p.Title + " arrêté" : "Windows a refusé d'arrêter " + p.Title); Beat();
        }

        /* ───────── Démarrage ───────── */
        async void ShowStart()
        {
            var d = await Task.Run(() => Tuple.Create(Startup.All(), Health.Services())); if (page != 8) return;
            var find = Find.Text.Trim(); bool ad = Places.Admin; var rows = new List<Row>();
            PageNote.Text = d.Item1.Count(x => x.On) + " programmes et " + d.Item2.Count(x => x.Auto) + " services se lancent avec Windows";
            rows.Add(new Row { Header = true, Title = "Programmes", Value = d.Item1.Count(x => x.On) + " sur " + d.Item1.Count });
            foreach (var x in d.Item1.Where(x => Has(x.Name + " " + x.Command, find)).OrderByDescending(x => x.On))
            {
                var r = new Row { Icon = "", Title = x.Name, Sub = x.Command, Toggle = true, Enabled = ad || x.Place == "Ce compte", Tint = x.On ? Ui.Accent : Ui.Dim, Value = x.On ? "Activé" : "Désactivé", ValueTint = x.On ? Ui.Ink : Ui.Dim };
                r.Init(x.On); r.Checked = on => { try { x.Set(on); } catch { Toast("Windows a refusé le changement"); } Keep(StartList, ShowStart); }; rows.Add(r);
            }
            rows.Add(new Row { Header = true, Title = ad ? "Services des logiciels" : "Services des logiciels  ·  droits administrateur requis", Value = d.Item2.Count(x => x.Auto) + " sur " + d.Item2.Count });
            foreach (var x in d.Item2.Where(x => Has(x.Title + " " + x.Company, find)).OrderByDescending(x => x.Auto))
            {
                var r = new Row { Icon = "", Title = x.Title, Sub = (x.Company != "" ? x.Company + "  ·  " : "") + (x.Running ? "En marche" : "Arrêté"), Toggle = true, Enabled = ad, Tint = x.Auto ? Ui.Accent : Ui.Dim, Value = x.Auto ? "Avec Windows" : "À la demande", ValueTint = x.Auto ? Ui.Ink : Ui.Dim, ValueWidth = 110 };
                r.Init(x.Auto); r.Checked = async on => { try { await Task.Run(() => x.Set(on)); } catch { Toast("Windows a refusé le changement"); } Keep(StartList, ShowStart); }; rows.Add(r);
            }
            StartList.ItemsSource = rows;
        }

        /* ───────── Santé ───────── */
        List<Fact> facts;
        async Task LoadHealth() { facts = await Task.Run(() => { try { return Health.All(); } catch { return new List<Fact>(); } }); if (page == 0 && scan != null) HomeHealthRow(); if (page == 9) ShowHealth(); }
        void ShowHealth()
        {
            if (facts == null) { PageNote.Text = "Contrôle en cours"; return; }
            int n = facts.Count(f => f.Mood == Mood.Warn || f.Mood == Mood.Bad); PageNote.Text = n == 0 ? "Tout va bien" : n + (n > 1 ? " points à surveiller" : " point à surveiller");
            var rows = new List<Row>(); Row R(Fact f) => new Row { Icon = f.Icon, Tint = Ui.Mood(f.Mood), Title = f.Title, Sub = f.Detail, Value = f.Value, ValueTint = f.Mood == Mood.Info ? Ui.Dim : Ui.Mood(f.Mood) };
            if (n > 0) { rows.Add(new Row { Header = true, Title = "À surveiller" }); rows.AddRange(facts.Where(f => f.Mood == Mood.Bad).Concat(facts.Where(f => f.Mood == Mood.Warn)).Select(R)); }
            foreach (var g in facts.Where(f => f.Mood == Mood.Good || f.Mood == Mood.Info).GroupBy(f => f.Group)) { rows.Add(new Row { Header = true, Title = g.Key }); rows.AddRange(g.Select(R)); }
            HealthList.ItemsSource = rows;
        }

        /* ───────── Outils Windows ───────── */
        async void ShowTools()
        {
            var d = await Task.Run(() => new { h = SystemTools.Hibernation, p = SystemTools.RestorePoints() }); if (page != 10) return;
            bool ad = Places.Admin; string need = "Demande les droits administrateur"; var rows = new List<Row> { new Row { Header = true, Title = "Récupérer de la place" } };
            var hib = new Row { Icon = "", Title = "Veille prolongée", Sub = ad ? "Désactivée, elle libère sa place ; le démarrage rapide s'arrête aussi" : need, Value = d.h > 0 ? Fmt.Size(d.h) : "", Toggle = true, Enabled = ad };
            hib.Init(d.h > 0); hib.Checked = async on => { try { await Task.Run(() => SystemTools.SetHibernation(on)); Toast(on ? "Veille prolongée activée" : Fmt.Size(d.h) + " libérés"); } catch { Toast("Windows a refusé le changement"); } ShowTools(); };
            rows.Add(hib);
            rows.Add(new Row { Icon = "", Title = "Points de restauration", Sub = d.p < 0 ? "Taille visible en administrateur" : "Limite réglable dans la protection du système", Value = d.p >= 0 ? Fmt.Size(d.p) : "", ActionText = "Régler", Act = () => Launch(Places.Sys("SystemPropertiesProtection.exe")) });
            rows.Add(Tool("", "Anciens composants de Windows", "Restes de mises à jour", "Nettoyer", "Les mises à jour déjà installées ne pourront plus être retirées. Compte quelques minutes.", SystemTools.CleanComponents, true));
            rows.Add(new Row { Header = true, Title = "Réparer et entretenir" });
            rows.Add(Tool("", "Fichiers de Windows", "Vérifie et répare les fichiers du système", "Réparer", "Windows contrôle tous ses fichiers et remplace ceux qui sont abîmés. Compte 10 à 30 minutes.", SystemTools.Repair, false));
            rows.Add(Tool("", "Optimiser " + drive.TrimEnd('\\'), "TRIM pour un SSD, défragmentation pour un disque dur", "Optimiser", "Rien n'est supprimé. Un disque dur peut demander plusieurs heures.", () => SystemTools.Optimize(drive), false));
            rows.Add(Tool("", "Cache des adresses Internet", "Utile quand un site ne répond plus", "Vider", null, SystemTools.FlushDns, false, false));
            rows.Add(new Row { Header = true, Title = "Réglages de Windows" });
            foreach (var x in new[] { new[] { "", "Mises à jour", "ms-settings:windowsupdate" }, new[] { "", "Stockage", "ms-settings:storagesense" }, new[] { "", "Applications installées", "ms-settings:appsfeatures" }, new[] { "", "Alimentation", "ms-settings:powersleep" }, new[] { "", "Sécurité Windows", "windowsdefender:" } })
                rows.Add(new Row { Icon = x[0], Tint = Ui.Dim, Title = x[1], Chevron = "", Click = () => Launch(x[2]) });
            ToolList.ItemsSource = rows;

            Row Tool(string icon, string title, string sub, string act, string warn, Action run, bool space, bool admin = true) => new Row { Icon = icon, Title = title, Sub = admin && !ad ? need : sub, ActionText = act, Enabled = ad || !admin, Act = async () =>
            {
                if (busy || (warn != null && !await Confirm(act + " : " + title + " ?", warn, act))) return;
                busy = cleaning = true; ScanBtn.IsEnabled = false; Load("En cours", title, 0.5, false);
                var di = new DriveInfo(Places.SystemDrive); long was = di.TotalFreeSpace; bool ok = true;
                try { await Task.Run(run); } catch { ok = false; }
                finally { busy = cleaning = false; ScanBtn.IsEnabled = true; Loading.Visibility = Visibility.Collapsed; }
                Toast(!ok ? "Windows n'a pas terminé l'opération" : space ? Fmt.Size(Math.Max(0, di.TotalFreeSpace - was)) + " libérés" : title + " : terminé");
            } };
        }
        void Launch(string what) { try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch { Toast("Windows n'a pas pu l'ouvrir"); } }

        /* ───────── Journal ───────── */
        void ShowLog()
        {
            var find = Find.Text.Trim(); var l = Journal.All().Where(x => Has(x.Name + " " + x.Path, find)).ToList();
            PageNote.Text = l.Count == 0 ? "Rien de supprimé pour l'instant" : Fmt.Size(l.Sum(x => x.Size)) + " libérés en tout";
            var rows = new List<Row>();
            foreach (var g in l.Take(1000).GroupBy(x => x.Date.ToLocalTime().Date))
            {
                rows.Add(new Row { Header = true, Title = g.Key.ToString("dddd d MMMM yyyy"), Value = Fmt.Size(g.Sum(x => x.Size)) });
                rows.AddRange(g.Select(x => new Row { Icon = x.Kind == "Nettoyage" ? "" : "", Title = x.Name, Sub = x.Path, Value = Fmt.Size(x.Size), Note = x.Date.ToLocalTime().ToString("HH:mm") }));
            }
            ((FrameworkElement)LogList.Parent).Visibility = page == 11 && rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LogList.ItemsSource = rows;
        }
    }
}
