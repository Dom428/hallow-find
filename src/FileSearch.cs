// Hallow Find - searching the file index. One pass over the folded names, split across the CPU cores (Parallel.For over blocks
// of 32k entries), every word checked as a substring, the filters checked on the arrays, and the best results kept in a small
// heap per block. While you type, a query that only adds letters to the last one re-checks just the last one's matches.
// Ranking (higher first): exact name, name starts with the first word, words at word starts, folders a little up, recently
// modified up, deep paths and "noisy" places (AppData, node_modules, .git, Windows ...) down, shorter names first.
// path: / in: walk the folder tree once with a KMP matcher over the folded names (parents come before children, so one pass
// carries each folder's match state down to its subfolders) - no folder-path strings are built. --in <folder> (a scope) keeps
// only what's under one folder: also one pass from that folder's slot on. regex: runs .NET's Regex on the names with a
// per-name timeout and a time budget for the whole search, so a runaway pattern can't freeze the search bar.
// 1.5: ? / * inside a word (rep*rt, img_20??) are matched piece by piece on the same folded bytes - no name strings are built;
// size: on folders uses their summed size; files you opened recently get a few extra points.
// 1.6: regex: first checks the plain text every match must contain (RegexLiterals) on the folded bytes; only names that have it
// get a string built and the regex run.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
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
        public bool ScopeMissing;      // the --in folder isn't in the index
        public bool RegexStopped;      // regex: hit its time limit - the results are partial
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
        public static int RegexBudgetMs = 2000;                                       // the whole regex search
        public static TimeSpan RegexMatchTimeout = TimeSpan.FromMilliseconds(250);    // one name
        public const string RegexStoppedNote = "regex: took too long and was stopped - the results are partial (try a simpler pattern or add a filter)";

        // a word to find. 1.5: a word with ? / * in it is split at the *s into pieces (Segs) that must come in order; in a piece the
        // folded '?' byte matches any one character (no file name can hold a ? or a *, so it can't stand for itself)
        sealed class Term { public byte[] F; public string Text; public bool Ascii; public byte[][] Segs; public string[] SegText; }
        const byte AnyByte = (byte)'?';
        static Term MakeTerm(string t)
        {
            bool a; var f = FileIndex.FoldText(t, out a); var term = new Term { F = f, Text = t, Ascii = a };
            if (FileQuery.IsWild(t))
            {
                var parts = t.Split(new[] { '*' }, StringSplitOptions.RemoveEmptyEntries);
                term.SegText = parts; term.Segs = new byte[parts.Length][];
                for (int k = 0; k < parts.Length; k++) { bool x; term.Segs[k] = FileIndex.FoldText(parts[k], out x); }
            }
            return term;
        }

        // path terms stay plain text (the folder pass matches them literally)
        static Term Literal(string t) { bool a; var f = FileIndex.FoldText(t, out a); return new Term { F = f, Text = t, Ascii = a }; }
        static int Pos(FileIndex ix, int i, Term t) { int end; return PosEnd(ix, i, t, out end); }
        // first position of t in the name of entry i (folded bytes, then checked exactly for non-ASCII), or -1; `end` = just after the match
        static int PosEnd(FileIndex ix, int i, Term t, out int end)
        {
            if (t.Segs != null) return WildPos(ix, i, t, out end);
            end = -1;
            int off = ix.NameOff[i], len = ix.NameLen[i]; var f = ix.Fold; var tb = t.F; int m = tb.Length;
            if (m == 0) { end = 0; return 0; }
            if (m > len) return -1;
            byte first = tb[0]; int last = off + len - m;
            for (int p = off; p <= last; p++)
            {
                if (f[p] != first) continue;
                int k = 1; while (k < m && f[p + k] == tb[k]) k++;
                if (k < m) continue;
                if (!t.Ascii && !Exact(ix, i, p - off, t.Text)) continue;
                end = p - off + m;
                return p - off;
            }
            return -1;
        }
        // 1.5: the pieces of a wildcard word, each found leftmost after the one before (that is always enough: an earlier piece ending
        // sooner only leaves more room for the rest). Straight on the folded bytes - no strings are made.
        static int WildPos(FileIndex ix, int i, Term t, out int end)
        {
            end = -1;
            int off = ix.NameOff[i], len = ix.NameLen[i], stop = off + len, at = off, start = -1; var f = ix.Fold;
            var segs = t.Segs;
            for (int s = 0; s < segs.Length; s++)
            {
                var sb = segs[s]; int m = sb.Length, last = stop - m, found = -1;
                byte first = sb[0]; bool anyFirst = first == AnyByte;
                for (int p = at; p <= last; p++)
                {
                    if (!anyFirst && f[p] != first) continue;
                    int k = 1; while (k < m && (sb[k] == AnyByte || f[p + k] == sb[k])) k++;
                    if (k < m) continue;
                    if (!t.Ascii && !ExactSeg(ix, i, p - off, t.SegText[s])) continue;
                    found = p; break;
                }
                if (found < 0) return -1;
                if (start < 0) start = found - off;
                at = found + m;
            }
            end = at - off;
            return start;
        }
        static bool ExactSeg(FileIndex ix, int i, int at, string seg)
        {
            for (int k = 0; k < seg.Length; k++) if (seg[k] != '?' && char.ToLowerInvariant(ix.CharAt(i, at + k)) != seg[k]) return false;
            return true;
        }
        static bool Exact(FileIndex ix, int i, int at, string t)
        {
            for (int k = 0; k < t.Length; k++) if (char.ToLowerInvariant(ix.CharAt(i, at + k)) != t[k]) return false;
            return true;
        }
        static bool Boundary(FileIndex ix, int i, int pos)
        {
            if (pos <= 0) return true;
            char c = ix.CharAt(i, pos - 1), d = ix.CharAt(i, pos);
            return c == ' ' || c == '.' || c == '_' || c == '-' || c == '(' || c == '[' || c == '+' || c == ',' || (char.IsLower(c) && char.IsUpper(d)) || (char.IsLetter(c) != char.IsLetter(d));
        }
        // the name's extension is one of these (folded bytes, no allocation)
        static bool ExtIs(FileIndex ix, int i, byte[][] exts)
        {
            int off = ix.NameOff[i], len = ix.NameLen[i]; var f = ix.Fold;
            for (int p = off + len - 1; p > off && p >= off + len - 12; p--)
            {
                if (f[p] != (byte)'.') continue;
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

        // ---------------------------------------------------------------- folders whose path contains / ends with a text
        // One pass in index order (parents first). The path of a folder is its parent's path + "\" + its name, so a KMP state per
        // folder carries a match that spans folder names down the tree. Results are kept for the last few texts per folder version.
        sealed class DirMatch { public FileIndex Ix; public int DirVersion; public string Key; public bool[] Has; }
        static readonly List<DirMatch> dirMatches = new List<DirMatch>();
        static readonly object dirGate = new object();
        public static int DirPassCount;   // tests: how many passes ran (cache hits don't count)

        // ends = true: "the folder's path ends with t"; otherwise "the folder's path contains t". t is lower case.
        static bool[] Folders(FileIndex ix, string t, bool ends)
        {
            var key = (ends ? "E|" : "C|") + t;
            lock (dirGate)
            {
                foreach (var d in dirMatches) if (d.Ix == ix && d.DirVersion == ix.DirVersion && d.Key == key && d.Has.Length >= ix.Count) return d.Has;
            }
            var has = FolderPass(ix, t, ends);
            lock (dirGate)
            {
                dirMatches.RemoveAll(d => d.Ix != ix || d.DirVersion != ix.DirVersion);
                dirMatches.Insert(0, new DirMatch { Ix = ix, DirVersion = ix.DirVersion, Key = key, Has = has });
                while (dirMatches.Count > 4) dirMatches.RemoveAt(dirMatches.Count - 1);
            }
            return has;
        }
        static bool[] FolderPass(FileIndex ix, string t, bool ends)
        {
            Interlocked.Increment(ref DirPassCount);
            int n = ix.Count; var has = new bool[n];
            bool ascii; var pat = FileIndex.FoldText(t, out ascii); int m = pat.Length;
            var flags = ix.Flags; var par = ix.Parent; var fold = ix.Fold; var off = ix.NameOff; var lens = ix.NameLen;
            if (m == 0) { for (int i = 0; i < n; i++) if ((flags[i] & FileIndex.FDir) != 0 && (flags[i] & FileIndex.FDeleted) == 0) has[i] = true; return has; }
            var fail = new int[m];
            for (int i = 1, k = 0; i < m; i++) { while (k > 0 && pat[i] != pat[k]) k = fail[k - 1]; if (pat[i] == pat[k]) k++; fail[i] = k; }
            var state = new int[n];   // KMP state at the end of each folder's path
            for (int i = 0; i < n; i++)
            {
                byte fl = flags[i];
                if ((fl & FileIndex.FDir) == 0 || (fl & FileIndex.FDeleted) != 0) continue;
                int p = par[i], q = 0; bool found = false, last = false, inherited = false;
                if (p >= 0)
                {
                    q = state[p]; inherited = !ends && has[p];
                    // the backslash between the parent's path and this name
                    byte b = (byte)'\\';
                    while (q > 0 && pat[q] != b) q = fail[q - 1];
                    if (pat[q] == b) q++;
                    if (q == m) { found = last = true; q = fail[q - 1]; }
                }
                int o = off[i], len = lens[i];
                for (int k = 0; k < len; k++)
                {
                    byte b = fold[o + k];
                    while (q > 0 && pat[q] != b) q = fail[q - 1];
                    if (pat[q] == b) q++;
                    if (q == m) { found = last = true; q = fail[q - 1]; } else last = false;
                }
                state[i] = q;
                bool hit = ends ? last : (inherited || found);
                // non-ASCII text: the folded bytes can collide - check the real path once where a match first appears
                if (hit && !ascii && !inherited)
                {
                    var path = ix.FullPath(i).ToLowerInvariant();
                    hit = ends ? path.EndsWith(t, StringComparison.Ordinal) : path.IndexOf(t, StringComparison.Ordinal) >= 0;
                }
                has[i] = hit;
            }
            return has;
        }

        // entries under the scope folder (the folder itself left out). Parents come first, so one pass from the folder's slot on.
        [ThreadStatic] static bool[] scopeBuf;
        static bool[] InScope(FileIndex ix, int scope)
        {
            int n = ix.Count;
            var s = scopeBuf; if (s == null || s.Length < n) s = scopeBuf = new bool[n + n / 8 + 1024]; else Array.Clear(s, 0, n);
            s[scope] = true; var par = ix.Parent; var fl = ix.Flags;
            for (int i = scope + 1; i < n; i++) { int p = par[i]; if (p >= scope && s[p] && (fl[i] & FileIndex.FDeleted) == 0) s[i] = true; }
            s[scope] = false;
            return s;
        }

        // ---------------------------------------------------------------- 1.6: regex: pre-filter
        // The plain-text runs every match of the pattern must contain ("report_\d+\.pdf" -> "report_", ".pdf"), lower case, ASCII only.
        // A name without all of them can't match, so it's dropped on the folded pool before a name string is built and the regex runs.
        // Careful on purpose: a top-level | (or an x option, which changes what spaces mean) gives none, groups and classes are
        // skipped, and a letter with ? * or {0,..} after it is left out. Empty = no pre-filter (the regex still decides every name).
        public static bool RegexPrefilter = true;   // tests: off to compare
        public static List<string> RegexLiterals(string p)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(p) || Regex.IsMatch(p, @"\(\?[imnsx-]*x")) return res;
            // a | outside any group or class: either side may match alone
            for (int i = 0; i < p.Length; i++)
            {
                char c = p[i];
                if (c == '\\') { i++; continue; }
                if (c == '[') { i = SkipClass(p, i); if (i < 0) return res; continue; }
                if (c == '(') { i = SkipGroup(p, i); if (i < 0) return res; continue; }
                if (c == '|' || c == ')') return res;
            }
            var cur = new System.Text.StringBuilder();
            Action flush = () => { if (cur.Length >= 2) res.Add(cur.ToString()); cur.Clear(); };
            for (int i = 0; i < p.Length; i++)
            {
                char c = p[i]; char lit = '\0';
                if (c == '\\')
                {
                    if (i + 1 >= p.Length) return new List<string>();
                    char n = p[++i];
                    if (char.IsLetterOrDigit(n) || n >= 128)
                    {
                        // \d \w \b \1 \x41 \u0041 \p{L} \k<name> ... : not plain text
                        flush();
                        if ((n == 'p' || n == 'P') && i + 1 < p.Length && p[i + 1] == '{') { int e = p.IndexOf('}', i); if (e < 0) return new List<string>(); i = e; }
                        else if (n == 'k' && i + 1 < p.Length && (p[i + 1] == '<' || p[i + 1] == '\'')) { int e = p.IndexOf(p[i + 1] == '<' ? '>' : '\'', i + 2); if (e < 0) return new List<string>(); i = e; }
                        else if (n == 'x') i += 2; else if (n == 'u') i += 4; else if (n == 'c') i += 1;
                        i = SkipQuantifier(p, i + 1) - 1;
                        continue;
                    }
                    lit = n;
                }
                else if (c == '[') { flush(); i = SkipClass(p, i); if (i < 0) return new List<string>(); i = SkipQuantifier(p, i + 1) - 1; continue; }
                else if (c == '(') { flush(); i = SkipGroup(p, i); if (i < 0) return new List<string>(); i = SkipQuantifier(p, i + 1) - 1; continue; }
                else if (c == '.' || c == '^' || c == '$' || c == '*' || c == '+' || c == '?' || c == '{' || c >= 128) { flush(); continue; }
                else lit = c;
                if (lit >= 128) { flush(); continue; }
                lit = char.ToLowerInvariant(lit);
                // what follows the letter: may it be missing, or repeat?
                int min, after = Quantifier(p, i + 1, out min);
                if (after == i + 1) { cur.Append(lit); continue; }
                if (min == 0) { flush(); i = after - 1; continue; }
                cur.Append(lit); flush(); cur.Append(lit);   // "ab+c": "ab" and then "bc"
                i = after - 1;
            }
            flush();
            return res.Distinct().ToList();
        }
        // the quantifier at i (? * + {n} {n,} {n,m}, and a lazy ? after it): where it ends (i = none) and its smallest count
        static int Quantifier(string p, int i, out int min)
        {
            min = 1; if (i >= p.Length) return i;
            char c = p[i]; int end;
            if (c == '?' || c == '*') { min = 0; end = i + 1; }
            else if (c == '+') { min = 1; end = i + 1; }
            else if (c == '{')
            {
                var m = Regex.Match(p.Substring(i), @"^\{(\d+)(,\d*)?\}");
                if (!m.Success) return i;   // a { that isn't a count is a plain {: the letter before it stays
                int n; if (!int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n)) n = 0;
                min = n; end = i + m.Length;
            }
            else return i;
            if (end < p.Length && p[end] == '?') end++;
            return end;
        }
        static int SkipQuantifier(string p, int i) { int min; return Quantifier(p, i, out min); }
        // index of the ] that closes the class opened at i (-1 = none); "[]a]" and "[^]a]" start with a plain ]
        static int SkipClass(string p, int i)
        {
            int k = i + 1; if (k < p.Length && p[k] == '^') k++; if (k < p.Length && p[k] == ']') k++;
            for (; k < p.Length; k++) { if (p[k] == '\\') { k++; continue; } if (p[k] == ']') return k; }
            return -1;
        }
        // index of the ) that closes the group opened at i (-1 = none)
        static int SkipGroup(string p, int i)
        {
            int depth = 0;
            for (int k = i; k < p.Length; k++)
            {
                char c = p[k];
                if (c == '\\') { k++; continue; }
                if (c == '[') { k = SkipClass(p, k); if (k < 0) return -1; continue; }
                if (c == '(') depth++;
                else if (c == ')') { depth--; if (depth == 0) return k; }
            }
            return -1;
        }

        struct Cand { public int Id, Score, Len; }

        public static FileHits Run(FileIndex ix, FileQuery q, int max, int nowMinutes, SearchCache cache)
        {
            var sw = Stopwatch.StartNew(); var res = new FileHits();
            if (ix == null || q == null || q.IsEmpty) return res;
            Regex rx = null;
            if (q.Regex != null) { try { rx = new Regex(q.Regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexMatchTimeout); } catch { return res; } }
            ix.Lock.EnterReadLock();
            try
            {
                var terms = q.Terms.Select(MakeTerm).ToArray();
                var nots = q.NotTerms.Select(MakeTerm).ToArray();
                var pathTerms = q.PathTerms.Select(Literal).ToArray();
                var rxLits = rx != null && RegexPrefilter ? RegexLiterals(q.Regex).Select(Literal).ToArray() : new Term[0];   // 1.6
                byte[][] exts = q.Exts == null ? null : q.Exts.Select(e => { bool a; return FileIndex.FoldText(e, out a); }).ToArray();
                // per folder: does its path contain each path / in term
                var allTerms = q.PathTerms.Concat(q.InTerms).ToList();
                var dirHas = new bool[allTerms.Count][];
                // a path term can span "folder\name": the folder's path ends with the part before the last backslash and the name starts with the rest
                var endsHead = new bool[q.PathTerms.Count][]; var tails = new Term[q.PathTerms.Count];
                for (int k = 0; k < allTerms.Count; k++)
                {
                    var t = allTerms[k];
                    dirHas[k] = Folders(ix, t, false);
                    int cut = k < q.PathTerms.Count ? t.LastIndexOf('\\') : -1;
                    if (cut >= 0) { endsHead[k] = Folders(ix, t.Substring(0, cut), true); tails[k] = Literal(t.Substring(cut + 1)); }
                }
                int nPath = q.PathTerms.Count;
                // --in <folder>
                bool[] scope = null; int scopeId = -1;
                if (q.Scope != null)
                {
                    scopeId = ix.Find(q.Scope);
                    if (scopeId < 0 || !ix.IsDir(scopeId)) { res.ScopeMissing = true; return res; }
                    scope = InScope(ix, scopeId);
                }
                // 1.5: files you opened recently rank a little higher (their paths looked up once, here)
                Dictionary<int, int> boost = null;
                if (q.Boost != null && q.Boost.Count > 0)
                {
                    boost = new Dictionary<int, int>();
                    foreach (var kv in q.Boost) { int bid = ix.Find(kv.Key); if (bid >= 0) boost[bid] = kv.Value; }
                    if (boost.Count == 0) boost = null;
                }
                bool refine = cache != null && cache.CanRefine(ix, q);
                int[] cands = refine ? cache.Matches : null;
                int total = refine ? cache.Count : ix.Count;
                int startAt = !refine && scopeId > 0 ? scopeId : 0;   // nothing before the scope folder can be inside it
                int blocks = Math.Max(1, (total + Block - 1) / Block);
                // matches go straight into one reused buffer (each block owns its own stretch of it) - no per-search garbage
                var dest = Buffer(cache, cands, total);
                var counts = new int[blocks]; var heaps = new List<Cand>[blocks];
                var regexClock = Stopwatch.StartNew(); int stop = 0;
                Parallel.For(0, blocks, b =>
                {
                    var heap = new List<Cand>(max + 1); int n = 0, rxCount = 0;
                    int start = Math.Max(b * Block, startAt), end = Math.Min(total, b * Block + Block);
                    var posBuf = new int[terms.Length]; var endBuf = new int[terms.Length];
                    for (int k = start; k < end; k++)
                    {
                        int i = refine ? cands[k] : k;
                        byte fl = ix.Flags[i];
                        if ((fl & FileIndex.FDeleted) != 0) continue;
                        if (scope != null && (i >= scope.Length || !scope[i])) continue;
                        bool dir = (fl & FileIndex.FDir) != 0;
                        if (q.FoldersOnly && !dir) continue;
                        if (q.FilesOnly && dir) continue;
                        if ((fl & FileIndex.FRoot) != 0 && terms.Length == 0) continue;
                        if (q.MinSize >= 0 && ix.Size[i] < q.MinSize) continue;   // 1.5: a folder is as big as everything in it (files only unless folder:)
                        if (q.MaxSize >= 0 && ix.Size[i] > q.MaxSize) continue;
                        if (q.MinTime >= 0 && ix.MTime[i] < q.MinTime) continue;
                        if (q.MaxTime >= 0 && ix.MTime[i] > q.MaxTime) continue;
                        if (exts != null && (dir || !ExtIs(ix, i, exts))) continue;
                        bool ok = true;
                        for (int t = 0; t < terms.Length && ok; t++) { posBuf[t] = PosEnd(ix, i, terms[t], out endBuf[t]); if (posBuf[t] < 0) ok = false; }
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
                                if (dir ? (i < has.Length && has[i]) : (par >= 0 && par < has.Length && has[par])) continue;
                                if (Pos(ix, i, pathTerms[t]) >= 0) continue;
                                if (!dir && par >= 0 && endsHead[t] != null && par < endsHead[t].Length && endsHead[t][par] && Pos(ix, i, tails[t]) == 0) continue;
                                ok = false;
                            }
                            else if (par < 0 || par >= has.Length || !has[par]) ok = false;   // folder:<text> / in:<text>: inside a folder whose path has it
                        }
                        if (!ok) continue;
                        if (rx != null)
                        {
                            if (stop != 0) break;
                            bool lits = true; for (int t = 0; t < rxLits.Length && lits; t++) if (Pos(ix, i, rxLits[t]) < 0) lits = false;   // 1.6: no name string for a name that can't match
                            if (!lits) continue;
                            if ((++rxCount & 63) == 0 && regexClock.ElapsedMilliseconds > RegexBudgetMs) { stop = 1; break; }
                            bool m;
                            try { m = rx.IsMatch(ix.Name(i)); }
                            catch (RegexMatchTimeoutException) { stop = 1; break; }
                            if (!m) continue;
                        }
                        dest[start + n++] = i;
                        int sc = Score(ix, i, terms, posBuf, endBuf, nowMinutes);
                        if (boost != null) { int bv; if (boost.TryGetValue(i, out bv)) sc += bv; }   // 1.5: files you opened lately
                        Push(heap, new Cand { Id = i, Score = sc, Len = ix.NameLen[i] }, max);
                    }
                    counts[b] = n; heaps[b] = heap;
                });
                res.RegexStopped = stop != 0;
                int count = 0;
                for (int b = 0; b < blocks; b++)
                {
                    int from = Math.Max(b * Block, startAt);
                    if (counts[b] > 0 && from != count) Array.Copy(dest, from, dest, count, counts[b]);
                    count += counts[b];
                }
                if (cache != null && terms.Length > 0 && !res.RegexStopped)
                {
                    if (cache.Matches != null && cache.Matches != dest) cache.Spare = cache.Matches;
                    cache.Index = ix; cache.Version = ix.Version; cache.FilterKey = q.FilterKey; cache.Terms = q.Terms.ToList(); cache.Matches = dest; cache.Count = count;
                }
                var best = heaps.Where(h => h != null).SelectMany(h => h).OrderByDescending(c => c.Score).ThenBy(c => ix.NameLen[c.Id]).ThenBy(c => c.Id).Take(max).ToList();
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
        // (the same order as the final sort - 1.5: shorter names first on a tie here too, so the blocks a search is split into can't change the top)
        static bool Better(Cand a, Cand b) { return a.Score > b.Score || (a.Score == b.Score && (a.Len < b.Len || (a.Len == b.Len && a.Id < b.Id))); }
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

        // pos / end: where each word's match starts and ends (1.5: a wildcard word's match can be any length, so its span is used)
        static int Score(FileIndex ix, int i, Term[] terms, int[] pos, int[] end, int now)
        {
            int len = ix.NameLen[i]; int s = 0; byte fl = ix.Flags[i];
            if (terms.Length > 0)
            {
                int tl = 0; for (int k = 0; k < terms.Length; k++) tl += end[k] - pos[k];
                int p0 = pos[0];
                if (terms.Length == 1 && p0 == 0 && end[0] == len) s += 1000;
                else if (terms.Length == 1 && p0 == 0 && StemLen(ix, i) == end[0]) s += 850;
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
            for (int p = off + len - 1; p > off; p--) if (ix.Fold[p] == (byte)'.') return p - off;
            return len;
        }
    }
}
