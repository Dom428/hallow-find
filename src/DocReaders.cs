// Hallow Find 1.7 - more documents for the inside-files index: PowerPoint 97-2003 (.ppt), the cells of old Excel files (.xls: numbers
// and dates as the sheet shows them, next to the text in the same row), rich text (.rtf) and e-books (.epub). Same rules as
// Documents.cs: only text is read, nothing in a file runs, nothing it links to is fetched, every offset and length is checked first,
// and a file that is encrypted or doesn't add up is left alone (null) instead of guessed at.
// Damaged or hostile files: one document may take so long (DocTime), inflate to so much (ZipLimits) and nest so deep, no more.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml;

namespace HallowFind
{
    // ---- the time one document may take, on the thread that reads it: the loops call Check, which throws when it's up
    public static class DocTime
    {
        [ThreadStatic] static bool on; [ThreadStatic] static int until;
        public static void Start(int ms) { on = true; until = unchecked(Environment.TickCount + ms); }
        public static void Stop() { on = false; }
        public static void Check() { if (on && unchecked(Environment.TickCount - until) > 0) throw new TimeoutException("this document takes too long to read"); }
    }

    // ---- the parts of a zip document: counts what really comes out (a zip can lie about its sizes) and stops a zip bomb by throwing
    public sealed class ZipLimits
    {
        public const long MaxPart = 64L * 1024 * 1024, MaxAll = 256L * 1024 * 1024; public const int MaxDepth = 1000;
        long left = MaxAll;
        public Stream Open(ZipArchiveEntry e, long max = MaxPart) { return new Capped(e.Open(), Math.Min(max, MaxPart), this); }
        public static XmlReaderSettings Xml(bool ignoreDtd = false)
        {
            return new XmlReaderSettings { DtdProcessing = ignoreDtd ? DtdProcessing.Ignore : DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = MaxPart };
        }
        // elements inside elements inside elements ...: no real document goes this deep
        public static void CheckDepth(XmlReader r) { if (r.Depth > MaxDepth) throw new InvalidDataException("nested too deep"); }
        // like XmlReader.Skip, with the depth checked: the reader ends on the node after the element
        public static void Skip(XmlReader r)
        {
            if (r.NodeType != XmlNodeType.Element || r.IsEmptyElement) { r.Read(); return; }
            int d = r.Depth; while (r.Read() && r.Depth > d) CheckDepth(r);
            r.Read();
        }
        sealed class Capped : Stream
        {
            readonly Stream s; long mine; readonly ZipLimits all;
            public Capped(Stream inner, long max, ZipLimits z) { s = inner; mine = max; all = z; }
            public override int Read(byte[] b, int o, int n)
            {
                DocTime.Check(); int got = s.Read(b, o, n); mine -= got; all.left -= got;
                if (mine < 0 || all.left < 0) throw new InvalidDataException("inflates to far too much");
                return got;
            }
            protected override void Dispose(bool d) { if (d) s.Dispose(); base.Dispose(d); }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
            public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
        }
    }

    // ---- PowerPoint 97-2003. "Current User" points at the newest edit; the edits (newest first) say where each saved object is in the
    // "PowerPoint Document" stream, so text from older saves that is still lying around in the file isn't read. The document lists its
    // slides and notes in order (SlideListWithText, which also holds the outline text); the rest is in each slide's text boxes.
    public static class OldPpt
    {
        const int Doc = 0x03E8, Slide = 0x03EE, SlidePersist = 0x03F3, SlideList = 0x0FF0, Chars = 0x0FA0, Bytes = 0x0FA8, UserEdit = 0x0FF5, CurUser = 0x0FF6, Persist = 0x1772;
        const int MaxDepth = 32;
        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
        static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }
        static uint U32(byte[] b, int o) { return (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24); }

        class Rec { public int Type, Inst, Body, End; public bool Box; }
        static Rec At(byte[] b, long o, int end)
        {
            if (o < 0 || o + 8 > end) return null;
            int p = (int)o, vi = U16(b, p); long len = U32(b, p + 4); if (p + 8 + len > end) return null;
            return new Rec { Type = U16(b, p + 2), Inst = vi >> 4, Box = (vi & 15) == 15, Body = p + 8, End = (int)(p + 8 + len) };
        }

        public static string Text(byte[] data)
        {
            var cf = Cfb.Open(data); if (cf == null) return null;
            var cu = cf.Stream("Current User"); var d = cf.Stream("PowerPoint Document");
            if (cu == null || d == null || cu.Length < 20 || U16(cu, 2) != CurUser) return null;
            if (U32(cu, 12) != 0xE391C05F) return null;            // the other known mark (0xF3D1C4DF) means encrypted
            // the edits, newest first: where each object was saved last
            var where = new Dictionary<int, uint>(); var seen = new HashSet<uint>(); int docId = -1; uint edit = U32(cu, 16);
            while (edit != 0 && seen.Add(edit))
            {
                DocTime.Check();
                var e = At(d, edit, d.Length); if (e == null || e.Type != UserEdit || e.End - e.Body < 28) return null;
                if (e.End - e.Body >= 32) return null;             // it names an encryption session: a password-protected file
                if (docId < 0) docId = (int)(U32(d, e.Body + 16) & 0xFFFFF);
                var dir = At(d, U32(d, e.Body + 12), d.Length); if (dir == null || dir.Type != Persist) return null;
                for (int p = dir.Body; p + 4 <= dir.End;)
                {
                    uint h = U32(d, p); int id = (int)(h & 0xFFFFF), n = (int)(h >> 20); p += 4;
                    for (int k = 0; k < n && p + 4 <= dir.End; k++, p += 4) if (!where.ContainsKey(id + k)) where[id + k] = U32(d, p);
                }
                edit = U32(d, e.Body + 8);
            }
            uint at; if (!where.TryGetValue(docId, out at)) return null;
            var doc = At(d, at, d.Length); if (doc == null || doc.Type != Doc) return null;
            var sb = new StringBuilder(); var read = new HashSet<uint>();
            foreach (var kind in new[] { 0, 2 })                       // the slides, then the speaker notes (1 = the master slides: left out)
                for (long o = doc.Body; o < doc.End;)
                {
                    DocTime.Check();
                    var r = At(d, o, doc.End); if (r == null) break; o = r.End;
                    if (r.Type == SlideList && r.Inst == kind) List(d, r, where, read, sb);
                }
            if (read.Count == 0)                                       // no list of slides: every slide there is
                foreach (var w in where.OrderBy(x => x.Key)) { var r = At(d, w.Value, d.Length); if (r != null && r.Type == Slide && read.Add(w.Value)) Walk(d, r, 0, sb); }
            return sb.ToString();
        }
        static void List(byte[] d, Rec list, Dictionary<int, uint> where, HashSet<uint> read, StringBuilder sb)
        {
            uint open = 0;   // the slide whose outline text is being read; its own text boxes come after that
            Action close = () => { if (open == 0) return; var s = At(d, open, d.Length); if (s != null && s.Box) Walk(d, s, 0, sb); open = 0; };
            for (long o = list.Body; o < list.End && sb.Length < DocText.MaxChars;)
            {
                DocTime.Check();
                var r = At(d, o, list.End); if (r == null) break; o = r.End;
                if (r.Type == SlidePersist && r.End - r.Body >= 4) { close(); uint at; if (where.TryGetValue((int)(U32(d, r.Body) & 0xFFFFF), out at) && read.Add(at)) open = at; }
                else Atom(d, r, sb);
            }
            close();
        }
        static void Walk(byte[] d, Rec box, int depth, StringBuilder sb)
        {
            for (long o = box.Body; o < box.End && sb.Length < DocText.MaxChars;)
            {
                DocTime.Check();
                var r = At(d, o, box.End); if (r == null) return; o = r.End;
                if (!r.Box) Atom(d, r, sb); else if (depth < MaxDepth) Walk(d, r, depth + 1, sb);
            }
        }
        static void Atom(byte[] d, Rec r, StringBuilder sb)
        {
            if (r.Type != Chars && r.Type != Bytes) return;
            int n = Math.Min(r.End - r.Body, DocText.MaxChars);
            var s = r.Type == Chars ? Encoding.Unicode.GetString(d, r.Body, n & ~1) : Latin1.GetString(d, r.Body, n);
            foreach (var c in s) { if (c == '\r' || c == '\x0B' || c == '\n') sb.Append('\n'); else if (c == '\t') sb.Append(' '); else if (c >= ' ') sb.Append(c); }
            sb.Append('\n');
        }
    }

    // ---- the cells of an Excel 97-2003 sheet as lines of text: one line per row, numbers the way the sheet shows them (Show)
    public sealed class XlsCells
    {
        public readonly List<string> Strings = new List<string>();     // the shared strings (SST)
        readonly HashSet<int> used = new HashSet<int>();
        readonly List<int> xf = new List<int>(); readonly Dictionary<int, string> formats = new Dictionary<int, string>();
        readonly StringBuilder sb = new StringBuilder(); int row = -1; bool d1904;
        public int Length { get { return sb.Length; } }
        static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }
        static int I32(byte[] b, int o) { return b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24; }

        public void Date1904(bool on) { d1904 = on; }
        public void Xf(int ifmt) { if (xf.Count < 65536) xf.Add(ifmt); }
        public void Format(int ifmt, string f) { formats[ifmt] = f; }
        public void NewSheet() { row = -1; }
        public void Text(int r, string s) { if (string.IsNullOrEmpty(s) || sb.Length > DocText.MaxChars) return; if (r != row) { sb.Append('\n'); row = r; } else sb.Append(' '); sb.Append(s.Replace('\n', ' ').Replace('\r', ' ')); }
        public void Shared(int r, int i) { if (i < 0 || i >= Strings.Count) return; used.Add(i); Text(r, Strings[i]); }
        public void Number(int r, int ixf, double v)
        {
            int f = ixf >= 0 && ixf < xf.Count ? xf[ixf] : 0; string code; formats.TryGetValue(f, out code);
            Text(r, Show(v, f, code, d1904));
        }
        // the rows, then the shared strings no cell uses (they were searchable before 1.7 too)
        public string All()
        {
            for (int i = 0; i < Strings.Count && sb.Length < DocText.MaxChars; i++) if (!used.Contains(i)) sb.Append('\n').Append(Strings[i]);
            return sb.ToString();
        }
        // the 4-byte "RK" number: 30 bits of a double or a whole number, perhaps divided by 100
        public static double Rk(int rk) { double v = (rk & 2) != 0 ? rk >> 2 : BitConverter.Int64BitsToDouble((long)(rk & ~3) << 32); return (rk & 1) != 0 ? v / 100 : v; }

        // Excel's built-in formats that aren't spelled out in the file
        static string BuiltIn(int f)
        {
            switch (f)
            {
                case 1: case 3: case 5: case 6: case 37: case 38: case 41: case 42: return "0";
                case 2: case 4: case 7: case 8: case 39: case 40: case 43: case 44: return "0.00";
                case 9: return "0%"; case 10: return "0.00%";
                case 14: case 15: case 16: case 17: return "yyyy-mm-dd"; case 22: return "yyyy-mm-dd hh:mm";
                case 18: case 20: return "hh:mm"; case 19: case 21: return "hh:mm:ss"; case 45: case 47: return "mm:ss"; case 46: return "[h]:mm:ss";
            }
            return (f >= 27 && f <= 36) || (f >= 50 && f <= 58) ? "yyyy-mm-dd" : null;
        }
        // a cell's number as the sheet shows it, near enough to search for: rounded to the format's decimals, percent, dates as
        // 2026-03-14 (any date format), times as 09:30 - without thousands separators and currency signs. null = nothing to show
        public static string Show(double v, int ifmt, string code, bool d1904)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            string elapsed, f = Plain(code ?? BuiltIn(ifmt) ?? "", out elapsed);
            bool y = f.IndexOf('y') >= 0 || f.IndexOf('d') >= 0, m = f.IndexOf('m') >= 0, t = f.IndexOf('h') >= 0 || f.IndexOf('s') >= 0;
            if (elapsed != null && Math.Abs(v) < 1000000) return Elapsed(v, elapsed);
            if (y || m || t) { var s = Date(v, y || (m && !t), t, f.IndexOf('s') >= 0, d1904); if (s != null) return s; }
            if (y || m || t || f.IndexOf('e') >= 0 || f.IndexOf('/') >= 0 || f.IndexOf('0') < 0 && f.IndexOf('#') < 0 && f.IndexOf('?') < 0) return General(v);
            bool pct = f.IndexOf('%') >= 0; if (pct) v *= 100;
            int dot = f.IndexOf('.'), min = 0, max = 0;
            if (dot >= 0) for (int i = dot + 1; i < f.Length; i++) { if (f[i] == '0') { max++; min = max; } else if (f[i] == '#' || f[i] == '?') max++; else break; }
            int last = f.LastIndexOfAny(new[] { '0', '#', '?' }); if (last + 1 < f.Length && f[last + 1] == ',') return General(v);   // shown in thousands: the real value
            if (Math.Abs(v) >= 1e15) return General(v) + (pct ? "%" : "");
            var n = v.ToString("F" + Math.Min(max, 15), CultureInfo.InvariantCulture);
            if (max > min && n.IndexOf('.') >= 0) { int keep = n.IndexOf('.') + 1 + min; while (n.Length > keep && n[n.Length - 1] == '0') n = n.Substring(0, n.Length - 1); n = n.TrimEnd('.'); }
            return n + (pct ? "%" : "");
        }
        static string General(double v)
        {
            double a = Math.Abs(v);
            return a == 0 ? "0" : a >= 1e-9 && a < 1e15 ? ((decimal)v).ToString("0.###############", CultureInfo.InvariantCulture) : v.ToString("G15", CultureInfo.InvariantCulture);
        }
        static string Elapsed(double v, string unit)
        {
            long s = (long)Math.Round(Math.Abs(v) * 86400); var i = CultureInfo.InvariantCulture; var sign = v < 0 ? "-" : "";
            if (unit == "s") return sign + s.ToString(i);
            if (unit == "m") return sign + (s / 60).ToString("00", i) + ":" + (s % 60).ToString("00", i);
            return sign + (s / 3600).ToString(i) + ":" + (s / 60 % 60).ToString("00", i) + (s % 60 != 0 ? ":" + (s % 60).ToString("00", i) : "");
        }
        static string Date(double v, bool date, bool time, bool secs, bool d1904)
        {
            if (v < 0 || v >= 2958466) return null;
            if (!date) return new DateTime(2000, 1, 1).AddSeconds(Math.Round((v - Math.Floor(v)) * 86400)).ToString(secs ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
            if (!d1904 && v < 1) return time ? Date(v, false, true, secs, false) : General(v);
            if (!d1904 && v >= 60 && v < 61) return "1900-02-29";       // Excel counts a day that never was
            var d = d1904 ? new DateTime(1904, 1, 1) : v < 60 ? new DateTime(1899, 12, 31) : new DateTime(1899, 12, 30);
            double days = Math.Floor(v); if (d1904 && days > 2957003) return null;
            d = d.AddDays(days); var ds = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return !time ? ds : ds + " " + Date(v - days, false, true, secs, false);
        }
        // the format's first section without the text it shows ("kg", \x, _x, *x), colours and conditions; [h] / [m] / [s] = elapsed time
        static string Plain(string code, out string elapsed)
        {
            elapsed = null; var o = new StringBuilder(); if (code.Length > 1024) code = code.Substring(0, 1024);
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == ';') break;
                if (c == '"') { int j = code.IndexOf('"', i + 1); if (j < 0) break; i = j; continue; }
                if (c == '\\' || c == '_' || c == '*') { i++; continue; }
                if (c == '[')
                {
                    int j = code.IndexOf(']', i); if (j < 0) break; var inside = code.Substring(i + 1, j - i - 1).ToLowerInvariant(); i = j;
                    if (inside.Length > 0 && (inside.All(x => x == 'h') || inside.All(x => x == 'm') || inside.All(x => x == 's'))) elapsed = inside.Substring(0, 1);
                    continue;
                }
                if (string.Compare(code, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { o.Append('h'); i += 4; continue; }
                if (string.Compare(code, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) { o.Append('h'); i += 2; continue; }
                if (string.Compare(code, i, "General", 0, 7, StringComparison.OrdinalIgnoreCase) == 0) { i += 6; continue; }
                o.Append(char.ToLowerInvariant(c));
            }
            return o.ToString();
        }
    }

    // ---- rich text: groups in braces, \words and characters. Fonts, styles, pictures, field codes and anything marked "ignorable" are
    // skipped; \'xx bytes are read in the font's code page, \u characters as they are. Open groups past MaxGroups are only counted.
    public static class Rtf
    {
        const int MaxGroups = 5000;
        struct Group { public bool Skip, Fonts, Deleted; public int Uc, Cp; }
        static readonly HashSet<string> NotText = new HashSet<string>(StringComparer.Ordinal) { "colortbl", "stylesheet", "listtable", "listoverridetable", "rsidtbl", "revtbl", "filetbl", "info", "pict", "objdata", "objclass", "objname",
            "themedata", "colorschememapping", "datastore", "latentstyles", "fldinst", "xmlnstbl", "sp", "shprslt", "nonshppict", "pntext", "listtext", "pntxta", "pntxtb", "bkmkstart", "bkmkend", "generator", "template", "xe", "tc", "ftnsep", "ftnsepc", "aftnsep", "aftnsepc" };
        static readonly Dictionary<string, char> Signs = new Dictionary<string, char>(StringComparer.Ordinal) { { "par", '\n' }, { "line", '\n' }, { "sect", '\n' }, { "page", '\n' }, { "column", '\n' }, { "row", '\n' }, { "nestrow", '\n' },
            { "tab", ' ' }, { "cell", ' ' }, { "nestcell", ' ' }, { "emspace", ' ' }, { "enspace", ' ' }, { "qmspace", ' ' }, { "emdash", '\u2014' }, { "endash", '\u2013' }, { "bullet", '\u2022' }, { "lquote", '\u2018' }, { "rquote", '\u2019' }, { "ldblquote", '\u201C' }, { "rdblquote", '\u201D' } };
        static int CharsetPage(int cs, int doc)
        {
            switch (cs)
            {
                case 77: return 10000; case 128: return 932; case 129: return 949; case 130: return 1361; case 134: return 936; case 136: return 950; case 161: return 1253; case 162: return 1254;
                case 163: return 1258; case 177: return 1255; case 178: return 1256; case 186: return 1257; case 204: return 1251; case 222: return 874; case 238: return 1250; case 0: return 1252;
            }
            return doc;
        }

        public static string Text(byte[] b)
        {
            int i = 0; if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) i = 3;
            while (i < b.Length && (b[i] == ' ' || b[i] == '\r' || b[i] == '\n')) i++;
            if (i + 5 > b.Length || b[i] != '{' || b[i + 1] != '\\' || b[i + 2] != 'r' || b[i + 3] != 't' || b[i + 4] != 'f') return null;
            var sb = new StringBuilder(); var bytes = new List<byte>(); var open = new Stack<Group>(); int tooDeep = 0;
            var g = new Group { Uc = 1, Cp = 0 }; int docCp = 1252, fontNo = 0, skipChars = 0; bool fresh = false, ignorable = false;
            var fonts = new Dictionary<int, int>(); var encs = new Dictionary<int, Encoding>();
            Action flush = () =>
            {
                if (bytes.Count == 0) return;
                int cp = g.Cp == 0 ? docCp : g.Cp; Encoding e;
                if (!encs.TryGetValue(cp, out e)) { try { e = Encoding.GetEncoding(cp); } catch { e = Encoding.GetEncoding(1252); } encs[cp] = e; }
                sb.Append(e.GetString(bytes.ToArray())); bytes.Clear();
            };
            Action<byte> put = x => { fresh = false; if (skipChars > 0) { skipChars--; return; } if (!g.Skip && !g.Fonts && !g.Deleted && (x >= 32 || x == 9)) bytes.Add(x == 9 ? (byte)32 : x); };
            Action<char> sign = c => { fresh = false; if (skipChars > 0) { skipChars--; return; } if (g.Skip || g.Fonts || g.Deleted) return; flush(); sb.Append(c); };
            for (int n = 0; i < b.Length && sb.Length < DocText.MaxChars; n++)
            {
                if ((n & 4095) == 0) DocTime.Check();
                byte c = b[i++];
                if (c == '{') { flush(); skipChars = 0; if (open.Count < MaxGroups) open.Push(g); else tooDeep++; fresh = true; ignorable = false; continue; }
                if (c == '}') { flush(); skipChars = 0; if (tooDeep > 0) tooDeep--; else if (open.Count > 0) g = open.Pop(); fresh = false; if (open.Count == 0) break; continue; }
                if (c == '\r' || c == '\n') continue;
                if (c != '\\') { put(c); continue; }
                if (i >= b.Length) break;
                c = b[i++];
                if (c == '\'')
                {
                    if (i + 2 > b.Length) break; int hi = Hex(b[i]), lo = Hex(b[i + 1]); if (hi < 0 || lo < 0) continue;
                    i += 2; put((byte)(hi * 16 + lo)); continue;
                }
                if (c == '*') { ignorable = true; continue; }          // (still "fresh": the next word names the group)
                if (c == '~') { sign(' '); continue; }
                if (c == '_') { sign('-'); continue; }
                if (c == '\r' || c == '\n') { sign('\n'); continue; }
                if (c == '\\' || c == '{' || c == '}') { put(c); continue; }
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z')) { fresh = false; continue; }
                int ws = i - 1; while (i < b.Length && i - ws < 32 && (b[i] >= 'a' && b[i] <= 'z' || b[i] >= 'A' && b[i] <= 'Z')) i++;
                var w = Encoding.ASCII.GetString(b, ws, i - ws);
                bool neg = i < b.Length && b[i] == '-' && i + 1 < b.Length && b[i + 1] >= '0' && b[i + 1] <= '9'; if (neg) i++;
                long num = 0; int ds = i; while (i < b.Length && b[i] >= '0' && b[i] <= '9' && i - ds < 10) num = num * 10 + (b[i++] - '0');
                bool has = i > ds; if (neg) num = -num;
                if (i < b.Length && b[i] == ' ') i++;
                if (fresh && (ignorable && w != "shpinst" || NotText.Contains(w))) { g.Skip = true; fresh = false; ignorable = false; continue; }
                if (fresh && w == "fonttbl") { g.Fonts = true; fresh = false; continue; }
                fresh = false; ignorable = false;
                char sg;
                if (Signs.TryGetValue(w, out sg)) { sign(sg); continue; }
                switch (w)
                {
                    case "u":
                        if (!has) break;
                        sign((char)(num & 0xFFFF)); skipChars = g.Uc; break;
                    case "uc": g.Uc = (int)Math.Max(0, Math.Min(16, num)); break;
                    case "bin": if (num > 0) i = (int)Math.Min(b.Length, i + num); break;
                    case "ansicpg": if (num > 0 && num <= 65535) docCp = (int)num; break;
                    case "mac": docCp = 10000; break;
                    case "pc": docCp = 437; break;
                    case "f":
                        flush(); if (g.Fonts) fontNo = (int)num; else { int cp; g.Cp = fonts.TryGetValue((int)num, out cp) ? cp : 0; }
                        break;
                    case "fcharset": if (g.Fonts && fonts.Count < 10000) fonts[fontNo] = CharsetPage((int)num, 0); break;
                    case "plain": flush(); g.Cp = 0; g.Deleted = false; break;
                    case "deleted": flush(); g.Deleted = !has || num != 0; break;   // tracked changes: text that was taken out
                }
            }
            flush();
            var o = new StringBuilder(sb.Length); for (int k = 0; k < sb.Length; k++) { char ch = sb[k]; if (ch >= ' ' || ch == '\n') o.Append(ch); }
            return o.ToString();
        }
        static int Hex(byte c) { return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1; }
    }

    // ---- e-books: a zip whose container.xml names a package file, which lists the chapters (web pages) in reading order. Chapters an
    // encryption.xml names (copy protection) are left out - a book with only those isn't readable.
    public static class Epub
    {
        public static string Text(byte[] data)
        {
            var lim = new ZipLimits();
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
            {
                var parts = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in zip.Entries) { var n = e.FullName.Replace('\\', '/').TrimStart('/'); if (!parts.ContainsKey(n)) parts[n] = e; }
                var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Each(parts, "META-INF/encryption.xml", lim, r => { if (r.LocalName == "CipherReference") locked.Add(Resolve("", r.GetAttribute("URI"))); });
                string opf = null; var sb = new StringBuilder(); var chapters = new List<string>();
                Each(parts, "META-INF/container.xml", lim, r => { if (opf == null && r.LocalName == "rootfile") opf = Resolve("", r.GetAttribute("full-path")); });
                if (opf != null)
                {
                    int cut = opf.LastIndexOf('/'); var dir = cut < 0 ? "" : opf.Substring(0, cut + 1);
                    var items = new Dictionary<string, string>(StringComparer.Ordinal);
                    bool ok = Each(parts, opf, lim, r =>
                    {
                        if (r.LocalName == "item") { var id = r.GetAttribute("id"); if (id != null) items[id] = Resolve(dir, r.GetAttribute("href")); }
                        else if (r.LocalName == "itemref") { string h; var id = r.GetAttribute("idref"); if (id != null && items.TryGetValue(id, out h)) chapters.Add(h); }
                    }, (name, value) => { if (name == "title" || name == "creator") sb.Append(value).Append('\n'); });
                    if (!ok) chapters.Clear();
                }
                if (chapters.Count == 0) chapters = parts.Keys.Where(n => IsPage(n) && !n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();   // no (readable) list: every page, by name
                int read = 0;
                foreach (var ch in chapters.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    ZipArchiveEntry e; if (!IsPage(ch) || locked.Contains(ch) || !parts.TryGetValue(ch, out e)) continue;
                    using (var s = lim.Open(e)) HtmlText(Read(s), sb);
                    read++; sb.Append('\n'); if (sb.Length > DocText.MaxChars) break;
                }
                return read == 0 ? null : sb.ToString();
            }
        }
        static bool IsPage(string n) { return n.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase); }
        // a link inside the book -> the part's name ("../" worked out, %20 undone, no #place); only ever looked up in the zip's own list
        static string Resolve(string dir, string href)
        {
            href = href ?? ""; int h = href.IndexOf('#'); if (h >= 0) href = href.Substring(0, h);
            try { href = Uri.UnescapeDataString(href); } catch { }
            var o = new List<string>(); foreach (var p in ((href.StartsWith("/") ? "" : dir) + href).Replace('\\', '/').Split('/')) { if (p == "" || p == ".") continue; if (p == "..") { if (o.Count > 0) o.RemoveAt(o.Count - 1); } else o.Add(p); }
            return string.Join("/", o);
        }
        // every element of a small XML part (false = not there, or broken: what was read before that still counts)
        static bool Each(Dictionary<string, ZipArchiveEntry> parts, string name, ZipLimits lim, Action<XmlReader> element, Action<string, string> text = null)
        {
            ZipArchiveEntry e; if (!parts.TryGetValue(name, out e)) return false;
            using (var s = lim.Open(e, 8 * 1024 * 1024))
            using (var r = XmlReader.Create(s, ZipLimits.Xml(true)))
            {
                string inside = null;
                try
                {
                    while (r.Read())
                    {
                        ZipLimits.CheckDepth(r);
                        if (r.NodeType == XmlNodeType.Element) { inside = r.LocalName; element(r); }
                        else if (r.NodeType == XmlNodeType.EndElement) inside = null;
                        else if (text != null && inside != null && r.NodeType == XmlNodeType.Text) text(inside, r.Value);
                    }
                }
                catch (XmlException) { return false; }
            }
            return true;
        }
        static string Read(Stream s)
        {
            var ms = new MemoryStream(); var buf = new byte[65536]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
            var b = ms.ToArray(); var enc = Encoding.UTF8;
            var head = Encoding.ASCII.GetString(b, 0, Math.Min(200, b.Length)); int at = head.IndexOf("encoding=", StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && at + 10 < head.Length) { int end = head.IndexOf(head[at + 9], at + 10); if (end > 0) try { enc = Encoding.GetEncoding(head.Substring(at + 10, end - at - 10)); } catch { } }
            if (!enc.IsSingleByte && !(enc is UTF8Encoding) && head.StartsWith("<")) enc = Encoding.UTF8;   // says UTF-16 but plainly isn't
            using (var r = new StreamReader(new MemoryStream(b), enc, true)) return r.ReadToEnd();
        }
        static readonly HashSet<string> Inline = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "abbr", "b", "bdi", "bdo", "big", "cite", "code", "data", "del", "dfn", "em", "font", "i", "ins", "kbd", "mark", "q", "s", "samp", "small", "span", "strike", "strong", "sub", "sup", "time", "tt", "u", "var", "wbr" };
        // a web page's text in one pass: tags out (a new line after anything that isn't inside a line), head / script / style left out
        public static void HtmlText(string h, StringBuilder sb)
        {
            int i = 0;
            while (i < h.Length && sb.Length <= DocText.MaxChars)
            {
                DocTime.Check();
                int lt = h.IndexOf('<', i); int end = lt < 0 ? h.Length : lt;
                if (end > i) sb.Append(WebUtility.HtmlDecode(h.Substring(i, Math.Min(end - i, DocText.MaxChars))).Replace('\r', ' ').Replace('\n', ' '));
                if (lt < 0) return;
                if (string.CompareOrdinal(h, lt, "<!--", 0, 4) == 0) { int c = h.IndexOf("-->", lt + 4, StringComparison.Ordinal); if (c < 0) return; i = c + 3; continue; }
                int gt = h.IndexOf('>', lt); if (gt < 0) return;
                int a = lt + 1; bool close = a < gt && h[a] == '/'; if (close) a++;
                int z = a; while (z < gt && z - a < 32 && (char.IsLetterOrDigit(h[z]) || h[z] == ':')) z++;
                var name = h.Substring(a, z - a); int col = name.LastIndexOf(':'); if (col >= 0) name = name.Substring(col + 1);
                i = gt + 1;
                if (!close && h[gt - 1] != '/' && (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase) || name.Equals("head", StringComparison.OrdinalIgnoreCase)))
                { int e = h.IndexOf("</" + h.Substring(a, z - a), i, StringComparison.OrdinalIgnoreCase); if (e < 0) return; i = e; continue; }
                if (!Inline.Contains(name)) sb.Append('\n');
            }
        }
    }
}
