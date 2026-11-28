// Hallow Find - the file index: every file and folder name in compact parallel arrays (no object per file).
//   Parent[i]     the folder it's in (-1 for a root such as "C:"); a parent always has a lower index than its children
//   NameOff/Len   where its name sits in Pool (the original text) and in Fold (the same name folded to one byte per character for
//                 fast case-insensitive matching: ASCII lower-cased; other characters hashed into 128-255 and checked again exactly)
//   Flags         folder / deleted / hidden / system / reparse point / root / "noisy" (AppData, node_modules, .git ... ranked lower)
//   Size, MTime   bytes (files) and last write time in minutes since 1970 (UTC)
//   FirstChild / NextSibling   the folder tree, so a path can be found without a dictionary
// ~60-70 bytes per entry including the name: 1.5 million entries is about 100 MB. Saved to index.bin (local only) for fast starts.
// Thread safety: Lock (readers = searches, writer = the walk / the change watcher).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace HallowFind
{
    public sealed class FileIndex
    {
        public const byte FDir = 1, FDeleted = 2, FHidden = 4, FSystem = 8, FReparse = 16, FRoot = 32, FNoisy = 64;
        public int Count;                          // slots used (deleted ones included until Compact)
        public int[] Parent, NameOff, FirstChild, NextSibling, MTime;
        public ushort[] NameLen;
        public byte[] Flags, Depth;
        public long[] Size;
        public char[] Pool; public byte[] Fold; public int PoolLen;
        public int Files, Dirs, Deleted;
        public int Version;                        // bumped on every change (search caches compare it)
        public int DirVersion;                     // bumped only when a folder is added, removed or renamed (the folder-path cache)
        public DateTime BuiltUtc; public double BuildSeconds;
        public readonly List<int> Roots = new List<int>();
        public readonly ReaderWriterLockSlim Lock = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);

        public FileIndex() : this(4096, 65536) { }
        public FileIndex(int cap, int poolCap)
        {
            cap = Math.Max(16, cap); poolCap = Math.Max(256, poolCap);
            Parent = new int[cap]; NameOff = new int[cap]; FirstChild = new int[cap]; NextSibling = new int[cap]; MTime = new int[cap];
            NameLen = new ushort[cap]; Flags = new byte[cap]; Depth = new byte[cap]; Size = new long[cap];
            Pool = new char[poolCap]; Fold = new byte[poolCap];
        }
        public int LiveCount { get { return Files + Dirs; } }

        // ---- the fold table: char -> one byte
        public static readonly byte[] FoldMap = MakeFold();
        static byte[] MakeFold()
        {
            var m = new byte[65536];
            for (int c = 0; c < 65536; c++)
            {
                char l = char.ToLowerInvariant((char)c);
                m[c] = l < 128 ? (byte)l : (byte)(128 + (l % 127) + 1);   // 129..255 (never 0..128)
            }
            return m;
        }
        public static byte[] FoldText(string s, out bool ascii)
        {
            var b = new byte[s.Length]; ascii = true;
            for (int i = 0; i < s.Length; i++) { b[i] = FoldMap[s[i]]; if (b[i] >= 128) ascii = false; }
            return b;
        }

        void Grow(int need)
        {
            if (need <= Parent.Length) return;
            int n = Math.Max(need, Parent.Length + Parent.Length / 2 + 1024);
            Array.Resize(ref Parent, n); Array.Resize(ref NameOff, n); Array.Resize(ref FirstChild, n); Array.Resize(ref NextSibling, n); Array.Resize(ref MTime, n);
            Array.Resize(ref NameLen, n); Array.Resize(ref Flags, n); Array.Resize(ref Depth, n); Array.Resize(ref Size, n);
        }
        void GrowPool(int need)
        {
            if (need <= Pool.Length) return;
            int n = Math.Max(need, Pool.Length + Pool.Length / 2 + 65536);
            Array.Resize(ref Pool, n); Array.Resize(ref Fold, n);
        }

        static readonly HashSet<string> NoisyAnywhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "appdata", "node_modules", ".git", ".svn", "__pycache__", ".cache", "winsxs", "$recycle.bin", ".vs", "obj" };
        static readonly HashSet<string> NoisyAtDrive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "windows", "programdata", "$windows.~bt", "$winreagent", "recovery", "perflogs" };

        // caller holds the write lock
        public int AddRoot(string path)
        {
            var name = path.TrimEnd('\\');
            int id = Add(-1, name, Native.AttrDirectory, 0, 0);
            Flags[id] |= FRoot; Roots.Add(id);
            return id;
        }
        public int Add(int parent, string name, uint attrs, long size, int minutes)
        {
            int id = Count; Grow(id + 1);
            int len = Math.Min(name.Length, 65535);
            GrowPool(PoolLen + len);
            name.CopyTo(0, Pool, PoolLen, len);
            for (int k = 0; k < len; k++) Fold[PoolLen + k] = FoldMap[name[k]];
            NameOff[id] = PoolLen; NameLen[id] = (ushort)len; PoolLen += len;
            byte f = 0;
            bool dir = (attrs & Native.AttrDirectory) != 0;
            if (dir) f |= FDir;
            if ((attrs & Native.AttrHidden) != 0) f |= FHidden;
            if ((attrs & Native.AttrSystem) != 0) f |= FSystem;
            if ((attrs & Native.AttrReparse) != 0) f |= FReparse;
            Parent[id] = parent; Size[id] = dir ? 0 : size; MTime[id] = minutes; FirstChild[id] = -1; NextSibling[id] = -1;
            if (parent >= 0)
            {
                Depth[id] = (byte)Math.Min(255, Depth[parent] + 1);
                if ((Flags[parent] & FNoisy) != 0 || NoisyAnywhere.Contains(name) || (Depth[parent] == 0 && IsDriveName(parent) && NoisyAtDrive.Contains(name))) f |= FNoisy;
                NextSibling[id] = FirstChild[parent]; FirstChild[parent] = id;
            }
            Flags[id] = f;
            if (dir) { Dirs++; DirVersion++; } else Files++;
            Count++; Version++;
            return id;
        }
        bool IsDriveName(int i) { return NameLen[i] == 2 && Pool[NameOff[i] + 1] == ':'; }

        public bool IsLive(int i) { return i >= 0 && i < Count && (Flags[i] & FDeleted) == 0; }
        public bool IsDir(int i) { return (Flags[i] & FDir) != 0; }
        public string Name(int i) { return new string(Pool, NameOff[i], NameLen[i]); }
        public string FullPath(int i)
        {
            if ((Flags[i] & FRoot) != 0) { var r = Name(i); return r.Length == 2 && r[1] == ':' ? r + "\\" : r; }
            var parts = new List<int>(); int x = i;
            while (x >= 0) { parts.Add(x); x = Parent[x]; }
            var sb = new StringBuilder(128);
            for (int k = parts.Count - 1; k >= 0; k--) { if (sb.Length > 0) sb.Append('\\'); sb.Append(Pool, NameOff[parts[k]], NameLen[parts[k]]); }
            return sb.ToString();
        }
        // the folder a result is in ("C:\Users\me\Documents"), or "" for a root
        public string FolderOf(int i) { var p = Parent[i]; return p < 0 ? "" : FullPath(p); }

        bool NameIs(int i, string name)
        {
            if (NameLen[i] != name.Length) return false;
            int o = NameOff[i];
            for (int k = 0; k < name.Length; k++)
            {
                char a = Pool[o + k], b = name[k];
                if (a != b && char.ToUpperInvariant(a) != char.ToUpperInvariant(b)) return false;
            }
            return true;
        }
        public int FindChild(int parent, string name)
        {
            for (int c = FirstChild[parent]; c >= 0; c = NextSibling[c])
                if ((Flags[c] & FDeleted) == 0 && NameIs(c, name)) return c;
            return -1;
        }
        // the root a path is under (and the rest of the path after it); -1 = not inside any root
        public int RootOf(string path, out string rest)
        {
            rest = null; path = path.TrimEnd('\\');
            int best = -1, bestLen = -1;
            foreach (var r in Roots)
            {
                if ((Flags[r] & FDeleted) != 0) continue;
                var rn = Name(r);
                if (path.Length == rn.Length && string.Compare(path, rn, StringComparison.OrdinalIgnoreCase) == 0) { if (rn.Length > bestLen) { best = r; bestLen = rn.Length; rest = ""; } }
                else if (path.Length > rn.Length && path[rn.Length] == '\\' && path.StartsWith(rn, StringComparison.OrdinalIgnoreCase) && rn.Length > bestLen) { best = r; bestLen = rn.Length; rest = path.Substring(rn.Length + 1); }
            }
            return best;
        }
        public int Find(string path)
        {
            string rest; int id = RootOf(path, out rest);
            if (id < 0) return -1;
            if (rest.Length == 0) return id;
            foreach (var part in rest.Split('\\'))
            {
                if (part.Length == 0) continue;
                id = FindChild(id, part); if (id < 0) return -1;
            }
            return id;
        }

        // ---- changes (caller holds the write lock)
        public void Remove(int i)
        {
            if (!IsLive(i)) return;
            RemoveChildren(i);
            Flags[i] |= FDeleted; Deleted++; if (IsDir(i)) Dirs--; else Files--;
            if ((Flags[i] & FRoot) != 0) Roots.Remove(i);
            if (IsDir(i)) DirVersion++;
            Version++;
        }
        public void RemoveChildren(int i)
        {
            var stack = new Stack<int>();
            for (int c = FirstChild[i]; c >= 0; c = NextSibling[c]) stack.Push(c);
            while (stack.Count > 0)
            {
                int x = stack.Pop(); if ((Flags[x] & FDeleted) != 0) continue;
                for (int c = FirstChild[x]; c >= 0; c = NextSibling[c]) stack.Push(c);
                Flags[x] |= FDeleted; Deleted++; if (IsDir(x)) Dirs--; else Files--;
            }
            FirstChild[i] = -1; Version++; DirVersion++;
        }
        public void Rename(int i, string name)
        {
            int len = Math.Min(name.Length, 65535);
            GrowPool(PoolLen + len);
            name.CopyTo(0, Pool, PoolLen, len);
            for (int k = 0; k < len; k++) Fold[PoolLen + k] = FoldMap[name[k]];
            NameOff[i] = PoolLen; NameLen[i] = (ushort)len; PoolLen += len;
            Version++; if (IsDir(i)) DirVersion++;
        }
        public void Update(int i, uint attrs, long size, int minutes)
        {
            if (!IsDir(i)) Size[i] = size;
            MTime[i] = minutes;
            byte f = (byte)(Flags[i] & ~(FHidden | FSystem));
            if ((attrs & Native.AttrHidden) != 0) f |= FHidden;
            if ((attrs & Native.AttrSystem) != 0) f |= FSystem;
            Flags[i] = f; Version++;
        }

        // drops deleted entries and wasted name space (renames). Order is kept, so parents stay before children. Caller holds the write lock.
        public void Compact()
        {
            var map = new int[Count]; int n = 0, pool = 0;
            for (int i = 0; i < Count; i++) { if ((Flags[i] & FDeleted) != 0) { map[i] = -1; continue; } map[i] = n++; pool += NameLen[i]; }
            var nx = new FileIndex(n + 1024, pool + 65536);
            for (int i = 0; i < Count; i++)
            {
                int j = map[i]; if (j < 0) continue;
                int p = Parent[i];
                if (p >= 0 && map[p] < 0) { map[i] = -1; continue; }   // orphan (shouldn't happen)
                nx.Parent[j] = p < 0 ? -1 : map[p];
                Array.Copy(Pool, NameOff[i], nx.Pool, nx.PoolLen, NameLen[i]); Array.Copy(Fold, NameOff[i], nx.Fold, nx.PoolLen, NameLen[i]);
                nx.NameOff[j] = nx.PoolLen; nx.NameLen[j] = NameLen[i]; nx.PoolLen += NameLen[i];
                nx.Flags[j] = Flags[i]; nx.Depth[j] = Depth[i]; nx.Size[j] = Size[i]; nx.MTime[j] = MTime[i];
            }
            nx.Count = n;
            Parent = nx.Parent; NameOff = nx.NameOff; NameLen = nx.NameLen; Flags = nx.Flags; Depth = nx.Depth; Size = nx.Size; MTime = nx.MTime;
            Pool = nx.Pool; Fold = nx.Fold; PoolLen = nx.PoolLen; FirstChild = nx.FirstChild; NextSibling = nx.NextSibling; Count = n; Deleted = 0;
            Relink(); Version++; DirVersion++;
        }
        // children lists, roots and counts from Parent / Flags
        void Relink()
        {
            Roots.Clear(); Files = Dirs = 0;
            for (int i = 0; i < Count; i++) { FirstChild[i] = -1; NextSibling[i] = -1; }
            for (int i = Count - 1; i >= 0; i--)
            {
                if ((Flags[i] & FDeleted) != 0) continue;
                if ((Flags[i] & FDir) != 0) Dirs++; else Files++;
                int p = Parent[i];
                if (p < 0) continue;
                NextSibling[i] = FirstChild[p]; FirstChild[p] = i;
            }
            for (int i = 0; i < Count; i++) if ((Flags[i] & FRoot) != 0 && (Flags[i] & FDeleted) == 0) Roots.Add(i);
        }

        // after a walk: give back the growth slack (the arrays grow by half each time they fill up). Caller holds the write lock.
        public void Trim()
        {
            int n = Count + 4096, pl = PoolLen + 65536;
            if (Parent.Length > n + n / 16)
            {
                Array.Resize(ref Parent, n); Array.Resize(ref NameOff, n); Array.Resize(ref FirstChild, n); Array.Resize(ref NextSibling, n); Array.Resize(ref MTime, n);
                Array.Resize(ref NameLen, n); Array.Resize(ref Flags, n); Array.Resize(ref Depth, n); Array.Resize(ref Size, n);
            }
            if (Pool.Length > pl + pl / 16) { Array.Resize(ref Pool, pl); Array.Resize(ref Fold, pl); }
        }

        public List<string> RootPaths() { var l = new List<string>(); foreach (var r in Roots) l.Add(Name(r)); return l; }
        public long MemoryBytes { get { long c = Parent.Length; return c * (4 * 5 + 2 + 1 + 1 + 8) + (long)Pool.Length * 3; } }

        // ================================================================ index.bin
        // "HFIX" v1 | built (UTC ticks) | build seconds | roots | n | parent[] flags[] size[] mtime[] namelen[] | pool chars | pool[]
        const int Magic = 0x58494648, FormatVersion = 1;
        // caller holds at least the read lock. Writes the live entries only (compacted), to a temp file first.
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var map = new int[Count]; int n = 0; long pool = 0;
            for (int i = 0; i < Count; i++)
            {
                bool dead = (Flags[i] & FDeleted) != 0 || (Parent[i] >= 0 && map[Parent[i]] < 0);
                map[i] = dead ? -1 : n++; if (!dead) pool += NameLen[i];
            }
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(Magic); w.Write(FormatVersion); w.Write(BuiltUtc.Ticks); w.Write(BuildSeconds);
                var roots = RootPaths(); w.Write(roots.Count); foreach (var r in roots) w.Write(r);
                w.Write(n);
                var ints = new int[n]; var bytes = new byte[n]; var longs = new long[n]; var shorts = new ushort[n];
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) ints[j] = Parent[i] < 0 ? -1 : map[Parent[i]]; }
                WriteArr(w, ints, n * 4);
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) bytes[j] = Flags[i]; }
                WriteArr(w, bytes, n);
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) longs[j] = Size[i]; }
                WriteArr(w, longs, n * 8);
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) ints[j] = MTime[i]; }
                WriteArr(w, ints, n * 4);
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) shorts[j] = NameLen[i]; }
                WriteArr(w, shorts, n * 2);
                w.Write(pool);
                var chars = new char[Math.Min(pool, 1 << 20) + 65536]; int fill = 0;
                for (int i = 0; i < Count; i++)
                {
                    if (map[i] < 0) continue;
                    if (fill + NameLen[i] > chars.Length) { WriteArr(w, chars, fill * 2); fill = 0; }
                    Array.Copy(Pool, NameOff[i], chars, fill, NameLen[i]); fill += NameLen[i];
                }
                WriteArr(w, chars, fill * 2);
                w.Write(Magic);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
        static void WriteArr(BinaryWriter w, Array a, int byteCount)
        {
            var buf = new byte[Math.Min(byteCount, 1 << 20)];
            for (int done = 0; done < byteCount; )
            {
                int k = Math.Min(buf.Length, byteCount - done);
                Buffer.BlockCopy(a, done, buf, 0, k); w.Write(buf, 0, k); done += k;
            }
        }
        static void ReadArr(BinaryReader r, Array a, int byteCount)
        {
            var buf = new byte[Math.Min(Math.Max(byteCount, 1), 1 << 20)];
            for (int done = 0; done < byteCount; )
            {
                int k = Math.Min(buf.Length, byteCount - done);
                int got = r.Read(buf, 0, k); if (got <= 0) throw new EndOfStreamException();
                Buffer.BlockCopy(buf, 0, a, done, got); done += got;
            }
        }
        // null = missing, damaged or another format (then the index is simply built again)
        public static FileIndex Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var r = new BinaryReader(fs))
                {
                    if (r.ReadInt32() != Magic || r.ReadInt32() != FormatVersion) return null;
                    var built = new DateTime(r.ReadInt64(), DateTimeKind.Utc); var secs = r.ReadDouble();
                    int rc = r.ReadInt32(); if (rc < 0 || rc > 1000) return null;
                    for (int k = 0; k < rc; k++) r.ReadString();
                    int n = r.ReadInt32(); if (n < 0 || n > 100000000) return null;
                    var ix = new FileIndex(n + 4096, 16);
                    ReadArr(r, ix.Parent, n * 4); ReadArr(r, ix.Flags, n); ReadArr(r, ix.Size, n * 8); ReadArr(r, ix.MTime, n * 4); ReadArr(r, ix.NameLen, n * 2);
                    long pool = r.ReadInt64(); if (pool < 0 || pool > int.MaxValue / 2) return null;
                    ix.Pool = new char[pool + 65536]; ix.Fold = new byte[pool + 65536];
                    ReadArr(r, ix.Pool, (int)pool * 2);
                    if (r.ReadInt32() != Magic) return null;
                    ix.PoolLen = (int)pool; ix.Count = n; ix.BuiltUtc = built; ix.BuildSeconds = secs;
                    int off = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int p = ix.Parent[i];
                        if (p >= i || p < -1) return null;   // parents come first - anything else is damage
                        ix.NameOff[i] = off; off += ix.NameLen[i];
                        ix.Depth[i] = p < 0 ? (byte)0 : (byte)Math.Min(255, ix.Depth[p] + 1);
                    }
                    if (off != pool) return null;
                    var fm = FoldMap; var pc = ix.Pool; var fo = ix.Fold;
                    for (int k = 0; k < off; k++) fo[k] = fm[pc[k]];
                    ix.Relink();
                    return ix;
                }
            }
            catch { return null; }
        }
    }
}
