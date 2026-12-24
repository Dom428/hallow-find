// Hallow Find 1.4 - the text inside documents, for the inside-files index: Word (.docx), Excel (.xlsx) and PowerPoint (.pptx) are zip
// files full of XML (read with System.IO.Compression and a plain XmlReader - no DTDs, no external entities), and PDF text through a
// small reader of its own (objects, object streams, Flate streams, the pages' fonts and their ToUnicode maps, the text operators).
// Nothing new to install, nothing runs: macros, embedded objects and pictures are never touched. Limits: encrypted PDFs, scanned
// PDFs (pictures of text) and text drawn in Form XObjects aren't read; fonts with no ToUnicode map fall back to Windows-1252.
// 1.6: OpenDocument (.odt / .ods / .odp: content.xml, the same XmlReader rules) and Word 97-2003 .doc / Excel 97-2003 .xls through a
// compound file reader (Cfb) that checks every offset, chain and size; encrypted files and Word 6/95, Excel 5/95 are left alone.
// 1.7: DocReaders.cs adds old PowerPoint (.ppt), the numbers in .xls cells, .rtf and .epub, and the limits every reader here keeps to: the
// time one document may take, what a zip may inflate to (counted, not taken from its headers), and how deep things may nest.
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
        public static readonly HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx", ".pptx", ".pdf", ".odt", ".ods", ".odp", ".doc", ".xls",   // 1.6: OpenDocument, old Word / Excel
            ".ppt", ".rtf", ".epub" };   // 1.7
        public const int Reader = 17;                             // 1.7: saved with the index - what an older version read worse (ReadBetter) is read again
        public static bool ReadBetter(string path, int sinceReader) { return sinceReader < 17 && string.Equals(Path.GetExtension(path ?? ""), ".xls", StringComparison.OrdinalIgnoreCase); }   // 1.7: .xls numbers
        public const int MaxMs = 60000;                           // the longest one document may take in the background (a search waits far less)
        public const int SizeFactor = 8;                         // documents are compressed: they may be this many times the text size cap
        public const int MaxChars = 2 * 1024 * 1024;              // the most text taken from one document
        const long MaxPart = 64L * 1024 * 1024;                   // the biggest XML part / inflated stream read (zip bombs stop here)
        public static bool IsDoc(string path) { var e = Path.GetExtension(path ?? ""); return e.Length > 0 && Exts.Contains(e); }

        // the document's text as lines (null = not readable: broken, encrypted, or not what its name says)
        public static List<string> Lines(string path, long maxBytes, int maxMs = MaxMs)
        {
            try
            {
                var fi = new FileInfo(path); if (!fi.Exists || fi.Length > maxBytes) return null;
                byte[] data; using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { data = new byte[fi.Length]; int n = 0; while (n < data.Length) { int got = f.Read(data, n, data.Length - n); if (got <= 0) break; n += got; } }
                return FromBytes(Path.GetExtension(path), data, maxMs);
            }
            catch { return null; }
        }
        public static List<string> FromBytes(string ext, byte[] data, int maxMs = MaxMs)
        {
            string text;
            DocTime.Start(maxMs);
            try
            {
                var e = ext.ToLowerInvariant();
                text = e == ".pdf" ? Pdf.Text(data) : e == ".odt" || e == ".ods" || e == ".odp" ? OpenDocument(data) : e == ".doc" ? OldOffice.WordText(data) : e == ".xls" ? OldOffice.XlsText(data) :
                    e == ".ppt" ? OldPpt.Text(data) : e == ".rtf" ? Rtf.Text(data) : e == ".epub" ? Epub.Text(data) : Office(e, data);
            }
            catch { return null; }
            finally { DocTime.Stop(); }
            if (text == null) return null;
            if (text.Length > MaxChars) text = text.Substring(0, MaxChars);
            return text.Split('\n').Select(l => Regex.Replace(l, "[ \t\r\f]+", " ").Trim()).Where(l => l.Length > 0).ToList();
        }

        // ---- Office Open XML: which parts hold the text, in reading order
        static string Office(string ext, byte[] data)
        {
            var lim = new ZipLimits();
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
                    var ss = zip.GetEntry("xl/sharedStrings.xml"); if (ss != null) sb.Append(XmlText(ss, "si", "t", null, lim));
                    foreach (var n in names.Where(n => Regex.IsMatch(n, @"^xl/worksheets/sheet\d+\.xml$", RegexOptions.IgnoreCase)).OrderBy(num))
                    { sb.Append('\n').Append(XmlText(zip.GetEntry(n), "row", "t", "v", lim)); if (sb.Length > MaxChars) break; }
                    return sb.ToString();
                }
                else return null;
                var all = new StringBuilder();
                foreach (var n in parts) { var e = zip.GetEntry(n); if (e == null) continue; all.Append(XmlText(e, para, text, null, lim)).Append('\n'); if (all.Length > MaxChars) break; }
                return parts.Count == 0 || zip.GetEntry(parts[0]) == null && ext == ".docx" ? null : all.ToString();
            }
        }
        // the text of every <textEl> (and <valueEl> of a cell that isn't a shared string), a new line after every <paraEl>; tabs and breaks
        static string XmlText(ZipArchiveEntry e, string paraEl, string textEl, string valueEl, ZipLimits lim)
        {
            if (e == null || e.Length > MaxPart) return "";
            var sb = new StringBuilder();
            using (var s = lim.Open(e))
            using (var r = XmlReader.Create(s, ZipLimits.Xml()))
            {
                bool sharedCell = false, moved = false;
                while (moved || r.Read())
                {
                    moved = false; ZipLimits.CheckDepth(r);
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

        // ---- 1.6: OpenDocument (.odt / .ods / .odp, what LibreOffice writes): a zip with the text in content.xml - paragraphs and
        // headings (text:p / text:h; in a spreadsheet each cell has its own), text:s = spaces, text:tab, text:line-break. Deleted
        // text kept for tracked changes is left out. Same plain XmlReader as above: no DTDs, nothing outside the file is fetched.
        static string OpenDocument(byte[] data)
        {
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
            {
                var e = zip.GetEntry("content.xml");
                if (e == null || e.Length > MaxPart) return null;
                var sb = new StringBuilder();
                using (var s = new ZipLimits().Open(e))
                using (var r = XmlReader.Create(s, ZipLimits.Xml()))
                {
                    bool inBody = false;
                    bool moved = false;
                    while (moved || r.Read())
                    {
                        moved = false; ZipLimits.CheckDepth(r);
                        if (r.NodeType == XmlNodeType.Element)
                        {
                            var ln = r.LocalName;
                            if (ln == "body") inBody = true;
                            else if (ln == "tracked-changes" || ln == "notes-configuration") { if (!r.IsEmptyElement) { ZipLimits.Skip(r); moved = !r.EOF; } continue; }
                            else if (ln == "s" || ln == "tab") sb.Append(' ');
                            else if (ln == "line-break") sb.Append('\n');
                        }
                        else if (r.NodeType == XmlNodeType.EndElement) { var ln = r.LocalName; if (ln == "p" || ln == "h") sb.Append('\n'); }
                        else if (inBody && (r.NodeType == XmlNodeType.Text || r.NodeType == XmlNodeType.CDATA || r.NodeType == XmlNodeType.SignificantWhitespace)) sb.Append(r.Value);
                        if (sb.Length > MaxChars) break;
                    }
                }
                return sb.ToString();
            }
        }
    }

    // ---- 1.6: old binary Word (.doc) and Excel (.xls) files - the Office 97-2003 formats. Both are "compound files" (a little FAT
    // file system inside one file, read by Cfb below). Only the text is read, and only in the plain cases: Word's main text through
    // its piece table (FIB -> CLX -> PlcPcd: each piece is 8-bit Windows-1252 or UTF-16), Excel's shared strings (SST + CONTINUE),
    // labels and sheet names (1.7: and the numbers, dates and formula results, row by row - XlsCells). Encrypted files, Word 6/95 and Excel 5/95 files, and anything that doesn't add up are skipped (null)
    // rather than guessed at; every offset and length is checked against the data first. Macros and embedded objects are never read.
    public static class OldOffice
    {
        static readonly Encoding Win1252 = Encoding.GetEncoding(1252);
        static int I32(byte[] b, int o) { return b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24; }
        static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }

        public static string WordText(byte[] data)
        {
            var cf = Cfb.Open(data); if (cf == null) return null;
            var wd = cf.Stream("WordDocument"); if (wd == null || wd.Length < 0x1AA) return null;
            if (U16(wd, 0) != 0xA5EC) return null;               // not a Word 97+ document (Word 6/95 has other values here)
            int flags = U16(wd, 0x0A);
            if ((flags & 0x0100) != 0) return null;               // fEncrypted (XOR-obfuscated or RC4 - either way not ours to read)
            if (U16(wd, 0x20) < 14 || U16(wd, 0x3E) < 22 || U16(wd, 0x98) < 0x5D) return null;   // csw / cslw / cbRgFcLcb: the FIB is shorter than Word 97's
            var table = cf.Stream((flags & 0x0200) != 0 ? "1Table" : "0Table"); if (table == null) return null;
            int ccpText = I32(wd, 0x4C);                          // characters in the main text (headers, notes ... come after it)
            int fcClx = I32(wd, 0x1A2), lcbClx = I32(wd, 0x1A6);
            if (ccpText < 0 || fcClx < 0 || lcbClx <= 0 || (long)fcClx + lcbClx > table.Length) return null;
            // the CLX: Prc blocks (formatting, skipped), then the Pcdt (0x02) with the piece table
            int p = fcClx, end = fcClx + lcbClx;
            while (p < end && table[p] == 0x01) { if (p + 3 > end) return null; p += 3 + U16(table, p + 1); }
            if (p + 5 > end || table[p] != 0x02) return null;
            int lcb = I32(table, p + 1); p += 5;
            if (lcb < 16 || (long)p + lcb > end || (lcb - 4) % 12 != 0) return null;
            int n = (lcb - 4) / 12;
            var sb = new StringBuilder(Math.Min(ccpText, DocText.MaxChars));
            for (int k = 0; k < n && sb.Length < ccpText && sb.Length < DocText.MaxChars; k++)
            {
                int cpA = I32(table, p + 4 * k), cpB = I32(table, p + 4 * (k + 1));
                if (cpA < 0 || cpB < cpA) return null;
                int pcd = p + 4 * (n + 1) + 8 * k;
                uint fcRaw = (uint)I32(table, pcd + 2);
                bool compressed = (fcRaw & 0x40000000) != 0; long fc = fcRaw & 0x3FFFFFFF;
                int count = Math.Min(cpB - cpA, ccpText - sb.Length);
                if (compressed)
                {
                    fc /= 2; if (fc + count > wd.Length) return null;
                    sb.Append(Win1252.GetString(wd, (int)fc, count));
                }
                else
                {
                    if (fc + 2L * count > wd.Length) return null;
                    sb.Append(Encoding.Unicode.GetString(wd, (int)fc, 2 * count));
                }
            }
            return CleanWord(sb.ToString());
        }
        // Word's special characters: paragraph / cell / line / page marks become new lines; a field's code (between 0x13 and 0x14)
        // is dropped, its shown result (0x14 .. 0x15) kept; other control characters go
        public static string CleanWord(string s)
        {
            var sb = new StringBuilder(s.Length); int fieldCode = 0;
            var depth = new Stack<bool>();   // per open field: still in its code part
            foreach (var c in s)
            {
                if (c == '\x13') { depth.Push(true); fieldCode++; continue; }
                if (c == '\x14') { if (depth.Count > 0 && depth.Peek()) { depth.Pop(); depth.Push(false); fieldCode--; } continue; }
                if (c == '\x15') { if (depth.Count > 0) { if (depth.Pop()) fieldCode--; } continue; }
                if (fieldCode > 0) continue;
                if (c == '\r' || c == '\x07' || c == '\x0B' || c == '\x0C' || c == '\n') sb.Append('\n');
                else if (c == '\t') sb.Append(' ');
                else if (c < ' ') continue;
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // Excel 97-2003: the Workbook stream is a list of records (type, length, data)
        public static string XlsText(byte[] data)
        {
            var cf = Cfb.Open(data); if (cf == null) return null;
            var wb = cf.Stream("Workbook"); if (wb == null) return null;   // ("Book" = Excel 5/95: not read)
            var sb = new StringBuilder(); int pos = 0; bool first = true;
            var cells = new XlsCells(); var charts = new Stack<bool>(); bool chart = false; int textRow = -1;   // textRow: a formula whose text comes in the next STRING record
            while (pos + 4 <= wb.Length && sb.Length < DocText.MaxChars && cells.Length < DocText.MaxChars)
            {
                DocTime.Check();
                int type = U16(wb, pos), len = U16(wb, pos + 2), body = pos + 4;
                if (body + len > wb.Length) break;
                if (first) { if (type != 0x0809 || len < 4 || U16(wb, body) != 0x0600) return null; first = false; }   // BOF, BIFF8
                if (type == 0x002F) return null;                   // FILEPASS: encrypted
                if (type == 0x0085 && len > 8) { int at = body + 6; string name; if (ShortString(wb, ref at, body + len, out name)) sb.Append(name).Append('\n'); }   // BOUNDSHEET: a sheet's name
                else if (type == 0x0204 && len > 8) { int at = body + 6; string v; if (LongString(wb, ref at, body + len, out v)) cells.Text(U16(wb, body), v); }   // LABEL
                // 1.7: the cells, with the formats their numbers are shown in (a chart's own copy of its numbers is left out)
                else if (type == 0x0809) { charts.Push(chart); chart = len >= 4 && U16(wb, body + 2) == 0x0020; if (!chart) cells.NewSheet(); }   // BOF
                else if (type == 0x000A) { if (charts.Count > 0) chart = charts.Pop(); }                                   // EOF
                else if (type == 0x0022 && len >= 2) cells.Date1904(U16(wb, body) == 1);                                    // DATEMODE
                else if (type == 0x00E0 && len >= 4) cells.Xf(U16(wb, body + 2));                                          // XF: which number format
                else if (type == 0x041E && len >= 5) { int at = body + 2; string v; if (LongString(wb, ref at, body + len, out v)) cells.Format(U16(wb, body), v); }   // FORMAT
                else if (chart) { }
                else if (type == 0x00FD && len >= 10) cells.Shared(U16(wb, body), I32(wb, body + 6));                       // LABELSST: a shared string
                else if (type == 0x0203 && len >= 14) cells.Number(U16(wb, body), U16(wb, body + 4), BitConverter.ToDouble(wb, body + 6));   // NUMBER
                else if (type == 0x027E && len >= 10) cells.Number(U16(wb, body), U16(wb, body + 4), XlsCells.Rk(I32(wb, body + 6)));       // RK
                else if (type == 0x00BD) { for (int at = body + 4; at + 6 <= body + len - 2; at += 6) cells.Number(U16(wb, body), U16(wb, at), XlsCells.Rk(I32(wb, at + 2))); }   // MULRK: several in a row
                else if (type == 0x0006 && len >= 14)                                                                      // FORMULA: its saved result
                {
                    textRow = -1;
                    if (U16(wb, body + 12) != 0xFFFF) cells.Number(U16(wb, body), U16(wb, body + 4), BitConverter.ToDouble(wb, body + 6));
                    else if (wb[body + 6] == 0) textRow = U16(wb, body);
                }
                else if (type == 0x0207 && textRow >= 0) { int at = body; string v; if (LongString(wb, ref at, body + len, out v)) cells.Text(textRow, v); textRow = -1; }   // STRING
                else if (type == 0x00FC)
                {
                    // SST: the shared strings - the record and the CONTINUE records after it are one run of bytes, except that a string
                    // whose characters go on in the next record starts that record with a fresh "16-bit?" flag byte
                    var segs = new List<KeyValuePair<int, int>> { new KeyValuePair<int, int>(body, len) };
                    int q = body + len;
                    while (q + 4 <= wb.Length && U16(wb, q) == 0x003C) { int l2 = U16(wb, q + 2); if (q + 4 + l2 > wb.Length) break; segs.Add(new KeyValuePair<int, int>(q + 4, l2)); q += 4 + l2; }
                    Sst(wb, segs, cells.Strings);
                    pos = q; continue;
                }
                pos = body + len;
            }
            return sb.Append(cells.All()).ToString();
        }
        // ShortXLUnicodeString: 1-byte length, flags, characters
        static bool ShortString(byte[] b, ref int at, int end, out string s)
        {
            s = null; if (at + 2 > end) return false;
            int cch = b[at], fl = b[at + 1]; at += 2;
            int bytes = (fl & 1) != 0 ? 2 * cch : cch; if (at + bytes > end) return false;
            s = (fl & 1) != 0 ? Encoding.Unicode.GetString(b, at, bytes) : Win1252.GetString(b, at, bytes); at += bytes; return true;
        }
        // XLUnicodeString: 2-byte length, flags, characters
        static bool LongString(byte[] b, ref int at, int end, out string s)
        {
            s = null; if (at + 3 > end) return false;
            int cch = U16(b, at), fl = b[at + 2]; at += 3;
            int bytes = (fl & 1) != 0 ? 2 * cch : cch; if (at + bytes > end) return false;
            s = (fl & 1) != 0 ? Encoding.Unicode.GetString(b, at, bytes) : Win1252.GetString(b, at, bytes); at += bytes; return true;
        }
        // reads the SST's strings (XLUnicodeRichExtendedString) across its records
        static void Sst(byte[] b, List<KeyValuePair<int, int>> segs, List<string> to)
        {
            int seg = 0, at = segs[0].Key, segEnd = segs[0].Key + segs[0].Value;
            Func<bool> nextSeg = () => { seg++; if (seg >= segs.Count) return false; at = segs[seg].Key; segEnd = at + segs[seg].Value; return true; };
            // n bytes of plain data (they may run on into the next record)
            Func<int, bool> skip = n => { while (n > 0) { int k = Math.Min(n, segEnd - at); at += k; n -= k; if (n > 0 && !nextSeg()) return false; } return true; };
            Func<int, int> rd = n => { int v = 0; for (int k = 0; k < n; k++) { if (at >= segEnd && !nextSeg()) return -1; v |= b[at++] << (8 * k); } return v; };
            if (rd(4) < 0) return; int unique = rd(4); if (unique < 0) return;
            for (int i = 0, total = 0; i < unique && total < DocText.MaxChars; i++)
            {
                int cch = rd(2), fl = rd(1); if (cch < 0 || fl < 0) return;
                int runs = 0, ext = 0;
                if ((fl & 8) != 0) { runs = rd(2); if (runs < 0) return; }
                if ((fl & 4) != 0) { ext = rd(4); if (ext < 0) return; }
                bool wide = (fl & 1) != 0; var chars = new StringBuilder(cch);
                while (chars.Length < cch)
                {
                    if (at >= segEnd) { if (!nextSeg()) return; wide = (b[at++] & 1) != 0; }   // continued in the next record: a new flag byte
                    int left = cch - chars.Length;
                    if (wide) { int k = Math.Min(left, (segEnd - at) / 2); if (k <= 0) return; chars.Append(Encoding.Unicode.GetString(b, at, 2 * k)); at += 2 * k; }
                    else { int k = Math.Min(left, segEnd - at); chars.Append(Win1252.GetString(b, at, k)); at += k; }
                }
                to.Add(chars.ToString()); total += cch + 1;
                if (!skip(4 * runs) || ext < 0 || !skip(ext)) return;
            }
        }
    }

    // ---- 1.6: a compound file (OLE structured storage) reader: header, FAT (with DIFAT), directory, mini stream. Read-only, from
    // memory; every sector chain is followed at most once per sector (no loops) and every stream is capped (Cfb.MaxStream).
    public sealed class Cfb
    {
        public const long MaxStream = 64L * 1024 * 1024;
        byte[] d; int shift, miniShift; uint cutoff; int[] fat, miniFat; byte[] mini;
        readonly Dictionary<string, KeyValuePair<int, long>> entries = new Dictionary<string, KeyValuePair<int, long>>(StringComparer.OrdinalIgnoreCase);
        const int EndOfChain = -2, FreeSect = -1;
        static int I32(byte[] b, long o) { return b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24; }

        public IEnumerable<string> Names { get { return entries.Keys; } }
        // null = not a compound file, or one that doesn't add up
        public static Cfb Open(byte[] data)
        {
            try
            {
                if (data == null || data.Length < 1024) return null;
                var sig = new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
                for (int i = 0; i < 8; i++) if (data[i] != sig[i]) return null;
                var c = new Cfb { d = data };
                c.shift = data[0x1E] | data[0x1F] << 8; c.miniShift = data[0x20] | data[0x21] << 8;
                if ((c.shift != 9 && c.shift != 12) || c.miniShift != 6) return null;
                int nFat = I32(data, 0x2C), firstDir = I32(data, 0x30), firstMiniFat = I32(data, 0x3C), nMiniFat = I32(data, 0x40), firstDifat = I32(data, 0x44), nDifat = I32(data, 0x48);
                c.cutoff = (uint)I32(data, 0x38); if (c.cutoff != 4096) return null;
                int sectors = (int)Math.Min(int.MaxValue, (data.Length >> c.shift));   // (the header is one sector's worth, so sectors 0 .. sectors-2 exist)
                if (nFat < 1 || nFat > sectors || nDifat < 0 || nDifat > sectors) return null;
                // the FAT's own sectors: 109 in the header, the rest in DIFAT sectors
                var fatSecs = new List<int>();
                for (int i = 0; i < 109 && fatSecs.Count < nFat; i++) fatSecs.Add(I32(data, 0x4C + 4 * i));
                int per = (1 << c.shift) / 4, ds = firstDifat; var seen = new HashSet<int>();
                while (fatSecs.Count < nFat && ds >= 0)
                {
                    if (!seen.Add(ds) || !c.Has(ds)) return null;
                    long o = c.Off(ds);
                    for (int i = 0; i < per - 1 && fatSecs.Count < nFat; i++) fatSecs.Add(I32(data, o + 4 * i));
                    ds = I32(data, o + 4 * (per - 1));
                }
                if (fatSecs.Count < nFat) return null;
                c.fat = new int[nFat * per];
                for (int k = 0; k < nFat; k++)
                {
                    if (!c.Has(fatSecs[k])) return null;
                    long o = c.Off(fatSecs[k]);
                    for (int i = 0; i < per; i++) c.fat[k * per + i] = I32(data, o + 4 * i);
                }
                // the directory: 128-byte entries; the root entry (0) holds the mini stream
                var dir = c.Chain(firstDir, long.MaxValue); if (dir == null || dir.Length < 128) return null;
                int rootStart = -1; long rootSize = 0;
                for (int e = 0; e + 128 <= dir.Length && e / 128 < 100000; e += 128)
                {
                    int nameLen = dir[e + 64] | dir[e + 65] << 8; byte type = dir[e + 66];
                    if (type == 0 || nameLen < 2 || nameLen > 64) continue;
                    var name = Encoding.Unicode.GetString(dir, e, nameLen - 2);
                    int start = I32(dir, e + 116); long size = (uint)I32(dir, e + 120);
                    if (c.shift == 12) size |= (long)(uint)I32(dir, e + 124) << 32;
                    if (type == 5) { rootStart = start; rootSize = size; continue; }
                    if (type == 2 && !c.entries.ContainsKey(name)) c.entries[name] = new KeyValuePair<int, long>(start, size);
                }
                if (nMiniFat > 0 && firstMiniFat >= 0)
                {
                    var mf = c.Chain(firstMiniFat, (long)nMiniFat << c.shift); if (mf == null) return null;
                    c.miniFat = new int[mf.Length / 4]; for (int i = 0; i < c.miniFat.Length; i++) c.miniFat[i] = I32(mf, 4 * i);
                    if (rootStart >= 0 && rootSize > 0) { c.mini = c.Chain(rootStart, rootSize); if (c.mini == null) return null; }
                }
                return c;
            }
            catch { return null; }
        }
        bool Has(int sec) { return sec >= 0 && ((long)sec + 2 << shift) <= d.Length; }
        long Off(int sec) { return (long)(sec + 1) << shift; }
        // a chain of big sectors, cut at `size` bytes (null = broken: loops, sectors outside the file, too big)
        byte[] Chain(int start, long size)
        {
            if (size > MaxStream && size != long.MaxValue) return null;
            var ms = new MemoryStream(); var seen = new HashSet<int>(); int s = start, ss = 1 << shift;
            while (s != EndOfChain)
            {
                if (s < 0 || s >= fat.Length || !Has(s) || !seen.Add(s)) return null;
                ms.Write(d, (int)Off(s), ss);
                if (ms.Length > MaxStream) return null;
                if (size != long.MaxValue && ms.Length >= size) break;
                s = fat[s];
            }
            var all = ms.ToArray();
            if (size == long.MaxValue) return all;
            if (all.Length < size) return null;
            if (all.Length > size) Array.Resize(ref all, (int)size);
            return all;
        }
        // a stream by name (null = not there, or broken)
        public byte[] Stream(string name)
        {
            KeyValuePair<int, long> e; if (!entries.TryGetValue(name, out e)) return null;
            if (e.Value > MaxStream) return null;
            if (e.Value >= cutoff) return Chain(e.Key, e.Value);
            if (e.Value == 0) return new byte[0];
            if (mini == null || miniFat == null) return null;
            var o = new byte[e.Value]; int s = e.Key, done = 0, ms = 1 << miniShift; var seen = new HashSet<int>();
            while (done < o.Length)
            {
                if (s < 0 || s >= miniFat.Length || !seen.Add(s)) return null;
                long at = (long)s << miniShift; int k = (int)Math.Min(ms, o.Length - done); if (at + k > mini.Length) return null;
                Array.Copy(mini, at, o, done, k); done += k;
                s = miniFat[s];
            }
            return o;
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
            if (Regex.IsMatch(Win1252.GetString(data), @"trailer\s*<<[^>]*/Encrypt", RegexOptions.Singleline, TimeSpan.FromSeconds(5))) return null;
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
                foreach (var cs in list.OfType<Stream>()) { var b = Decode(cs); if (b != null) { if (all.Count + (long)b.Length > MaxInflate) break; all.AddRange(b); all.Add((byte)'\n'); } }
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
            foreach (Match m in Regex.Matches(s, @"(?<![\d])(\d{1,8})\s+(\d{1,5})\s+obj\b", RegexOptions.None, TimeSpan.FromSeconds(10)))
            {
                try
                {
                    var lx = new Lexer(data, m.Index + m.Length);
                    var v = lx.Value();
                    var d = v as Dictionary<string, object>;
                    if (d != null && lx.PeekKeyword("stream")) v = new Stream { Dict = d, Raw = lx.StreamData(d, s) };
                    objs[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = v;
                }
                catch (TimeoutException) { throw; }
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
                catch (TimeoutException) { throw; }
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
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0) { DocTime.Check(); outp.Write(buf, 0, n); if (outp.Length > MaxInflate) break; }
                }
            }
            catch (TimeoutException) { throw; }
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
                        for (int i = 0; i + 2 < stack.Count && map.Count < 200000; i += 3)
                        {
                            DocTime.Check();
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
            readonly byte[] b; int p, depth; public bool ContentMode;
            const int MaxDepth = 64;   // 1.7: arrays inside arrays inside arrays ... would use up the stack (and take the app with it)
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
                DocTime.Check(); Skip(); if (p >= b.Length) return null;
                byte c = b[p];
                if (c == '/') { p++; var sb = new StringBuilder(); while (p < b.Length && !Ws(b[p]) && !Delim(b[p])) { if (b[p] == '#' && p + 2 < b.Length) { int h; if (int.TryParse(Encoding.ASCII.GetString(b, p + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h)) { sb.Append((char)h); p += 3; continue; } } sb.Append((char)b[p]); p++; } return new Name(sb.ToString()); }
                if (c == '(') return Literal();
                if (c == '<')
                {
                    if (p + 1 < b.Length && b[p + 1] == '<')
                    {
                        p += 2; var d = new Dictionary<string, object>(); if (++depth > MaxDepth) throw new InvalidDataException("nested too deep");
                        while (true)
                        {
                            Skip(); if (p >= b.Length) break;
                            if (b[p] == '>' && p + 1 < b.Length && b[p + 1] == '>') { p += 2; break; }
                            var k = Token() as Name; if (k == null) { if (p >= b.Length) break; continue; }
                            var v = ContentMode ? Token() : Value(); d[k.N] = v;
                        }
                        depth--;
                        return d;
                    }
                    p++; var hex = new List<byte>(); int hi = -1;
                    while (p < b.Length && b[p] != '>') { int v = HexVal(b[p]); p++; if (v < 0) continue; if (hi < 0) hi = v; else { hex.Add((byte)(hi * 16 + v)); hi = -1; } }
                    if (hi >= 0) hex.Add((byte)(hi * 16)); p++; return hex.ToArray();
                }
                if (c == '[')
                {
                    p++; var l = new List<object>(); if (++depth > MaxDepth) throw new InvalidDataException("nested too deep");
                    while (true) { Skip(); if (p >= b.Length) break; if (b[p] == ']') { p++; break; } var v = ContentMode ? Token() : Value(); if (v == null) break; l.Add(v); if (l.Count > 1000000) break; }
                    depth--;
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
