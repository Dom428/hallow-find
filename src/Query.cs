// Hallow Find - what you typed, as a file query. Words must all be in the name (any order, any case); "quoted words" stay together;
// -word leaves names with it out; a word with a backslash matches the whole path; 1.5: ? and * inside a word are wildcards (rep*rt). Filters:
//   ext:pdf;docx   *.pdf          folder: (folders only)   file: (files only)   folder:<text> / in:<text> (inside a folder whose path has it)
//   path:<text>    size:>100mb  size:<1kb  size:1mb..1gb  size:empty|tiny|small|medium|large|huge|gigantic  (files; with folder:
//                  folders by everything in them - 1.5)
//   modified:today|yesterday|week|month|year   modified:>2025-01-01  modified:2025  modified:2025-03   (dm: and date: work too)
//   regex:<pattern>  (case-insensitive .NET regex on the name; quote it when it has spaces)
// Scope (set by "--in <folder>" / the pipe's open-in, never typed): only what's under that one folder.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HallowFind
{
    public class FileQuery
    {
        public readonly List<string> Terms = new List<string>();       // lower case, matched against the name
        public readonly List<string> NotTerms = new List<string>();
        public readonly List<string> PathTerms = new List<string>();   // matched against the full path
        public readonly List<string> InTerms = new List<string>();     // matched against the folder's path
        public HashSet<string> Exts;                                    // without the dot, lower case
        public long MinSize = -1, MaxSize = -1;                         // bytes, inclusive; -1 = no limit
        public int MinTime = -1, MaxTime = -1;                          // minutes since 1970 UTC, inclusive
        public bool FoldersOnly, FilesOnly;
        public string Regex;                                            // regex: (as typed; matched case-insensitively against the name)
        public string Scope;                                            // --in <folder>: the full path of the one folder to search in
        public Dictionary<string, int> Boost;                           // 1.5: full path -> extra points (files you opened recently); ranking only
        public readonly List<string> Problems = new List<string>();     // filters that didn't make sense (shown under the box)

        public bool HasFilters { get { return Exts != null || MinSize >= 0 || MaxSize >= 0 || MinTime >= 0 || MaxTime >= 0 || FoldersOnly || FilesOnly || PathTerms.Count > 0 || InTerms.Count > 0 || Regex != null || Scope != null; } }
        public bool IsEmpty { get { return Terms.Count == 0 && !HasFilters; } }
        // everything except the name words: two queries with the same key can reuse each other's matches
        public string FilterKey
        {
            get
            {
                return string.Join("|", new[] { string.Join(";", NotTerms), string.Join(";", PathTerms), string.Join(";", InTerms), Exts == null ? "" : string.Join(";", Exts.OrderBy(x => x, StringComparer.Ordinal)),
                    MinSize.ToString(CultureInfo.InvariantCulture), MaxSize.ToString(CultureInfo.InvariantCulture), MinTime.ToString(CultureInfo.InvariantCulture), MaxTime.ToString(CultureInfo.InvariantCulture), FoldersOnly ? "D" : "", FilesOnly ? "F" : "", Regex ?? "", Scope ?? "" });
            }
        }

        public static List<string> Tokens(string text)
        {
            var list = new List<string>(); var sb = new StringBuilder(); bool q = false;
            foreach (var ch in text ?? "")
            {
                if (ch == '"') { q = !q; continue; }
                if (!q && char.IsWhiteSpace(ch)) { if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); } continue; }
                sb.Append(ch);
            }
            if (sb.Length > 0) list.Add(sb.ToString());
            return list;
        }

        public static FileQuery Parse(string text, DateTime nowLocal)
        {
            var q = new FileQuery(); bool sized = false;
            foreach (var raw in Tokens(text))
            {
                var t = raw.Trim(); if (t.Length == 0) continue;
                int colon = t.IndexOf(':');
                string key = colon > 0 ? t.Substring(0, colon).ToLowerInvariant() : null, val = colon > 0 ? t.Substring(colon + 1) : null;
                if (key != null && key.Length == 1 && char.IsLetter(key[0])) key = null;   // "c:\users" is a path, not a filter
                switch (key)
                {
                    case "ext": AddExts(q, val); continue;
                    case "folder": case "folders": case "dir":
                        if (string.IsNullOrEmpty(val)) q.FoldersOnly = true; else q.InTerms.Add(Clean(val));
                        continue;
                    case "in": if (!string.IsNullOrEmpty(val)) q.InTerms.Add(Clean(val)); continue;
                    case "file": case "files": q.FilesOnly = true; if (!string.IsNullOrEmpty(val)) { var fw = Word(val); if (fw.Length > 0) q.Terms.Add(fw); } continue;
                    case "path": if (!string.IsNullOrEmpty(val)) q.PathTerms.Add(Clean(val)); continue;
                    case "regex":
                        {
                            string why = RegexProblem(val);
                            if (why == null) q.Regex = val; else q.Problems.Add("regex:" + val + " - " + why);
                        }
                        continue;
                    case "size":
                        {
                            bool had = q.FilesOnly;   // 1.5: a size is for files unless folder: asks for folders (their size = everything in them)
                            if (!ParseSize(val, q)) q.Problems.Add("size:" + val + " - try size:>100mb, size:<1kb or size:10mb..1gb"); else { q.FilesOnly = had; sized = true; }
                        }
                        continue;
                    case "modified": case "dm": case "date": if (!ParseDate(val, nowLocal, q)) q.Problems.Add(key + ":" + val + " - try today, week, month, year or >2025-01-01"); continue;
                }
                if (t.StartsWith("-") && t.Length > 1) { var nw = Word(t.Substring(1)); if (nw.Length > 0) q.NotTerms.Add(nw); continue; }
                if (t.StartsWith("*.") && t.Length > 2 && t.IndexOfAny(new[] { '*', '?', '\\' }, 2) < 0) { AddExts(q, t.Substring(2)); continue; }
                if (t.IndexOf('\\') >= 0 || t.IndexOf('/') >= 0) { q.PathTerms.Add(Clean(t)); continue; }
                var w = Word(t);
                if (w.Length > 0) q.Terms.Add(w);
            }
            if (sized && !q.FoldersOnly) q.FilesOnly = true;
            return q;
        }

        // ---- 1.5: wildcards inside a word. ? = any one character, * = any run of characters (none too). A word is still found
        // anywhere in the name, so a * at either end means nothing and is dropped (as before 1.5), and ** is one *.
        public static string Word(string t)
        {
            var s = (t ?? "").ToLowerInvariant().Trim('*');
            if (s.IndexOf('*') < 0) return s;
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s) { if (ch == '*' && sb.Length > 0 && sb[sb.Length - 1] == '*') continue; sb.Append(ch); }
            return sb.ToString();
        }
        public static bool IsWild(string w) { return w != null && w.IndexOfAny(WildChars) >= 0; }
        static readonly char[] WildChars = { '*', '?' };
        // where a (lower-case) word, wildcards and all, first matches in a (lower-case) text: the start, and the end in `end`; -1 = nowhere.
        // For the few rows on screen (bold letters) - the search itself matches on the folded pool without making strings.
        public static int WildFind(string text, string w, out int end)
        {
            end = -1; if (text == null || string.IsNullOrEmpty(w)) return -1;
            var segs = w.Split('*'); int at = 0, start = -1;
            foreach (var seg in segs)
            {
                if (seg.Length == 0) continue;
                int p = -1;
                for (int s = at; s + seg.Length <= text.Length && p < 0; s++)
                {
                    int k = 0; while (k < seg.Length && (seg[k] == '?' || seg[k] == text[s + k])) k++;
                    if (k == seg.Length) p = s;
                }
                if (p < 0) return -1;
                if (start < 0) start = p;
                at = p + seg.Length;
            }
            end = at; return start;
        }
        // null = a pattern .NET accepts; else why not
        public static string RegexProblem(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return "type a pattern after regex:";
            try { new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)); return null; }
            catch (ArgumentException e) { var m = e.Message; int k = m.LastIndexOf(" - "); return "not a valid pattern" + (k > 0 ? " (" + m.Substring(k + 3).Trim() + ")" : ""); }
        }
        static string Clean(string s) { return s.Replace('/', '\\').ToLowerInvariant(); }
        static void AddExts(FileQuery q, string val)
        {
            if (q.Exts == null) q.Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in (val ?? "").Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries)) { var x = e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant(); if (x.Length > 0) q.Exts.Add(x); }
        }

        // "100mb" -> bytes (1024-based, like Explorer); -1 = not a size
        public static long Bytes(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace(" ", ""); if (s.Length == 0) return -1;
            int i = 0; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == ',')) i++;
            double n; if (!double.TryParse(s.Substring(0, i).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return -1;
            var u = s.Substring(i);
            double k;
            switch (u) { case "": case "b": k = 1; break; case "k": case "kb": case "kib": k = 1024; break; case "m": case "mb": case "mib": k = 1024.0 * 1024; break; case "g": case "gb": case "gib": k = 1024.0 * 1024 * 1024; break; case "t": case "tb": case "tib": k = 1024.0 * 1024 * 1024 * 1024; break; default: return -1; }
            return (long)Math.Round(n * k);
        }
        static bool ParseSize(string v, FileQuery q)
        {
            v = (v ?? "").Trim().ToLowerInvariant(); if (v.Length == 0) return false;
            switch (v)
            {
                case "empty": q.MinSize = 0; q.MaxSize = 0; q.FilesOnly = true; return true;
                case "tiny": q.MinSize = 1; q.MaxSize = 10 * 1024; q.FilesOnly = true; return true;
                case "small": q.MinSize = 10 * 1024 + 1; q.MaxSize = 100 * 1024; q.FilesOnly = true; return true;
                case "medium": q.MinSize = 100 * 1024 + 1; q.MaxSize = 1024 * 1024; q.FilesOnly = true; return true;
                case "large": q.MinSize = 1024 * 1024 + 1; q.MaxSize = 16L * 1024 * 1024; q.FilesOnly = true; return true;
                case "huge": q.MinSize = 16L * 1024 * 1024 + 1; q.MaxSize = 128L * 1024 * 1024; q.FilesOnly = true; return true;
                case "gigantic": q.MinSize = 128L * 1024 * 1024 + 1; q.FilesOnly = true; return true;
            }
            int dots = v.IndexOf("..", StringComparison.Ordinal);
            if (dots > 0) { long a = Bytes(v.Substring(0, dots)), b = Bytes(v.Substring(dots + 2)); if (a < 0 || b < 0) return false; q.MinSize = Math.Min(a, b); q.MaxSize = Math.Max(a, b); q.FilesOnly = true; return true; }
            if (v.StartsWith(">=")) { long a = Bytes(v.Substring(2)); if (a < 0) return false; q.MinSize = a; }
            else if (v.StartsWith(">")) { long a = Bytes(v.Substring(1)); if (a < 0) return false; q.MinSize = a + 1; }
            else if (v.StartsWith("<=")) { long a = Bytes(v.Substring(2)); if (a < 0) return false; q.MaxSize = a; }
            else if (v.StartsWith("<")) { long a = Bytes(v.Substring(1)); if (a < 0) return false; q.MaxSize = Math.Max(0, a - 1); }
            else { long a = Bytes(v.TrimStart('=')); if (a < 0) return false; q.MinSize = a; q.MaxSize = a; }
            q.FilesOnly = true;
            return true;
        }
        static bool ParseDate(string v, DateTime now, FileQuery q)
        {
            v = (v ?? "").Trim().ToLowerInvariant(); if (v.Length == 0) return false;
            var today = now.Date;
            Func<DateTime, int> m = d => Native.Minutes(d.ToUniversalTime());
            switch (v)
            {
                case "today": q.MinTime = m(today); return true;
                case "yesterday": q.MinTime = m(today.AddDays(-1)); q.MaxTime = m(today) - 1; return true;
                case "week": case "thisweek": case "7days": q.MinTime = m(today.AddDays(-6)); return true;
                case "month": case "thismonth": case "30days": q.MinTime = m(today.AddDays(-29)); return true;
                case "year": case "thisyear": case "365days": q.MinTime = m(today.AddDays(-364)); return true;
            }
            string op = "";
            if (v.StartsWith(">=") || v.StartsWith("<=")) { op = v.Substring(0, 2); v = v.Substring(2); }
            else if (v.StartsWith(">") || v.StartsWith("<")) { op = v.Substring(0, 1); v = v.Substring(1); }
            DateTime from, to;
            if (!DateRange(v, out from, out to)) return false;
            switch (op)
            {
                case ">": q.MinTime = m(to); break;
                case ">=": q.MinTime = m(from); break;
                case "<": q.MaxTime = m(from) - 1; break;
                case "<=": q.MaxTime = m(to) - 1; break;
                default: q.MinTime = m(from); q.MaxTime = m(to) - 1; break;
            }
            return true;
        }
        // "2025" / "2025-03" / "2025-03-14" -> [from, to) in local time
        static bool DateRange(string v, out DateTime from, out DateTime to)
        {
            from = to = DateTime.MinValue; var p = v.Split('-', '.', '/');
            int y, mo = 1, d = 1;
            if (p.Length < 1 || p.Length > 3 || !int.TryParse(p[0], out y) || y < 1980 || y > 2200) return false;
            if (p.Length >= 2 && (!int.TryParse(p[1], out mo) || mo < 1 || mo > 12)) return false;
            if (p.Length == 3 && (!int.TryParse(p[2], out d) || d < 1 || d > DateTime.DaysInMonth(y, mo))) return false;
            from = new DateTime(y, mo, d, 0, 0, 0, DateTimeKind.Local);
            to = p.Length == 1 ? from.AddYears(1) : p.Length == 2 ? from.AddMonths(1) : from.AddDays(1);
            return true;
        }
    }
}
