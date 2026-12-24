// Hallow Find 1.7 - what you type after "content:", and how it's checked against a file:
//   invoice 2025        every word, in any order (a word matches words that start with it, as before)
//   "total due"         exactly these words, next to each other and in this order (spaces, punctuation and line breaks between them
//                       don't matter; without the closing quote the last word may still be the start of one). "total" = the whole word
//   -draft  -"old copy" files with this whole word / these words together are left out
//   ext:  in:  path:  size:  modified: / dm: / date:  file:<name>  *.pdf    the same filters as for names (Query.cs), on the found files
// The index only knows which words a file has, not where. So for exact words it gives the candidates (files with all of them), and
// those files are read - newest first, a slice of time per search (Searcher.RunContent), never while you wait for the next letter.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowFind
{
    public class ContentPhrase
    {
        public string[] Words;       // lower case, in order
        public bool Open;            // the last word may be the start of a word (the closing quote isn't typed yet)
        public bool Indexed(int i) { var w = Words[i]; return w.Length <= ContentIndex.MaxLen && (w.Length >= ContentIndex.MinLen || (Open && i == Words.Length - 1)); }   // can the index say which files have it?
        public bool NeedsText { get { return Words.Length > 1 || !Indexed(0); } }                                                                                            // is that enough, or must the file be read?
    }

    public class ContentQuery
    {
        public readonly List<string> Words = new List<string>();                   // each the start of a word in the file
        public readonly List<ContentPhrase> Phrases = new List<ContentPhrase>(), Not = new List<ContentPhrase>();
        public FileQuery Filter;                                                    // null = none
        public readonly List<string> Problems = new List<string>();
        public bool HasWords { get { return Words.Count > 0 || Phrases.Count > 0; } }
        public string Key = "";                                                      // the text it came from
        // the words to show in bold / look for in a file's name
        public List<string> Shown { get { return Words.Concat(Phrases.SelectMany(p => p.Words)).Distinct().ToList(); } }

        static readonly HashSet<string> FilterKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ext", "in", "path", "size", "modified", "dm", "date", "folder", "folders", "dir", "file", "files" };
        public static bool IsWordChar(char c) { return c < 128 ? (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '_' : char.IsLetterOrDigit(c); }
        static char Low(char c) { return c < 128 ? (c >= 'A' && c <= 'Z' ? (char)(c | 32) : c) : char.ToLowerInvariant(c); }
        static bool Quote(char c) { return c == '"' || c == '\u201C' || c == '\u201D' || c == '\u201E'; }

        public static ContentQuery Of(IEnumerable<string> words) { var q = new ContentQuery(); q.Words.AddRange(words.Where(w => !string.IsNullOrEmpty(w)).Distinct()); q.Key = string.Join(" ", q.Words); return q; }
        public static ContentQuery Parse(string text, DateTime nowLocal)
        {
            var q = new ContentQuery { Key = (text ?? "").Trim() }; var t = text ?? ""; var filters = new List<string>(); int i = 0;
            while (i < t.Length)
            {
                if (char.IsWhiteSpace(t[i])) { i++; continue; }
                bool not = t[i] == '-' && i + 1 < t.Length && (Quote(t[i + 1]) || IsWordChar(t[i + 1])); if (not) i++;
                if (Quote(t[i])) { i = q.Quoted(t, i, not); continue; }
                int s = i; while (i < t.Length && !char.IsWhiteSpace(t[i]) && !Quote(t[i])) i++;
                var word = t.Substring(s, i - s); int colon = word.IndexOf(':'); var key = colon > 0 ? word.Substring(0, colon) : null;
                if (!not && key != null && FilterKeys.Contains(key))
                {
                    // in:"my documents" - the quoted part belongs to the filter
                    var val = word.Substring(colon + 1);
                    while (i < t.Length && Quote(t[i])) { int e = i + 1; while (e < t.Length && !Quote(t[e])) e++; val += t.Substring(i + 1, e - i - 1); i = Math.Min(t.Length, e + 1); while (i < t.Length && !char.IsWhiteSpace(t[i]) && !Quote(t[i])) val += t[i++]; }
                    key = key.ToLowerInvariant();
                    if (val.Trim().Length > 0) { filters.Add(key + ":\"" + val + "\""); continue; }
                    if (key == "file" || key == "files") continue;           // (everything found here is a file)
                    if (key.StartsWith("folder") || key == "dir") { q.Problems.Add(key + ": - inside files only finds files"); continue; }
                    if (i >= t.Length) continue;                             // still being typed
                }
                else if (!not && word.StartsWith("*.") && word.Length > 2 && word.IndexOfAny(new[] { '*', '?', '\\' }, 2) < 0) { filters.Add("ext:" + word.Substring(2)); continue; }
                var ws = ContentIndex.QueryWords(word);
                if (!not) { foreach (var w in ws) if (!q.Words.Contains(w)) q.Words.Add(w); }
                else if (ws.Count > 0) q.Not.Add(new ContentPhrase { Words = Split(word) });
            }
            if (filters.Count > 0) { q.Filter = FileQuery.Parse(string.Join(" ", filters), nowLocal); q.Problems.AddRange(q.Filter.Problems); }
            return q;
        }
        int Quoted(string t, int i, bool not)
        {
            int e = i + 1; while (e < t.Length && !Quote(t[e])) e++;
            var inside = t.Substring(i + 1, e - i - 1); var ws = Split(inside); bool closed = e < t.Length;
            if (ws.Length > 0) (not ? Not : Phrases).Add(new ContentPhrase { Words = ws, Open = !closed && !not && IsWordChar(inside[inside.Length - 1]) });
            else if (closed) Problems.Add("\"" + inside + "\" - there's no word in it");
            return Math.Min(t.Length, e + 1);
        }
        static string[] Split(string s)
        {
            var l = new List<string>(); var sb = new StringBuilder();
            foreach (var ch in s + " ") if (IsWordChar(ch)) sb.Append(Low(ch)); else if (sb.Length > 0) { l.Add(sb.ToString()); sb.Clear(); }
            return l.ToArray();
        }

        // ---- the filters, from what the index knows about the file (nothing is read)
        public bool Passes(ContentFile f)
        {
            var q = Filter; if (q == null) return true;
            if (q.MinSize >= 0 && f.Size < q.MinSize || q.MaxSize >= 0 && f.Size > q.MaxSize) return false;
            if (q.MinTime >= 0 || q.MaxTime >= 0) { int m = Native.Minutes(new DateTime(f.MTicks, DateTimeKind.Utc)); if (q.MinTime >= 0 && m < q.MinTime || q.MaxTime >= 0 && m > q.MaxTime) return false; }
            int cut = f.Path.LastIndexOf('\\');
            if (q.Exts != null) { int dot = f.Path.LastIndexOf('.'); if (dot <= cut || !q.Exts.Contains(f.Path.Substring(dot + 1))) return false; }
            if (q.PathTerms.Count + q.InTerms.Count + q.Terms.Count == 0) return true;
            var low = f.Path.ToLowerInvariant(); var folder = low.Substring(0, cut + 1); var name = low.Substring(cut + 1); int end;
            return q.PathTerms.All(low.Contains) && q.InTerms.All(folder.Contains) && q.Terms.All(w => FileQuery.WildFind(name, w, out end) >= 0);
        }

        // ---- the text itself
        // where a phrase first is, from `from` on: its first letter, and just past its last in `end` (-1 = nowhere)
        public static int Find(string t, string[] w, bool open, int from, out int end)
        {
            end = -1; if (w.Length == 0) return -1;
            for (int i = from; i < t.Length;)
            {
                if (!IsWordChar(t[i])) { i++; continue; }
                if (i == 0 || !IsWordChar(t[i - 1]))
                {
                    int p = i, k = 0;
                    for (; k < w.Length; k++)
                    {
                        if (k > 0) while (p < t.Length && !IsWordChar(t[p])) p++;
                        var x = w[k]; int j = 0; while (j < x.Length && p + j < t.Length && Low(t[p + j]) == x[j]) j++;
                        if (j < x.Length) break;
                        p += j; if (p < t.Length && IsWordChar(t[p]) && !(open && k == w.Length - 1)) break;
                    }
                    if (k == w.Length) { end = p; return i; }
                }
                while (i < t.Length && IsWordChar(t[i])) i++;
            }
            return -1;
        }
        static bool Has(string t, ContentPhrase p) { int e; return Find(t, p.Words, p.Open, 0, out e) >= 0; }
        // exact words and left-out words against the whole text (the ordinary words are the index's business)
        public bool Fits(string text) { return Phrases.All(p => !p.NeedsText || Has(text, p)) && !Not.Any(p => Has(text, p)); }

        // ---- the line to show: around the exact words, else the line with the most of the words (the first such line)
        const int Before = 30, After = 60;
        public string Snippet(string t)
        {
            if (string.IsNullOrEmpty(t)) return null;
            int at = -1, end = -1;
            var ph = Phrases.OrderByDescending(p => p.Words.Length).FirstOrDefault(); if (ph != null && (ph.Words.Length > 1 || Words.Count == 0)) at = Find(t, ph.Words, ph.Open, 0, out end);
            if (at < 0) at = BestLine(t, out end);
            if (at < 0) return null;
            int line = 1; for (int i = t.IndexOf('\n'); i >= 0 && i < at; i = t.IndexOf('\n', i + 1)) line++;
            int ls = at; while (ls > 0 && t[ls - 1] != '\n') ls--; while (ls < at && char.IsWhiteSpace(t[ls])) ls++;
            int le = t.IndexOf('\n', end); if (le < 0) le = t.Length;
            int a = Math.Max(ls, at - Before), b = Math.Min(le, end + After);
            if (b - a > 400) b = a + 400;                                             // (words that are pages apart: only punctuation between them)
            if (a > ls) { while (a < at && IsWordChar(t[a - 1]) && IsWordChar(t[a])) a++; while (a < at && char.IsWhiteSpace(t[a])) a++; }   // no half words at the edges
            if (b < le) while (b > end && IsWordChar(t[b - 1]) && IsWordChar(t[b])) b--;
            if (a < at && char.IsLowSurrogate(t[a])) a++; if (b > end && b < t.Length && char.IsLowSurrogate(t[b])) b--;
            var s = new StringBuilder("line " + line + ":  " + (a > ls ? "\u2026" : ""));
            for (int i = a; i < b; i++) { char c = t[i] < ' ' || t[i] == '\u2028' || t[i] == '\u2029' ? ' ' : t[i]; if (c != ' ' || s[s.Length - 1] != ' ' || i == a) s.Append(c); }
            return s.ToString().TrimEnd() + (b < le ? "\u2026" : "");
        }
        int BestLine(string t, out int end)
        {
            end = -1; int best = -1, most = 0, count = 0, first = -1, firstEnd = -1; int want = Words.Count + Phrases.Count; if (want == 0 || want > 62) return -1;
            long have = 0;
            for (int i = 0; i <= t.Length;)
            {
                if (i == t.Length || t[i] == '\n') { if (count > most) { most = count; best = first; end = firstEnd; if (most == want) break; } count = 0; have = 0; first = -1; i++; continue; }
                if (!IsWordChar(t[i])) { i++; continue; }
                int e = i; while (e < t.Length && IsWordChar(t[e])) e++;
                for (int k = 0; k < want; k++)
                {
                    if ((have >> k & 1) != 0) continue;
                    var ph = k < Words.Count ? null : Phrases[k - Words.Count]; var w = ph == null ? Words[k] : ph.Words[0];
                    if (e - i < w.Length || ph != null && !(ph.Open && ph.Words.Length == 1) && e - i != w.Length) continue;
                    int j = 0; while (j < w.Length && Low(t[i + j]) == w[j]) j++; if (j < w.Length) continue;
                    have |= 1L << k; count++; if (first < 0) { first = i; firstEnd = i + w.Length; }
                }
                i = e;
            }
            return best;
        }
        // the found words inside a snippet (start, length) - for the row's bold letters; `from` = after "line 3:  "
        public List<int[]> Marks(string s, int from)
        {
            var on = new bool[s.Length]; int e;
            foreach (var p in Phrases) for (int i = Find(s, p.Words, p.Open, from, out e); i >= 0; i = Find(s, p.Words, p.Open, e, out e)) for (int k = i; k < e; k++) on[k] = true;
            foreach (var w in Words) for (int i = Find(s, new[] { w }, true, from, out e); i >= 0; i = Find(s, new[] { w }, true, e, out e)) for (int k = i; k < e; k++) on[k] = true;
            var l = new List<int[]>(); for (int i = 0; i < on.Length;) { if (!on[i]) { i++; continue; } int j = i; while (j < on.Length && on[j]) j++; l.Add(new[] { i, j - i }); i = j; }
            return l;
        }
    }

    // ---- the text of the files a search looks at: read the same way as for the index, the last few kept (in memory only, until the
    // search bar closes) so the next letter doesn't read them all again
    public class ContentTexts
    {
        public enum State { Ok, Gone, Unreadable }
        public class Item { public State State; public string Text; public bool Cut; internal long Size, MTicks; internal string Path; }   // Cut: bigger than the size limit by now, only its start was read
        public Func<string, string> Fake;                         // --snap: made-up files
        public int MaxMs = 2500, KeepChars = 6000000; public int Reads;
        readonly LinkedList<Item> kept = new LinkedList<Item>(); long chars; readonly object gate = new object();
        public void Clear() { lock (gate) { kept.Clear(); chars = 0; } }
        public Item Get(string path, long cap)
        {
            if (Fake != null) { var x = Fake(path); return new Item { State = x == null ? State.Unreadable : State.Ok, Text = x }; }
            FileInfo fi;
            try { fi = new FileInfo(path); if (!fi.Exists) return new Item { State = State.Gone }; if (((int)fi.Attributes & (0x1000 | 0x400000)) != 0) return new Item { State = State.Unreadable }; }   // only in the cloud: not downloaded for a search
            catch { return new Item { State = State.Unreadable }; }
            long size = fi.Length, mt = fi.LastWriteTimeUtc.Ticks;
            lock (gate)
                for (var n = kept.First; n != null; n = n.Next)
                    if (n.Value.Size == size && n.Value.MTicks == mt && string.Equals(n.Value.Path, path, StringComparison.OrdinalIgnoreCase)) { kept.Remove(n); kept.AddFirst(n); return n.Value; }
            Reads++;
            var it = new Item { Path = path, Size = size, MTicks = mt };
            List<string> lines;
            if (DocText.IsDoc(path)) lines = DocText.Lines(path, cap * DocText.SizeFactor, MaxMs);
            else { it.Cut = size > cap; lines = PreviewText.Read(path, int.MaxValue, (int)Math.Min(Math.Min(int.MaxValue - 64, cap), size + 1), int.MaxValue); }
            if (lines == null) { it.State = State.Unreadable; return it; }                 // (not kept: it may only be in use right now)
            it.Text = string.Join("\n", lines);
            lock (gate) { kept.AddFirst(it); chars += it.Text.Length; while (kept.Count > 1 && (chars > KeepChars || kept.Count > 200)) { chars -= kept.Last.Value.Text.Length; kept.RemoveLast(); } }
            return it;
        }
    }
}
