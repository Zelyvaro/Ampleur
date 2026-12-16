using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ampleur
{
    /// <summary>Accès direct à Windows : lecture rapide des dossiers, suppression sans jamais suivre un lien.</summary>
    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FindData
        {
            public uint Attr;
            public uint CreateLow, CreateHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint SizeHigh, SizeLow, Tag, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;

            public long Size => ((long)SizeHigh << 32) | SizeLow;
            public bool IsDir => (Attr & 0x10) != 0;
            /// <summary>Jonction, lien symbolique ou point de montage : le contenu est ailleurs, on ne le suit jamais.</summary>
            public bool IsLink => (Attr & 0x400) != 0 && (Tag & 0x20000000) != 0;
            /// <summary>Fichier resté dans le cloud (OneDrive…) : le lire le téléchargerait.</summary>
            public bool IsCloud => (Attr & 0x441000) != 0;
            /// <summary>Compressé, creux ou dans le cloud : la taille affichée n'est pas la place réellement prise.</summary>
            public bool IsSpecial => (Attr & 0x441A00) != 0;
            public DateTime Write => ToDate(WriteHigh, WriteLow);
            public DateTime Created => ToDate(CreateHigh, CreateLow);
            public DateTime Newest { get { var a = Write; var b = Created; return a > b ? a : b; } }
            static DateTime ToDate(uint h, uint l)
            {
                long t = ((long)h << 32) | l;
                try { return DateTime.FromFileTimeUtc(t); } catch { return DateTime.UtcNow; }
            }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string n, int level, out FindData d, int op, IntPtr f, int flags);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFileW(IntPtr h, out FindData d);
        [DllImport("kernel32")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetCompressedFileSizeW(string n, out uint high);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFileW(string n);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool RemoveDirectoryW(string n);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetFileAttributesW(string n, uint a);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string n);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct HandleInfo { public uint Attr; public long C, A, W; public uint Vol, SizeH, SizeL, Links, IdH, IdL; }
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandle(IntPtr h, out HandleInfo i);

        static readonly IntPtr Invalid = new IntPtr(-1);
        const uint NoAttr = 0xFFFFFFFF;
        public static string Long(string p) => p.StartsWith(@"\\") ? p : @"\\?\" + p;

        /// <summary>Contenu d'un dossier. Renvoie false si Windows refuse l'accès.</summary>
        public static bool List(string dir, List<FindData> into)
        {
            into.Clear();
            var h = FindFirstFileExW(Long(dir).TrimEnd('\\') + @"\*", 1, out var d, 0, IntPtr.Zero, 2);
            if (h == Invalid) { int e = Marshal.GetLastWin32Error(); return e == 2 || e == 18; }
            try
            {
                do { if (d.Name != "." && d.Name != "..") into.Add(d); } while (FindNextFileW(h, out d));
            }
            finally { FindClose(h); }
            return true;
        }

        public static long DiskSize(string path, long fallback)
        {
            uint lo = GetCompressedFileSizeW(Long(path), out uint hi);
            if (lo == NoAttr && Marshal.GetLastWin32Error() != 0) return fallback;
            return ((long)hi << 32) | lo;
        }

        /// <summary>Nombre de noms du même fichier, et son identité sur le disque.</summary>
        public static uint Links(string path, out string id)
        {
            id = null;
            var h = CreateFileW(Long(path), 0x80, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (h == Invalid) return 1;
            try
            {
                if (!GetFileInformationByHandle(h, out var i)) return 1;
                id = i.Vol + ":" + i.IdH + ":" + i.IdL;
                return i.Links;
            }
            finally { CloseHandle(h); }
        }

        public static bool Exists(string path) => GetFileAttributesW(Long(path)) != NoAttr;

        /// <summary>Vrai si le chemin, ou l'un de ses parents, est un lien vers un autre endroit.</summary>
        public static bool ThroughLink(string path)
        {
            for (var p = path; !string.IsNullOrEmpty(p) && p.Length > 3; p = Places.Up(p))
            {
                uint a = GetFileAttributesW(Long(p));
                if (a == NoAttr || (a & 0x400) == 0) continue;
                var h = FindFirstFileExW(Long(p), 1, out var d, 0, IntPtr.Zero, 0);
                if (h == Invalid) return true;
                FindClose(h);
                if (d.IsLink) return true;
            }
            return false;
        }

        static bool Kill(string path, uint attr, bool dir)
        {
            var l = Long(path);
            if ((attr & 1) != 0) SetFileAttributesW(l, 0x80);
            return dir ? RemoveDirectoryW(l) : DeleteFileW(l);
        }

        /// <summary>Supprime définitivement. Les fichiers en cours d'utilisation restent en place. Renvoie le nombre d'éléments gardés.</summary>
        public static int Delete(string path, CancellationToken ct)
        {
            uint a = GetFileAttributesW(Long(path));
            if (a == NoAttr) return 0;
            if ((a & 0x10) == 0) return Kill(path, a, false) ? 0 : 1;
            int kept = 0;
            if ((a & 0x400) == 0)
            {
                var items = new List<FindData>();
                if (!List(path, items)) return 1;
                foreach (var d in items)
                {
                    ct.ThrowIfCancellationRequested();
                    var p = Places.Join(path, d.Name);
                    if (d.IsDir && !d.IsLink) kept += Delete(p, ct);
                    else if (!Kill(p, d.Attr, d.IsDir)) kept++;
                }
            }
            if (kept == 0 && !Kill(path, a, true)) kept++;
            return kept;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ShOp { public IntPtr Hwnd; public uint Func; public string From; public string To; public ushort Flags; public bool Aborted; public IntPtr Map; public string Title; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref ShOp op);

        /// <summary>Met à la corbeille. Si l'élément est trop gros pour elle, Windows demande confirmation.</summary>
        public static bool Recycle(IntPtr owner, string path)
        {
            if (path.IndexOfAny(new[] { '*', '?' }) >= 0) return false;
            var op = new ShOp { Hwnd = owner, Func = 3, From = path + "\0\0", Flags = 0x40 | 0x10 | 0x4000 };
            int r = SHFileOperationW(ref op);
            return r == 0 && !op.Aborted && !Exists(path);
        }

        [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Cb; public long Size, Count; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref BinInfo i);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, uint flags);
        public static long BinSize()
        {
            var i = new BinInfo { Cb = Marshal.SizeOf(typeof(BinInfo)) };
            return SHQueryRecycleBinW(null, ref i) == 0 ? i.Size : 0;
        }
        public static void EmptyBin() => SHEmptyRecycleBinW(IntPtr.Zero, null, 7);

        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
        public static void DarkFrame(IntPtr h)
        {
            int on = 1, round = 2;
            try { DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 33, ref round, 4); } catch { }
        }
    }
}
