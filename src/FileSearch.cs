// Hallow Find - searching the file index. One pass over the folded names, split across the CPU cores (Parallel.For over blocks
// of 32k entries), every word checked as a substring, the filters checked on the arrays, and the best results kept in a small
// heap per block. While you type, a query that only adds letters to the last one re-checks just the last one's matches.
// Ranking (higher first): exact name, name starts with the first word, words at word starts, folders a little up, recently
// modified up, deep paths and "noisy" places (AppData, node_modules, .git, Windows ...) down, shorter names first.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HallowFind
{
    public class FileHit
    {
        public int Id; public int Score; public string Name, Folder; public bool IsDir; public long Size; public int MTime;
        public string FullPath { get { return string.IsNullOrEmpty(Folder) ? Name : Folder.TrimEnd('\\') + "\\" + Name; } }
    }
    public class FileHits
    {
        public int Total; public List<FileHit> Top = new List<FileHit>(); public double Ms; public bool Refined;
    }

    // the last query's full match list, for refining while typing
    public class SearchCache
    {
        public FileIndex Index; public int Version; public string FilterKey; public List<string> Terms; public int[] Matches, Spare; public int Count;
        public bool CanRefine(FileIndex ix, FileQuery q)
        {
            if (Matches == null || Index != ix || Version != ix.Version || FilterKey != q.FilterKey || Terms == null) return false;
            if (Terms.Count == 0 || q.Terms.Count < Terms.Count) return false;
            for (int k = 0; k < Terms.Count; k++) if (q.Terms[k].IndexOf(Terms[k], StringComparison.Ordinal) < 0) return false;
            return true;
        }
    }

    public static class FileSearch
    {
        const int Block = 32768;

        sealed class Term { public byte[] F; public string Text; public bool Ascii; }
        static Term MakeTerm(string t) { bool a; var f = FileIndex.FoldText(t, out a); return new Term { F = f, Text = t, Ascii = a }; }

        // first position of t in the name of entry i (folded bytes, then checked exactly for non-ASCII), or -1
        static int Pos(FileIndex ix, int i, Term t)
        {
            int off = ix.NameOff[i], len = ix.NameLen[i]; var f = ix.Fold; var tb = t.F; int m = tb.Length;
            if (m == 0) return 0; if (m > len) return -1;
            byte first = tb[0]; int end = off + len - m;
            for (int p = off; p <= end; p++)
            {
                if (f[p] != first) continue;
                int k = 1; while (k < m && f[p + k] == tb[k]) k++;
                if (k < m) continue;
                if (!t.Ascii && !Exact(ix.Pool, p, t.Text)) continue;
                return p - off;
            }
            return -1;
        }
        static bool Exact(char[] pool, int p, string t)
        {
            for (int k = 0; k < t.Length; k++) if (char.ToLowerInvariant(pool[p + k]) != t[k]) return false;
            return true;
        }
        static bool Boundary(FileIndex ix, int i, int pos)
        {
            if (pos <= 0) return true;
            char c = ix.Pool[ix.NameOff[i] + pos - 1], d = ix.Pool[ix.NameOff[i] + pos];
            return c == ' ' || c == '.' || c == '_' || c == '-' || c == '(' || c == '[' || c == '+' || c == ',' || (char.IsLower(c) && char.IsUpper(d)) || (char.IsLetter(c) != char.IsLetter(d));
        }
        // the name's extension is one of these (folded bytes, no allocation)
        static bool ExtIs(FileIndex ix, int i, byte[][] exts)
        {
            int off = ix.NameOff[i], len = ix.NameLen[i]; var f = ix.Fold;
            for (int p = off + len - 1; p > off && p >= off + len - 12; p--)
            {
                if (ix.Pool[p] != '.') continue;
                int el = off + len - p - 1;
                foreach (var e in exts)
                {
                    if (e.Length != el) continue;
                    int k = 0; while (k < el && f[p + 1 + k] == e[k]) k++;
                    if (k == el) return true;
                }
                return false;
            }
            return false;
        }

        // lower-case full paths of folders, built once per index version (only for path: / folder:<text> queries)
        sealed class DirPaths { public FileIndex Ix; public int Version; public string[] P; }
        static DirPaths dirCache;
        static string[] FolderPaths(FileIndex ix)
        {
            var c = dirCache;
            if (c != null && c.Ix == ix && c.Version == ix.DirVersion) return c.P;   // files coming and going don't change folder paths
            var p = new string[ix.Count];
            for (int i = 0; i < ix.Count; i++)
            {
                if ((ix.Flags[i] & FileIndex.FDir) == 0 || (ix.Flags[i] & FileIndex.FDeleted) != 0) continue;
                var name = ix.Name(i).ToLowerInvariant(); int par = ix.Parent[i];
                p[i] = par < 0 || p[par] == null ? name : p[par] + "\\" + name;
            }
            dirCache = new DirPaths { Ix = ix, Version = ix.DirVersion, P = p };
            return p;
        }

        struct Cand { public int Id, Score; }

        public static FileHits Run(FileIndex ix, FileQuery q, int max, int nowMinutes, SearchCache cache)
        {
            var sw = Stopwatch.StartNew(); var res = new FileHits();
            if (ix == null || q == null || q.IsEmpty) return res;
            ix.Lock.EnterReadLock();
            try
            {
                var terms = q.Terms.Select(MakeTerm).ToArray();
                var nots = q.NotTerms.Select(MakeTerm).ToArray();
                var pathTerms = q.PathTerms.Select(MakeTerm).ToArray();
                string[] dirs = (q.PathTerms.Count > 0 || q.InTerms.Count > 0) ? FolderPaths(ix) : null;
                // per folder: does its path contain each path / in term
                bool[][] dirHas = null;
                var allTerms = q.PathTerms.Concat(q.InTerms).ToList();
                byte[][] exts = q.Exts == null ? null : q.Exts.Select(e => { bool a; return FileIndex.FoldText(e, out a); }).ToArray();
                // a path term can span "folder\name": the folder's path ends with the part before the last backslash and the name starts with the rest
                bool[][] endsHead = new bool[q.PathTerms.Count][]; var tails = new Term[q.PathTerms.Count];
                if (dirs != null)
                {
                    dirHas = new bool[allTerms.Count][];
                    for (int k = 0; k < allTerms.Count; k++)
                    {
                        var has = new bool[ix.Count]; var t = allTerms[k];
                        int cut = k < q.PathTerms.Count ? t.LastIndexOf((char)92) : -1; var head = cut >= 0 ? t.Substring(0, cut) : null; bool[] ends = cut >= 0 ? new bool[ix.Count] : null;
                        if (cut >= 0) { endsHead[k] = ends; tails[k] = MakeTerm(t.Substring(cut + 1)); }
                        Parallel.For(0, (ix.Count + Block - 1) / Block, b => { int e = Math.Min(dirs.Length, (b + 1) * Block); for (int i = b * Block; i < e; i++) { var s = dirs[i]; if (s == null) continue; if (s.IndexOf(t, StringComparison.Ordinal) >= 0) has[i] = true; if (ends != null && s.EndsWith(head, StringComparison.Ordinal)) ends[i] = true; } });
                        dirHas[k] = has;
                    }
                }
                int nPath = q.PathTerms.Count;
                bool refine = cache != null && cache.CanRefine(ix, q);
                int[] cands = refine ? cache.Matches : null;
                int total = refine ? cache.Count : ix.Count;
                int blocks = Math.Max(1, (total + Block - 1) / Block);
                // matches go straight into one reused buffer (each block owns its own stretch of it) - no per-search garbage
                var dest = Buffer(cache, cands, total);
                var counts = new int[blocks]; var heaps = new List<Cand>[blocks];
                Parallel.For(0, blocks, b =>
                {
                    var heap = new List<Cand>(max + 1); int n = 0;
                    int start = b * Block, end = Math.Min(total, start + Block);
                    var posBuf = new int[terms.Length];
                    for (int k = start; k < end; k++)
                    {
                        int i = refine ? cands[k] : k;
                        byte fl = ix.Flags[i];
                        if ((fl & FileIndex.FDeleted) != 0) continue;
                        bool dir = (fl & FileIndex.FDir) != 0;
                        if (q.FoldersOnly && !dir) continue;
                        if (q.FilesOnly && dir) continue;
                        if ((fl & FileIndex.FRoot) != 0 && terms.Length == 0) continue;
                        if (q.MinSize >= 0 && (dir || ix.Size[i] < q.MinSize)) continue;
                        if (q.MaxSize >= 0 && (dir || ix.Size[i] > q.MaxSize)) continue;
                        if (q.MinTime >= 0 && ix.MTime[i] < q.MinTime) continue;
                        if (q.MaxTime >= 0 && ix.MTime[i] > q.MaxTime) continue;
                        if (exts != null && (dir || !ExtIs(ix, i, exts))) continue;
                        bool ok = true;
                        for (int t = 0; t < terms.Length && ok; t++) { posBuf[t] = Pos(ix, i, terms[t]); if (posBuf[t] < 0) ok = false; }
                        if (!ok) continue;
                        for (int t = 0; t < nots.Length && ok; t++) if (Pos(ix, i, nots[t]) >= 0) ok = false;
                        if (!ok) continue;
                        int par = ix.Parent[i];
                        for (int t = 0; t < allTerms.Count && ok; t++)
                        {
                            var has = dirHas[t];
                            if (t < nPath)
                            {
                                // path term: the folder's path has it, or the name has it, or it spans "folder\name"
                                if (dir ? has[i] : (par >= 0 && has[par])) continue;
                                if (Pos(ix, i, pathTerms[t]) >= 0) continue;
                                if (!dir && par >= 0 && endsHead[t] != null && endsHead[t][par] && Pos(ix, i, tails[t]) == 0) continue;
                                ok = false;
                            }
                            else if (par < 0 || !has[par]) ok = false;   // folder:<text> / in:<text>: inside a folder whose path has it
                        }
                        if (!ok) continue;
                        dest[start + n++] = i;
                        int sc = Score(ix, i, terms, posBuf, nowMinutes);
                        Push(heap, new Cand { Id = i, Score = sc }, max);
                    }
                    counts[b] = n; heaps[b] = heap;
                });
                int count = 0;
                for (int b = 0; b < blocks; b++) { if (counts[b] > 0 && b * Block != count) Array.Copy(dest, b * Block, dest, count, counts[b]); count += counts[b]; }
                if (cache != null && terms.Length > 0)
                {
                    if (cache.Matches != null && cache.Matches != dest) cache.Spare = cache.Matches;
                    cache.Index = ix; cache.Version = ix.Version; cache.FilterKey = q.FilterKey; cache.Terms = q.Terms.ToList(); cache.Matches = dest; cache.Count = count;
                }
                var best = heaps.SelectMany(h => h).OrderByDescending(c => c.Score).ThenBy(c => ix.NameLen[c.Id]).ThenBy(c => c.Id).Take(max).ToList();
                res.Total = count; res.Refined = refine;
                foreach (var c in best)
                    res.Top.Add(new FileHit { Id = c.Id, Score = c.Score, Name = ix.Name(c.Id), Folder = ix.FolderOf(c.Id), IsDir = ix.IsDir(c.Id), Size = ix.Size[c.Id], MTime = ix.MTime[c.Id] });
            }
            finally { ix.Lock.ExitReadLock(); }
            res.Ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        // a match buffer at least `need` long that isn't the one being read (the cache keeps two and swaps them while you type)
        [ThreadStatic] static int[] loose;
        static int[] Buffer(SearchCache cache, int[] reading, int need)
        {
            need = Math.Max(need, 16);
            if (cache == null) { if (loose == null || loose.Length < need) loose = new int[need + need / 8]; return loose; }
            var b = cache.Spare;
            if (b == null || b == reading || b.Length < need) { b = new int[need + need / 8]; }
            cache.Spare = null;
            return b;
        }

        // min-heap on score, kept at `max` items
        static void Push(List<Cand> h, Cand c, int max)
        {
            if (h.Count >= max) { if (Better(h[0], c) || max == 0) return; h[0] = c; Down(h, 0); return; }
            h.Add(c); int i = h.Count - 1;
            while (i > 0) { int p = (i - 1) / 2; if (!Better(h[p], h[i])) break; var t = h[p]; h[p] = h[i]; h[i] = t; i = p; }
        }
        // a ranks at least as high as b
        static bool Better(Cand a, Cand b) { return a.Score > b.Score || (a.Score == b.Score && a.Id < b.Id); }
        static void Down(List<Cand> h, int i)
        {
            for (; ; )
            {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < h.Count && Better(h[m], h[l])) m = l;
                if (r < h.Count && Better(h[m], h[r])) m = r;
                if (m == i) return;
                var t = h[m]; h[m] = h[i]; h[i] = t; i = m;
            }
        }

        static int Score(FileIndex ix, int i, Term[] terms, int[] pos, int now)
        {
            int len = ix.NameLen[i]; int s = 0; byte fl = ix.Flags[i];
            if (terms.Length > 0)
            {
                int tl = 0; foreach (var t in terms) tl += t.F.Length;
                int p0 = pos[0];
                if (terms.Length == 1 && len == terms[0].F.Length) s += 1000;
                else if (terms.Length == 1 && p0 == 0 && StemLen(ix, i) == terms[0].F.Length) s += 850;
                if (p0 == 0) s += 400; else if (Boundary(ix, i, p0)) s += 150;
                for (int k = 1; k < terms.Length; k++) if (Boundary(ix, i, pos[k])) s += 100;
                s -= Math.Min(60, len - tl);
            }
            if ((fl & FileIndex.FDir) != 0) s += 40;
            if ((fl & FileIndex.FNoisy) != 0) s -= 150;
            if ((fl & (FileIndex.FHidden | FileIndex.FSystem)) != 0) s -= 60;
            int age = now - ix.MTime[i];
            if (age >= 0)
            {
                if (age < 1440) s += 180; else if (age < 7 * 1440) s += 110; else if (age < 30 * 1440) s += 60; else if (age < 365 * 1440) s += 20;
            }
            s -= 6 * Math.Min(20, (int)ix.Depth[i]);
            return s;
        }
        // name length without its extension
        static int StemLen(FileIndex ix, int i)
        {
            int off = ix.NameOff[i], len = ix.NameLen[i];
            for (int p = off + len - 1; p > off; p--) if (ix.Pool[p] == '.') return p - off;
            return len;
        }
    }
}
