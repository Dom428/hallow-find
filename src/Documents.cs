// Hallow Find 1.4 - the text inside documents, for the inside-files index: Word (.docx), Excel (.xlsx) and PowerPoint (.pptx) are zip
// files full of XML (read with System.IO.Compression and a plain XmlReader - no DTDs, no external entities), and PDF text through a
// small reader of its own (objects, object streams, Flate streams, the pages' fonts and their ToUnicode maps, the text operators).
// Nothing new to install, nothing runs: macros, embedded objects and pictures are never touched. Limits: encrypted PDFs, scanned
// PDFs (pictures of text) and text drawn in Form XObjects aren't read; fonts with no ToUnicode map fall back to Windows-1252.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace HallowFind
{
    public static class DocText
    {
        public static readonly HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx", ".pptx", ".pdf" };
        public const int SizeFactor = 8;                         // documents are compressed: they may be this many times the text size cap
        public const int MaxChars = 2 * 1024 * 1024;              // the most text taken from one document
        const long MaxPart = 64L * 1024 * 1024;                   // the biggest XML part / inflated stream read (zip bombs stop here)
        public static bool IsDoc(string path) { var e = Path.GetExtension(path ?? ""); return e.Length > 0 && Exts.Contains(e); }

        // the document's text as lines (null = not readable: broken, encrypted, or not what its name says)
        public static List<string> Lines(string path, long maxBytes)
        {
            try
            {
                var fi = new FileInfo(path); if (!fi.Exists || fi.Length > maxBytes) return null;
                byte[] data; using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { data = new byte[fi.Length]; int n = 0; while (n < data.Length) { int got = f.Read(data, n, data.Length - n); if (got <= 0) break; n += got; } }
                return FromBytes(Path.GetExtension(path), data);
            }
            catch { return null; }
        }
        public static List<string> FromBytes(string ext, byte[] data)
        {
            string text;
            try { text = ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? Pdf.Text(data) : Office(ext.ToLowerInvariant(), data); }
            catch { return null; }
            if (text == null) return null;
            if (text.Length > MaxChars) text = text.Substring(0, MaxChars);
            return text.Split('\n').Select(l => Regex.Replace(l, "[ \t\r\f]+", " ").Trim()).Where(l => l.Length > 0).ToList();
        }

        // ---- Office Open XML: which parts hold the text, in reading order
        static string Office(string ext, byte[] data)
        {
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
            {
                var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                Func<string, int> num = n => { var m = Regex.Match(n, @"(\d+)\.xml$"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0; };
                List<string> parts; string para, text;
                if (ext == ".docx")
                {
                    parts = new List<string> { "word/document.xml" };
                    parts.AddRange(names.Where(n => Regex.IsMatch(n, @"^word/(header|footer)\d*\.xml$|^word/(footnotes|endnotes)\.xml$", RegexOptions.IgnoreCase)).OrderBy(n => n));
                    para = "p"; text = "t";
                }
                else if (ext == ".pptx")
                {
                    parts = names.Where(n => Regex.IsMatch(n, @"^ppt/slides/slide\d+\.xml$", RegexOptions.IgnoreCase)).OrderBy(num).ToList();
                    parts.AddRange(names.Where(n => Regex.IsMatch(n, @"^ppt/notesSlides/notesSlide\d+\.xml$", RegexOptions.IgnoreCase)).OrderBy(num));
                    para = "p"; text = "t";
                }
                else if (ext == ".xlsx")
                {
                    var sb = new StringBuilder();
                    var ss = zip.GetEntry("xl/sharedStrings.xml"); if (ss != null) sb.Append(XmlText(ss, "si", "t", null));
                    foreach (var n in names.Where(n => Regex.IsMatch(n, @"^xl/worksheets/sheet\d+\.xml$", RegexOptions.IgnoreCase)).OrderBy(num))
                    { sb.Append('\n').Append(XmlText(zip.GetEntry(n), "row", "t", "v")); if (sb.Length > MaxChars) break; }
                    return sb.ToString();
                }
                else return null;
                var all = new StringBuilder();
                foreach (var n in parts) { var e = zip.GetEntry(n); if (e == null) continue; all.Append(XmlText(e, para, text, null)).Append('\n'); if (all.Length > MaxChars) break; }
                return parts.Count == 0 || zip.GetEntry(parts[0]) == null && ext == ".docx" ? null : all.ToString();
            }
        }
        // the text of every <textEl> (and <valueEl> of a cell that isn't a shared string), a new line after every <paraEl>; tabs and breaks
        static string XmlText(ZipArchiveEntry e, string paraEl, string textEl, string valueEl)
        {
            if (e == null || e.Length > MaxPart) return "";
            var sb = new StringBuilder();
            var xs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };
            using (var s = e.Open())
            using (var r = XmlReader.Create(s, xs))
            {
                bool sharedCell = false, moved = false;
                while (moved || r.Read())
                {
                    moved = false;
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        var ln = r.LocalName;
                        if (ln == "c") sharedCell = r.GetAttribute("t") == "s";
                        if (ln == textEl || (valueEl != null && ln == valueEl && !sharedCell))
                        {
                            if (!r.IsEmptyElement) { sb.Append(r.ReadElementContentAsString()); if (valueEl != null) sb.Append(' '); moved = true; }   // the reader is on the next node already
                        }
                        else if (ln == "tab") sb.Append(' ');
                        else if (ln == "br" || ln == "cr") sb.Append('\n');
                        if (sb.Length > MaxChars) break;
                    }
                    else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == paraEl) sb.Append('\n');
                }
            }
            return sb.ToString();
        }
    }

    // ---- a small PDF text reader: enough for the text of ordinary PDFs (no scripts run, nothing is drawn)
    public static class Pdf
    {
        public class Name { public string N; public Name(string n) { N = n; } public override string ToString() { return "/" + N; } }
        public class Ref { public int Num; }
        public class Stream { public Dictionary<string, object> Dict; public byte[] Raw; }
        public class Op { public string K; }   // a keyword: an operator in a content stream (or obj / R / stream ...)
        static readonly Encoding Win1252 = Encoding.GetEncoding(1252);
        const long MaxInflate = 64L * 1024 * 1024;

        public static string Text(byte[] data)
        {
            if (data.Length < 8 || Encoding.ASCII.GetString(data, 0, Math.Min(1024, data.Length)).IndexOf("%PDF-", StringComparison.Ordinal) < 0) return null;
            var objs = Objects(data);
            if (objs.Values.OfType<Dictionary<string, object>>().Any(d => d.ContainsKey("Encrypt")) || objs.Values.OfType<Stream>().Any(s => s.Dict.ContainsKey("Encrypt"))) return null;   // encrypted: not read
            if (Regex.IsMatch(Win1252.GetString(data), @"trailer\s*<<[^>]*/Encrypt", RegexOptions.Singleline)) return null;
            var sb = new StringBuilder();
            // the pages in order: from the catalog's page tree (resources inherited), or every Page object if there's no tree
            var pages = new List<Tuple<Dictionary<string, object>, Dictionary<string, object>>>();
            var root = objs.Values.OfType<Dictionary<string, object>>().FirstOrDefault(d => IsName(d, "Type", "Catalog"));
            var seen = new HashSet<object>();
            if (root != null) Walk(objs, Deref(objs, Get(root, "Pages")) as Dictionary<string, object>, null, pages, seen, 0);
            if (pages.Count == 0) foreach (var d in objs.Values.OfType<Dictionary<string, object>>().Where(d => IsName(d, "Type", "Page"))) pages.Add(Tuple.Create(d, Deref(objs, Get(d, "Resources")) as Dictionary<string, object>));
            foreach (var pg in pages)
            {
                var fonts = Fonts(objs, pg.Item2);
                var contents = Deref(objs, Get(pg.Item1, "Contents"));
                var list = contents is List<object> ? ((List<object>)contents).Select(x => Deref(objs, x)).ToList() : new List<object> { contents };
                var all = new List<byte>();
                foreach (var cs in list.OfType<Stream>()) { var b = Decode(cs); if (b != null) { all.AddRange(b); all.Add((byte)'\n'); } }
                if (all.Count > 0) ShowText(all.ToArray(), fonts, sb);
                sb.Append('\n');
                if (sb.Length > DocText.MaxChars) break;
            }
            return sb.ToString();
        }
        static void Walk(Dictionary<int, object> objs, Dictionary<string, object> node, Dictionary<string, object> res, List<Tuple<Dictionary<string, object>, Dictionary<string, object>>> pages, HashSet<object> seen, int depth)
        {
            if (node == null || depth > 64 || !seen.Add(node) || pages.Count > 5000) return;
            var r = Deref(objs, Get(node, "Resources")) as Dictionary<string, object> ?? res;
            if (IsName(node, "Type", "Page") || (!node.ContainsKey("Kids") && node.ContainsKey("Contents"))) { pages.Add(Tuple.Create(node, r)); return; }
            var kids = Deref(objs, Get(node, "Kids")) as List<object>; if (kids == null) return;
            foreach (var k in kids) Walk(objs, Deref(objs, k) as Dictionary<string, object>, r, pages, seen, depth + 1);
        }
        public class FontMap { public Dictionary<int, string> Map; public int Bytes = 1; public bool Composite; }
        static Dictionary<string, FontMap> Fonts(Dictionary<int, object> objs, Dictionary<string, object> res)
        {
            var d = new Dictionary<string, FontMap>();
            var fd = res == null ? null : Deref(objs, Get(res, "Font")) as Dictionary<string, object>;
            if (fd == null) return d;
            foreach (var kv in fd)
            {
                var f = Deref(objs, kv.Value) as Dictionary<string, object>; if (f == null) continue;
                var fm = new FontMap { Composite = IsName(f, "Subtype", "Type0") };
                if (fm.Composite) fm.Bytes = 2;
                var tu = Deref(objs, Get(f, "ToUnicode")) as Stream;
                if (tu != null) { var b = Decode(tu); if (b != null) { int bytes; fm.Map = CMap(b, out bytes); if (bytes > 0) fm.Bytes = bytes; } }
                d[kv.Key] = fm;
            }
            return d;
        }

        // ---- every "n g obj ... endobj" in the file (later ones win, as with incremental updates), plus the objects in object streams
        public static Dictionary<int, object> Objects(byte[] data)
        {
            var objs = new Dictionary<int, object>();
            var s = Win1252.GetString(data);
            foreach (Match m in Regex.Matches(s, @"(?<![\d])(\d{1,8})\s+(\d{1,5})\s+obj\b"))
            {
                try
                {
                    var lx = new Lexer(data, m.Index + m.Length);
                    var v = lx.Value();
                    var d = v as Dictionary<string, object>;
                    if (d != null && lx.PeekKeyword("stream")) v = new Stream { Dict = d, Raw = lx.StreamData(d, s) };
                    objs[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = v;
                }
                catch { }
            }
            foreach (var st in objs.Values.OfType<Stream>().Where(x => IsName(x.Dict, "Type", "ObjStm")).ToList())
            {
                try
                {
                    var b = Decode(st); if (b == null) continue;
                    int n = (int)Num(Get(st.Dict, "N")), first = (int)Num(Get(st.Dict, "First"));
                    var lx = new Lexer(b, 0); var heads = new List<int[]>();
                    for (int i = 0; i < n && i < 100000; i++) { var a = lx.Value(); var o = lx.Value(); heads.Add(new[] { (int)Num(a), (int)Num(o) }); }
                    foreach (var h in heads) if (!objs.ContainsKey(h[0])) objs[h[0]] = new Lexer(b, first + h[1]).Value();
                }
                catch { }
            }
            return objs;
        }
        public static object Get(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        public static object Deref(Dictionary<int, object> objs, object v) { for (int i = 0; i < 8 && v is Ref; i++) { object o; v = objs.TryGetValue(((Ref)v).Num, out o) ? o : null; } return v; }
        static bool IsName(Dictionary<string, object> d, string k, string n) { var v = Get(d, k) as Name; return v != null && v.N == n; }
        static double Num(object o) { return o is double ? (double)o : 0; }

        // the stream's bytes with its filters undone (only FlateDecode - anything else, a picture for instance, is left alone)
        public static byte[] Decode(Stream s)
        {
            if (s == null || s.Raw == null) return null;
            var f = Get(s.Dict, "Filter");
            var filters = f is Name ? new List<string> { ((Name)f).N } : f is List<object> ? ((List<object>)f).OfType<Name>().Select(x => x.N).ToList() : new List<string>();
            var b = s.Raw;
            foreach (var x in filters)
            {
                if (x != "FlateDecode" && x != "Fl") return null;
                b = Inflate(b); if (b == null) return null;
            }
            return b;
        }
        public static byte[] Inflate(byte[] z)
        {
            int start = z.Length >= 2 && (z[0] & 0x0F) == 8 && ((z[0] << 8) | z[1]) % 31 == 0 ? 2 : 0;
            var outp = new MemoryStream();
            try
            {
                using (var ds = new DeflateStream(new MemoryStream(z, start, z.Length - start), CompressionMode.Decompress))
                {
                    var buf = new byte[65536]; int n;
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0) { outp.Write(buf, 0, n); if (outp.Length > MaxInflate) break; }
                }
            }
            catch { if (outp.Length == 0) return null; }   // a damaged end: keep what came out
            return outp.ToArray();
        }

        // ---- ToUnicode: code -> text (bfchar and bfrange); bytes = the code length from the codespace range
        public static Dictionary<int, string> CMap(byte[] b, out int bytes)
        {
            var map = new Dictionary<int, string>(); bytes = 0;
            var lx = new Lexer(b, 0); var stack = new List<object>(); string mode = null;
            object t;
            while ((t = lx.Token()) != null)
            {
                var op = t as Op;
                if (op == null) { if (mode != null) stack.Add(t); continue; }
                switch (op.K)
                {
                    case "begincodespacerange": case "beginbfchar": case "beginbfrange": mode = op.K; stack.Clear(); break;
                    case "endcodespacerange": { var lo = stack.FirstOrDefault() as byte[]; if (lo != null && lo.Length > 0) bytes = lo.Length; mode = null; break; }
                    case "endbfchar":
                        for (int i = 0; i + 1 < stack.Count; i += 2) { var src = stack[i] as byte[]; var dst = stack[i + 1] as byte[]; if (src != null && dst != null) map[Code(src)] = Utf16(dst); }
                        mode = null; break;
                    case "endbfrange":
                        for (int i = 0; i + 2 < stack.Count; i += 3)
                        {
                            var lo = stack[i] as byte[]; var hi = stack[i + 1] as byte[]; if (lo == null || hi == null) continue;
                            int a = Code(lo), z = Code(hi); if (z < a || z - a > 65535) continue;
                            if (stack[i + 2] is List<object>) { var arr = (List<object>)stack[i + 2]; for (int k = 0; k <= z - a && k < arr.Count; k++) { var d = arr[k] as byte[]; if (d != null) map[a + k] = Utf16(d); } }
                            else
                            {
                                var dst = stack[i + 2] as byte[]; if (dst == null || dst.Length < 2) continue;
                                var baseText = Utf16(dst); if (baseText.Length == 0) continue;
                                for (int k = 0; k <= z - a; k++) map[a + k] = baseText.Substring(0, baseText.Length - 1) + (char)(baseText[baseText.Length - 1] + k);
                            }
                        }
                        mode = null; break;
                }
            }
            return map;
        }
        static int Code(byte[] b) { int c = 0; foreach (var x in b.Take(4)) c = (c << 8) | x; return c; }
        static string Utf16(byte[] b) { return b.Length >= 2 ? Encoding.BigEndianUnicode.GetString(b, 0, b.Length & ~1) : b.Length == 1 ? ((char)b[0]).ToString() : ""; }

        // ---- the text operators of a content stream: Tf picks the font; Tj, TJ, ' and " show text; T*, Td / TD / Tm to a new line
        public static void ShowText(byte[] content, Dictionary<string, FontMap> fonts, StringBuilder sb)
        {
            var lx = new Lexer(content, 0) { ContentMode = true }; var ops = new List<object>(); FontMap font = null;
            object t;
            while ((t = lx.Token()) != null)
            {
                var op = t as Op;
                if (op == null) { ops.Add(t); if (ops.Count > 64) ops.RemoveAt(0); continue; }
                switch (op.K)
                {
                    case "Tf": { var n = ops.Count >= 2 ? ops[ops.Count - 2] as Name : null; FontMap fm = null; font = n != null && fonts.TryGetValue(n.N, out fm) ? fm : null; break; }
                    case "Tj": if (ops.Count > 0) Show(ops[ops.Count - 1] as byte[], font, sb); break;
                    case "'": case "\"": sb.Append('\n'); if (ops.Count > 0) Show(ops[ops.Count - 1] as byte[], font, sb); break;
                    case "TJ":
                        {
                            var arr = ops.Count > 0 ? ops[ops.Count - 1] as List<object> : null; if (arr == null) break;
                            foreach (var x in arr) { if (x is byte[]) Show((byte[])x, font, sb); else if (x is double && (double)x < -200) sb.Append(' '); }
                            break;
                        }
                    case "T*": sb.Append('\n'); break;
                    case "Td": case "TD": { var ty = ops.Count >= 1 ? ops[ops.Count - 1] : null; if (ty is double && Math.Abs((double)ty) > 0.01) sb.Append('\n'); else sb.Append(' '); break; }
                    case "Tm": sb.Append('\n'); break;
                    case "BT": case "ET": sb.Append(' '); break;
                }
                ops.Clear();
                if (sb.Length > DocText.MaxChars) return;
            }
        }
        static void Show(byte[] s, FontMap f, StringBuilder sb)
        {
            if (s == null) return;
            if (f != null && f.Map != null)
            {
                int w = Math.Max(1, Math.Min(4, f.Bytes));
                for (int i = 0; i + w <= s.Length; i += w)
                {
                    int c = 0; for (int k = 0; k < w; k++) c = (c << 8) | s[i + k];
                    string u; if (f.Map.TryGetValue(c, out u)) sb.Append(u); else if (w == 1 && c >= 32) sb.Append(Win1252.GetString(s, i, 1));
                }
                return;
            }
            if (f != null && f.Composite) return;   // two-byte glyph ids with no map: no way to know the letters
            sb.Append(Win1252.GetString(s));
        }

        // ---- the lexer: numbers, names, strings, hex strings, arrays, dictionaries, references, keywords
        public class Lexer
        {
            readonly byte[] b; int p; public bool ContentMode;
            public Lexer(byte[] data, int pos) { b = data; p = pos; }
            static bool Ws(byte c) { return c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32; }
            static bool Delim(byte c) { return c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%'; }
            void Skip()
            {
                while (p < b.Length)
                {
                    if (Ws(b[p])) p++;
                    else if (b[p] == '%') { while (p < b.Length && b[p] != 10 && b[p] != 13) p++; }
                    else break;
                }
            }
            public bool PeekKeyword(string k)
            {
                Skip(); if (p + k.Length > b.Length) return false;
                for (int i = 0; i < k.Length; i++) if (b[p + i] != k[i]) return false;
                return p + k.Length == b.Length || Ws(b[p + k.Length]) || Delim(b[p + k.Length]);
            }
            // after "stream": /Length when it's a plain number and "endstream" follows it, else up to the next "endstream"
            public byte[] StreamData(Dictionary<string, object> d, string latin)
            {
                Skip(); p += 6; if (p < b.Length && b[p] == 13) p++; if (p < b.Length && b[p] == 10) p++;
                var len = Get(d, "Length");
                if (len is double)
                {
                    int n = (int)(double)len;
                    if (n >= 0 && p + n <= b.Length) { var after = latin.IndexOf("endstream", p + n, Math.Min(32, b.Length - p - n), StringComparison.Ordinal); if (after >= 0) { var r = new byte[n]; Array.Copy(b, p, r, 0, n); p += n; return r; } }
                }
                int end = latin.IndexOf("endstream", p, StringComparison.Ordinal); if (end < 0) end = b.Length;
                int e2 = end; if (e2 > p && b[e2 - 1] == 10) e2--; if (e2 > p && b[e2 - 1] == 13) e2--;
                var raw = new byte[Math.Max(0, e2 - p)]; Array.Copy(b, p, raw, 0, raw.Length); p = end; return raw;
            }
            public object Value()
            {
                var t = Token(); if (t == null) return null;
                if (t is double)
                {
                    // "n g R" is a reference
                    int save = p; var t2 = Token();
                    if (t2 is double) { var t3 = Token(); if (t3 is Op && ((Op)t3).K == "R") return new Ref { Num = (int)(double)t }; }
                    p = save;
                }
                return t;
            }
            public object Token()
            {
                Skip(); if (p >= b.Length) return null;
                byte c = b[p];
                if (c == '/') { p++; var sb = new StringBuilder(); while (p < b.Length && !Ws(b[p]) && !Delim(b[p])) { if (b[p] == '#' && p + 2 < b.Length) { int h; if (int.TryParse(Encoding.ASCII.GetString(b, p + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h)) { sb.Append((char)h); p += 3; continue; } } sb.Append((char)b[p]); p++; } return new Name(sb.ToString()); }
                if (c == '(') return Literal();
                if (c == '<')
                {
                    if (p + 1 < b.Length && b[p + 1] == '<')
                    {
                        p += 2; var d = new Dictionary<string, object>();
                        while (true)
                        {
                            Skip(); if (p >= b.Length) break;
                            if (b[p] == '>' && p + 1 < b.Length && b[p + 1] == '>') { p += 2; break; }
                            var k = Token() as Name; if (k == null) { if (p >= b.Length) break; continue; }
                            var v = ContentMode ? Token() : Value(); d[k.N] = v;
                        }
                        return d;
                    }
                    p++; var hex = new List<byte>(); int hi = -1;
                    while (p < b.Length && b[p] != '>') { int v = HexVal(b[p]); p++; if (v < 0) continue; if (hi < 0) hi = v; else { hex.Add((byte)(hi * 16 + v)); hi = -1; } }
                    if (hi >= 0) hex.Add((byte)(hi * 16)); p++; return hex.ToArray();
                }
                if (c == '[')
                {
                    p++; var l = new List<object>();
                    while (true) { Skip(); if (p >= b.Length) break; if (b[p] == ']') { p++; break; } var v = ContentMode ? Token() : Value(); if (v == null) break; l.Add(v); if (l.Count > 1000000) break; }
                    return l;
                }
                if (c == ']' || c == '>' || c == ')' || c == '{' || c == '}') { p++; return new Op { K = ((char)c).ToString() }; }
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.')
                {
                    int s = p; p++; while (p < b.Length && ((b[p] >= '0' && b[p] <= '9') || b[p] == '.')) p++;
                    double d; return double.TryParse(Encoding.ASCII.GetString(b, s, p - s), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0.0;
                }
                int ks = p; while (p < b.Length && !Ws(b[p]) && !Delim(b[p])) p++;
                if (p == ks) { p++; return new Op { K = ((char)c).ToString() }; }
                var kw = Encoding.ASCII.GetString(b, ks, p - ks);
                if (kw == "true") return true; if (kw == "false") return false; if (kw == "null") return new Op { K = "null" };
                if (ContentMode && kw == "BI") { SkipInlineImage(); return new Op { K = "EI" }; }
                return new Op { K = kw };
            }
            // an inline picture (BI ... ID <bytes> EI): skipped whole
            void SkipInlineImage()
            {
                while (p + 2 < b.Length && !(b[p] == 'I' && b[p + 1] == 'D' && Ws(b[p + 2]) && (p == 0 || Ws(b[p - 1])))) p++;
                p += 3;
                while (p + 2 < b.Length && !(Ws(b[p - 1]) && b[p] == 'E' && b[p + 1] == 'I' && (p + 2 >= b.Length || Ws(b[p + 2])))) p++;
                p = Math.Min(b.Length, p + 2);
            }
            static int HexVal(byte c) { return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1; }
            byte[] Literal()
            {
                p++; var o = new List<byte>(); int depth = 1;
                while (p < b.Length)
                {
                    byte c = b[p++];
                    if (c == '\\' && p < b.Length)
                    {
                        byte e = b[p++];
                        switch ((char)e)
                        {
                            case 'n': o.Add(10); break; case 'r': o.Add(13); break; case 't': o.Add(9); break; case 'b': o.Add(8); break; case 'f': o.Add(12); break;
                            case '\r': if (p < b.Length && b[p] == 10) p++; break;
                            case '\n': break;
                            default:
                                if (e >= '0' && e <= '7') { int v = e - '0'; for (int k = 0; k < 2 && p < b.Length && b[p] >= '0' && b[p] <= '7'; k++) v = v * 8 + (b[p++] - '0'); o.Add((byte)v); }
                                else o.Add(e);
                                break;
                        }
                        continue;
                    }
                    if (c == '(') depth++;
                    else if (c == ')') { if (--depth == 0) break; }
                    o.Add(c);
                }
                return o.ToArray();
            }
        }
    }
}
