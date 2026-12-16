using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ampleur
{
    sealed class FileItem
    {
        public Node Dir; public string Name; public long Size; public DateTime Write; public bool Cloud;
        public string Path => Places.Join(Dir.Path, Name);
    }

    sealed class Node
    {
        public string Name; public Node Parent; public List<Node> Dirs = new List<Node>();
        public List<FileItem> Big = new List<FileItem>();
        public long Own, Total; public int Files; public bool Denied;
        /// <summary>Date du fichier modifié le plus récemment, sous-dossiers compris.</summary>
        public DateTime Newest;
        public string Path => Parent == null ? Name : Places.Join(Parent.Path, Name);

        public long Sum()
        {
            Total = Own;
            foreach (var d in Dirs) { Total += d.Sum(); if (d.Newest > Newest) Newest = d.Newest; }
            return Total;
        }
        void Shrink(long by) { for (var n = this; n != null; n = n.Parent) n.Total -= by; }
        public void Detach() { if (Parent != null && Parent.Dirs.Remove(this)) Parent.Shrink(Total); }
        public void Detach(FileItem f) { if (!Big.Remove(f)) return; Own -= f.Size; Shrink(f.Size); }
        /// <summary>Remplace le contenu par une analyse plus récente du même dossier.</summary>
        public void Replace(Node fresh)
        {
            long gone = Total - fresh.Total;
            Dirs = fresh.Dirs; foreach (var d in Dirs) d.Parent = this;
            Big = fresh.Big; foreach (var f in Big) f.Dir = this;
            Own = fresh.Own; Files = fresh.Files; Newest = fresh.Newest; Denied = fresh.Denied;
            Shrink(gone);
        }
        public int AllFiles { get { int n = 0; var s = new Stack<Node>(); s.Push(this); while (s.Count > 0) { var x = s.Pop(); n += x.Files; foreach (var d in x.Dirs) s.Push(d); } return n; } }
        public IEnumerable<FileItem> AllBig()
        {
            var todo = new Stack<Node>(); todo.Push(this);
            while (todo.Count > 0)
            {
                var n = todo.Pop();
                foreach (var f in n.Big) yield return f;
                foreach (var d in n.Dirs) todo.Push(d);
            }
        }
        public Node Find(string path)
        {
            var root = Path.TrimEnd('\\'); path = path.TrimEnd('\\');
            if (string.Equals(root, path, StringComparison.OrdinalIgnoreCase)) return this;
            if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            var n = this;
            foreach (var part in path.Substring(root.Length + 1).Split('\\'))
            {
                n = n.Dirs.FirstOrDefault(d => string.Equals(d.Name, part, StringComparison.OrdinalIgnoreCase));
                if (n == null) return null;
            }
            return n;
        }
    }

    sealed class ScanResult
    {
        public Dictionary<string, long[]> Types;
        public Node Root; public long Size, Free, Files; public int Denied; public TimeSpan Time;
        public void Count(Dictionary<string, long[]> t, int sign) { foreach (var k in t) { if (!Types.TryGetValue(k.Key, out var v)) Types[k.Key] = v = new long[2]; v[0] += sign * k.Value[0]; v[1] += sign * k.Value[1]; } }
        public long Used => Size - Free;
        /// <summary>Espace occupé que l'analyse n'a pas pu attribuer à un fichier visible.</summary>
        public long Hidden => Math.Max(0, Used - Root.Total);
    }

    sealed class Scanner
    {
        public const long BigFile = 10L << 20;
        long files, bytes; int denied, pending;
        public long Files => Interlocked.Read(ref files);
        public long Bytes => Interlocked.Read(ref bytes);

        public Task<ScanResult> Run(string root, CancellationToken ct) => Task.Run(() =>
        {
            var t = DateTime.UtcNow;
            string store = Path.Combine(Places.Windows, "WinSxS");
            var top = new Node { Name = root };
            var work = new ConcurrentStack<Tuple<Node, string>>();
            pending = 1; work.Push(Tuple.Create(top, root));
            int count = Math.Max(4, Math.Min(12, Environment.ProcessorCount));
            var types = new ConcurrentBag<Dictionary<string, long[]>>();
            var threads = Enumerable.Range(0, count).Select(_ => Task.Factory.StartNew(() =>
            {
                var items = new List<Native.FindData>(256);
                var ext = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase); types.Add(ext);
                while (Volatile.Read(ref pending) > 0 && !ct.IsCancellationRequested)
                {
                    if (!work.TryPop(out var w)) { Thread.Sleep(1); continue; }
                    try { One(w.Item1, w.Item2, items, work, store, ext); }
                    finally { Interlocked.Decrement(ref pending); }
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(threads);
            ct.ThrowIfCancellationRequested();
            top.Sum();
            var all = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var t1 in types) foreach (var k in t1) { if (!all.TryGetValue(k.Key, out var v)) all[k.Key] = v = new long[2]; v[0] += k.Value[0]; v[1] += k.Value[1]; }
            var r = new ScanResult { Types = all, Root = top, Files = files, Denied = denied, Time = DateTime.UtcNow - t };
            try { var d = new DriveInfo(root); r.Size = d.TotalSize; r.Free = d.TotalFreeSpace; } catch { r.Size = top.Total; }
            return r;
        }, ct);

        void One(Node n, string path, List<Native.FindData> items, ConcurrentStack<Tuple<Node, string>> work, string store, Dictionary<string, long[]> ext)
        {
            if (!Native.List(path, items)) { n.Denied = true; Interlocked.Increment(ref denied); return; }
            bool inStore = path.StartsWith(store, StringComparison.OrdinalIgnoreCase);
            long own = 0;
            var subs = new List<Tuple<Node, string>>();
            foreach (var d in items)
            {
                if (d.IsLink) continue;
                if (d.IsDir)
                {
                    var c = new Node { Name = d.Name, Parent = n };
                    n.Dirs.Add(c);
                    subs.Add(Tuple.Create(c, Places.Join(path, d.Name)));
                    continue;
                }
                long s = d.Size;
                if (d.IsSpecial) s = Native.DiskSize(Places.Join(path, d.Name), s);
                // Les tout petits fichiers tiennent dans l'index du disque, les autres occupent des blocs entiers.
                s = s <= 700 ? 0 : (s + 4095) & ~4095L;
                // WinSxS : la plupart des fichiers sont les mêmes que ceux de System32, déjà comptés.
                if (inStore && s > 0 && Native.Links(Places.Join(path, d.Name), out _) > 1) s = 0;
                own += s; n.Files++;
                var w = d.Write; if (w > n.Newest) n.Newest = w;
                int dot = d.Name.LastIndexOf('.'); var x = dot <= 0 || d.Name.Length - dot > 12 ? "" : d.Name.Substring(dot);
                if (!ext.TryGetValue(x, out var e)) ext[x] = e = new long[2];
                e[0] += s; e[1]++;
                if (s >= BigFile) n.Big.Add(new FileItem { Dir = n, Name = d.Name, Size = s, Write = w, Cloud = d.IsCloud });
            }
            n.Own = own;
            Interlocked.Add(ref files, n.Files); Interlocked.Add(ref bytes, own);
            if (subs.Count > 0) { Interlocked.Add(ref pending, subs.Count); work.PushRange(subs.ToArray()); }
        }
    }
}
