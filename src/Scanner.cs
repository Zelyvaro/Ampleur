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
        public string Path => Parent == null ? Name : Places.Join(Parent.Path, Name);

        public long Sum()
        {
            Total = Own;
            foreach (var d in Dirs) Total += d.Sum();
            return Total;
        }
        void Shrink(long by) { for (var n = this; n != null; n = n.Parent) n.Total -= by; }
        public void Detach() { if (Parent != null && Parent.Dirs.Remove(this)) Parent.Shrink(Total); }
        public void Detach(FileItem f) { if (!Big.Remove(f)) return; Own -= f.Size; Shrink(f.Size); }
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
        public Node Root; public long Size, Free, Files; public int Denied; public TimeSpan Time;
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
            var threads = Enumerable.Range(0, count).Select(_ => Task.Factory.StartNew(() =>
            {
                var items = new List<Native.FindData>(256);
                while (Volatile.Read(ref pending) > 0 && !ct.IsCancellationRequested)
                {
                    if (!work.TryPop(out var w)) { Thread.Sleep(1); continue; }
                    try { One(w.Item1, w.Item2, items, work, store); }
                    finally { Interlocked.Decrement(ref pending); }
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(threads);
            ct.ThrowIfCancellationRequested();
            top.Sum();
            var r = new ScanResult { Root = top, Files = files, Denied = denied, Time = DateTime.UtcNow - t };
            try { var d = new DriveInfo(root); r.Size = d.TotalSize; r.Free = d.TotalFreeSpace; } catch { r.Size = top.Total; }
            return r;
        }, ct);

        void One(Node n, string path, List<Native.FindData> items, ConcurrentStack<Tuple<Node, string>> work, string store)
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
                if (s >= BigFile) n.Big.Add(new FileItem { Dir = n, Name = d.Name, Size = s, Write = d.Write, Cloud = d.IsCloud });
            }
            n.Own = own;
            Interlocked.Add(ref files, n.Files); Interlocked.Add(ref bytes, own);
            if (subs.Count > 0) { Interlocked.Add(ref pending, subs.Count); work.PushRange(subs.ToArray()); }
        }
    }
}
