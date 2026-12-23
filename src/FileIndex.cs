// Hallow Find - the file index: every file and folder name in compact parallel arrays (no object per file).
//   Parent[i]     the folder it's in (-1 for a root such as "C:"); a parent always has a lower index than its children
//   NameOff/Len   where its name sits in Fold: the name folded to one byte per character (lower case; Latin-1 characters as
//                 themselves, anything else hashed into 128-255 and checked again exactly). Search scans this directly.
//   Upper         one bit per pool byte: "this character was upper case" - with Fold that gives the original name back for
//                 every name made of Latin-1 characters (almost all of them). Other names ("wide": CJK, emoji, Greek ...) keep
//                 their original text in Wide as well (FWide). 1.125 bytes per character instead of 3 (a char pool + a fold pool).
//   Flags         folder / deleted / hidden / system / reparse point / root / "noisy" (AppData, node_modules, .git ... ranked lower) / wide
//   Size, MTime   bytes and last write time in minutes since 1970 (UTC). 1.5: a folder's Size is everything under it added up
//                 (Everything-style: a file's size is added to every folder above it as it comes in, and taken off again when it
//                 changes or goes) - so folder rows show a size and size: works on folders. index.bin still writes 0 for folders.
//   FirstChild / NextSibling   the folder tree, so a path can be found without a dictionary
// About 32 bytes per entry plus 1.125 per name character: ~50 bytes per entry with 16-character names (1.5 million ~ 72 MB).
// Saved to index.bin (local only) for fast starts; the file format is unchanged (names are written as UTF-16, as before).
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
        public const byte FDir = 1, FDeleted = 2, FHidden = 4, FSystem = 8, FReparse = 16, FRoot = 32, FNoisy = 64, FWide = 128;
        public int Count;                          // slots used (deleted ones included until Compact)
        public int[] Parent, NameOff, FirstChild, NextSibling, MTime;
        public ushort[] NameLen;
        public byte[] Flags, Depth;
        public long[] Size;
        public byte[] Fold, Upper; public int PoolLen;
        public readonly Dictionary<int, string> Wide = new Dictionary<int, string>();   // NameOff -> the original name, for FWide entries
        public int Files, Dirs, Deleted;
        public int Version;                        // bumped on every change (search caches compare it)
        public int DirVersion;                     // bumped only when a folder is added, removed or renamed (folder caches)
        public DateTime BuiltUtc; public double BuildSeconds;
        public readonly List<int> Roots = new List<int>();
        public readonly ReaderWriterLockSlim Lock = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);

        public FileIndex() : this(4096, 65536) { }
        public FileIndex(int cap, int poolCap)
        {
            cap = Math.Max(16, cap); poolCap = Math.Max(256, poolCap);
            Parent = new int[cap]; NameOff = new int[cap]; FirstChild = new int[cap]; NextSibling = new int[cap]; MTime = new int[cap];
            NameLen = new ushort[cap]; Flags = new byte[cap]; Depth = new byte[cap]; Size = new long[cap];
            Fold = new byte[poolCap]; Upper = new byte[(poolCap >> 3) + 1];
        }
        public int LiveCount { get { return Files + Dirs; } }

        // ---- the fold table: char -> one byte. Latin-1 characters fold to their lower-case Latin-1 byte; everything else that isn't
        // lower-case ASCII after folding is hashed into 129..255 (never 0..127, so an ASCII search word can't hit it by accident).
        static readonly bool[] Narrow = new bool[256], IsUp = new bool[256];   // Narrow[c]: the original comes back from its folded byte plus one "upper case" bit
        public static readonly byte[] FoldMap = MakeFold();
        static byte[] MakeFold()
        {
            var m = new byte[65536];
            for (int c = 0; c < 65536; c++)
            {
                char l = char.ToLowerInvariant((char)c);
                m[c] = l < 256 ? (byte)l : (byte)(128 + (l % 127) + 1);   // hashed: 129..255
            }
            for (int c = 0; c < 256; c++)
            {
                char l = char.ToLowerInvariant((char)c);
                if (l == c) { Narrow[c] = true; continue; }
                if (l < 256 && char.ToUpperInvariant(l) == c) { Narrow[c] = true; IsUp[c] = true; }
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
            if (need <= Fold.Length) return;
            int n = Math.Max(need, Fold.Length + Fold.Length / 2 + 65536);
            Array.Resize(ref Fold, n); Array.Resize(ref Upper, (n >> 3) + 1);
        }

        // writes a name at the end of the pool; true = it's "wide" (kept in Wide too)
        bool PutName(string name, int len, out int off)
        {
            GrowPool(PoolLen + len);
            off = PoolLen; bool wide = false;
            var f = Fold; var up = Upper; var fm = FoldMap;
            for (int k = 0; k < len; k++)
            {
                char c = name[k]; f[off + k] = fm[c];
                if (c >= 256 || !Narrow[c]) wide = true;
                else if (IsUp[c]) { int p = off + k; up[p >> 3] |= (byte)(1 << (p & 7)); }
            }
            if (wide) Wide[off] = len == name.Length ? name : name.Substring(0, len);
            PoolLen += len;
            return wide;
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
            int len = Math.Min(name.Length, 65535), off;
            bool wide = PutName(name, len, out off);
            NameOff[id] = off; NameLen[id] = (ushort)len;
            byte f = wide ? FWide : (byte)0;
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
            else Depth[id] = 0;
            Flags[id] = f;
            if (dir) { Dirs++; DirVersion++; } else Files++;
            Count++; Version++;
            if (!dir && size != 0 && parent >= 0) AddUp(parent, size);
            return id;
        }
        // 1.5: adds `delta` bytes to folder p and every folder above it
        void AddUp(int p, long delta)
        {
            var par = Parent; var sz = Size;
            for (int x = p; x >= 0; x = par[x]) sz[x] += delta;
        }
        // 1.5: every folder's size from scratch (after index.bin is loaded - it keeps 0 for folders). One pass from the end: children
        // come after their parents, so an entry is complete before it's added to its parent. Caller holds the write lock (or owns the index).
        public void SumFolderSizes()
        {
            var par = Parent; var sz = Size; var fl = Flags;
            for (int i = 0; i < Count; i++) if ((fl[i] & FDir) != 0) sz[i] = 0;
            for (int i = Count - 1; i >= 0; i--)
            {
                if ((fl[i] & FDeleted) != 0) continue;
                int p = par[i]; if (p >= 0) sz[p] += sz[i];
            }
            Version++;
        }
        // 1.6: null = the index hangs together, else what's wrong (then the catch-up at start does a full walk instead). Cheap: one pass.
        public string Check()
        {
            if (Count < 0 || Count > Parent.Length || PoolLen > Fold.Length) return "the arrays are shorter than the count";
            int files = 0, dirs = 0;
            for (int i = 0; i < Count; i++)
            {
                byte f = Flags[i]; if ((f & FDeleted) != 0) continue;
                if ((f & FDir) != 0) dirs++; else files++;
                int p = Parent[i];
                if (p < 0) { if ((f & FRoot) == 0) return "an entry without a folder"; continue; }
                if (p >= i) return "a folder after its own contents";
                if ((Flags[p] & FDir) == 0) return "an entry inside a file";
                if ((Flags[p] & FDeleted) != 0) return "an entry inside a removed folder";
                if (NameOff[i] < 0 || NameOff[i] + NameLen[i] > PoolLen) return "a name outside the name pool";
            }
            if (files != Files || dirs != Dirs) return "the counts don't add up";
            if (Roots.Count == 0 && Count > 0) return "no drives";
            return null;
        }
        bool IsDriveName(int i) { return NameLen[i] == 2 && Fold[NameOff[i] + 1] == ':'; }
        // the attributes an entry was added with (for copying it into another index)
        public uint Attrs(int i)
        {
            uint a = 0; byte f = Flags[i];
            if ((f & FDir) != 0) a |= Native.AttrDirectory;
            if ((f & FHidden) != 0) a |= Native.AttrHidden;
            if ((f & FSystem) != 0) a |= Native.AttrSystem;
            if ((f & FReparse) != 0) a |= Native.AttrReparse;
            return a;
        }

        public bool IsLive(int i) { return i >= 0 && i < Count && (Flags[i] & FDeleted) == 0; }
        public bool IsDir(int i) { return (Flags[i] & FDir) != 0; }
        // character k of entry i's name (the original, upper case included)
        public char CharAt(int i, int k)
        {
            int off = NameOff[i];
            if ((Flags[i] & FWide) != 0) { string w; if (Wide.TryGetValue(off, out w) && k < w.Length) return w[k]; }
            int p = off + k; char c = (char)Fold[p];
            return (Upper[p >> 3] & (1 << (p & 7))) != 0 ? char.ToUpperInvariant(c) : c;
        }
        public string Name(int i)
        {
            int off = NameOff[i], len = NameLen[i];
            if ((Flags[i] & FWide) != 0) { string w; if (Wide.TryGetValue(off, out w)) return w; }
            var buf = new char[len]; Decode(off, len, buf, 0);
            return new string(buf);
        }
        void Decode(int off, int len, char[] into, int at)
        {
            var f = Fold; var up = Upper;
            for (int k = 0; k < len; k++)
            {
                int p = off + k; char c = (char)f[p];
                into[at + k] = (up[p >> 3] & (1 << (p & 7))) != 0 ? char.ToUpperInvariant(c) : c;
            }
        }
        void AppendName(StringBuilder sb, int i)
        {
            if ((Flags[i] & FWide) != 0) { sb.Append(Name(i)); return; }
            int off = NameOff[i], len = NameLen[i];
            for (int k = 0; k < len; k++) { int p = off + k; char c = (char)Fold[p]; sb.Append((Upper[p >> 3] & (1 << (p & 7))) != 0 ? char.ToUpperInvariant(c) : c); }
        }
        public string FullPath(int i)
        {
            if ((Flags[i] & FRoot) != 0) { var r = Name(i); return r.Length == 2 && r[1] == ':' ? r + "\\" : r; }
            var parts = new List<int>(); int x = i;
            while (x >= 0) { parts.Add(x); x = Parent[x]; }
            var sb = new StringBuilder(128);
            for (int k = parts.Count - 1; k >= 0; k--) { if (sb.Length > 0) sb.Append('\\'); AppendName(sb, parts[k]); }
            return sb.ToString();
        }
        // the folder a result is in ("C:\Users\me\Documents"), or "" for a root
        public string FolderOf(int i) { var p = Parent[i]; return p < 0 ? "" : FullPath(p); }

        bool NameIs(int i, string name)
        {
            if (NameLen[i] != name.Length) return false;
            int o = NameOff[i]; bool exact = false;
            for (int k = 0; k < name.Length; k++)
            {
                byte b = FoldMap[name[k]];
                if (Fold[o + k] != b) return false;
                if (b >= 128) exact = true;
            }
            if (!exact) return true;
            for (int k = 0; k < name.Length; k++) if (char.ToUpperInvariant(CharAt(i, k)) != char.ToUpperInvariant(name[k])) return false;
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
        // the root entry whose name is exactly this path, or -1
        public int RootNamed(string path)
        {
            path = path.TrimEnd('\\');
            foreach (var r in Roots) if ((Flags[r] & FDeleted) == 0 && string.Equals(Name(r), path, StringComparison.OrdinalIgnoreCase)) return r;
            return -1;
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
            if (!IsDir(i) && Size[i] != 0 && Parent[i] >= 0) AddUp(Parent[i], -Size[i]);   // (a folder's own total went with its children)
            Flags[i] |= FDeleted; Deleted++; if (IsDir(i)) Dirs--; else Files--;
            if ((Flags[i] & FRoot) != 0) Roots.Remove(i);
            if (IsDir(i)) DirVersion++;
            Version++;
        }
        public void RemoveChildren(int i)
        {
            if (IsDir(i) && Size[i] != 0) AddUp(i, -Size[i]);   // 1.5: what was under it comes off it and every folder above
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
            int len = Math.Min(name.Length, 65535), off;
            bool wide = PutName(name, len, out off);
            NameOff[i] = off; NameLen[i] = (ushort)len;
            Flags[i] = (byte)(wide ? Flags[i] | FWide : Flags[i] & ~FWide);
            Version++; if (IsDir(i)) DirVersion++;
        }
        public void Update(int i, uint attrs, long size, int minutes)
        {
            if (!IsDir(i)) { long was = Size[i]; Size[i] = size; if (size != was && Parent[i] >= 0) AddUp(Parent[i], size - was); }
            MTime[i] = minutes;
            byte f = (byte)(Flags[i] & ~(FHidden | FSystem));
            if ((attrs & Native.AttrHidden) != 0) f |= FHidden;
            if ((attrs & Native.AttrSystem) != 0) f |= FSystem;
            Flags[i] = f; Version++;
        }
        // replaces everything under `id` with what's under `srcId` in another index (a refresh walked on the side, so search never
        // sees a half-listed folder). Caller holds this index's write lock; nobody else uses src.
        public void Graft(int id, FileIndex src, int srcId)
        {
            RemoveChildren(id);
            var map = new Dictionary<int, int> { { srcId, id } };
            for (int j = srcId + 1; j < src.Count; j++)
            {
                if ((src.Flags[j] & FDeleted) != 0) continue;
                int mp; if (!map.TryGetValue(src.Parent[j], out mp)) continue;
                map[j] = Add(mp, src.Name(j), src.Attrs(j), src.Size[j], src.MTime[j]);
            }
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
                int off = NameOff[i], len = NameLen[i], to = nx.PoolLen;
                Array.Copy(Fold, off, nx.Fold, to, len);
                for (int k = 0; k < len; k++) { int a = off + k, b = to + k; if ((Upper[a >> 3] & (1 << (a & 7))) != 0) nx.Upper[b >> 3] |= (byte)(1 << (b & 7)); }
                if ((Flags[i] & FWide) != 0) { string w; if (Wide.TryGetValue(off, out w)) nx.Wide[to] = w; }
                nx.NameOff[j] = to; nx.NameLen[j] = NameLen[i]; nx.PoolLen += len;
                nx.Flags[j] = Flags[i]; nx.Depth[j] = Depth[i]; nx.Size[j] = Size[i]; nx.MTime[j] = MTime[i];
            }
            nx.Count = n;
            Parent = nx.Parent; NameOff = nx.NameOff; NameLen = nx.NameLen; Flags = nx.Flags; Depth = nx.Depth; Size = nx.Size; MTime = nx.MTime;
            Fold = nx.Fold; Upper = nx.Upper; PoolLen = nx.PoolLen; FirstChild = nx.FirstChild; NextSibling = nx.NextSibling; Count = n; Deleted = 0;
            Wide.Clear(); foreach (var kv in nx.Wide) Wide[kv.Key] = kv.Value;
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
            if (Fold.Length > pl + pl / 16) { Array.Resize(ref Fold, pl); Array.Resize(ref Upper, (pl >> 3) + 1); }
        }

        public List<string> RootPaths() { var l = new List<string>(); foreach (var r in Roots) l.Add(Name(r)); return l; }
        // what the arrays take (wide names' own strings counted roughly: object header + 2 bytes a character + the dictionary slot)
        public long MemoryBytes
        {
            get
            {
                long c = Parent.Length, wide = 0;
                foreach (var kv in Wide) wide += 24 + 20 + 2L * kv.Value.Length;
                return c * (4 * 5 + 2 + 1 + 1 + 8) + Fold.Length + Upper.Length + wide;
            }
        }

        // ================================================================ index.bin
        // "HFIX" v1 | built (UTC ticks) | build seconds | roots | n | parent[] flags[] size[] mtime[] namelen[] | pool chars | pool[] (UTF-16)
        // Unchanged in 1.1 (Hallow Files reads it): FWide is a memory detail and never written; names are still written as UTF-16.
        public const int Magic = 0x58494648, FormatVersion = 1;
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
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) bytes[j] = (byte)(Flags[i] & ~FWide); }
                WriteArr(w, bytes, n);
                for (int i = 0; i < Count; i++) { int j = map[i]; if (j >= 0) longs[j] = (Flags[i] & FDir) != 0 ? 0 : Size[i]; }   // folders: 0, as before 1.5 (summed again on load)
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
                    int len = NameLen[i];
                    if (fill + len > chars.Length) { WriteArr(w, chars, fill * 2); fill = 0; }
                    string wd;
                    if ((Flags[i] & FWide) != 0 && Wide.TryGetValue(NameOff[i], out wd)) wd.CopyTo(0, chars, fill, len);
                    else Decode(NameOff[i], len, chars, fill);
                    fill += len;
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
                    int off = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int p = ix.Parent[i];
                        if (p >= i || p < -1) return null;   // parents come first - anything else is damage
                        ix.Flags[i] &= unchecked((byte)~FWide);
                        ix.NameOff[i] = off; off += ix.NameLen[i];
                        ix.Depth[i] = p < 0 ? (byte)0 : (byte)Math.Min(255, ix.Depth[p] + 1);
                    }
                    if (off != pool) return null;
                    ix.Fold = new byte[pool + 65536]; ix.Upper = new byte[((pool + 65536) >> 3) + 1];
                    // the names, a chunk at a time (a name is at most 65535 characters, so it always fits after the carry-over)
                    var chunk = new char[1 << 20]; var raw = new char[1 << 20]; int have = 0, at = 0; long left = pool;
                    var fm = FoldMap; var fo = ix.Fold; var up = ix.Upper;
                    for (int i = 0; i < n; i++)
                    {
                        int len = ix.NameLen[i];
                        if (at + len > have)
                        {
                            int keep = have - at; Array.Copy(chunk, at, chunk, 0, keep); have = keep; at = 0;
                            int want = (int)Math.Min(chunk.Length - have, left);
                            if (want > 0) { ReadArr(r, raw, want * 2); Array.Copy(raw, 0, chunk, have, want); have += want; left -= want; }
                            if (at + len > have) return null;
                        }
                        int o = ix.NameOff[i]; bool wide = false;
                        for (int k = 0; k < len; k++)
                        {
                            char c = chunk[at + k]; fo[o + k] = fm[c];
                            if (c >= 256 || !Narrow[c]) wide = true;
                            else if (IsUp[c]) { int q = o + k; up[q >> 3] |= (byte)(1 << (q & 7)); }
                        }
                        if (wide) { ix.Flags[i] |= FWide; ix.Wide[o] = new string(chunk, at, len); }
                        at += len;
                    }
                    if (left != 0) return null;
                    if (r.ReadInt32() != Magic) return null;
                    ix.PoolLen = (int)pool; ix.Count = n; ix.BuiltUtc = built; ix.BuildSeconds = secs;
                    ix.Relink();
                    ix.SumFolderSizes();   // 1.5
                    return ix;
                }
            }
            catch { return null; }
        }
    }
}
