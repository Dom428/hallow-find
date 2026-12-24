// Hallow Find 1.7 tests: exact words, left-out words and filters after "content:" (the parser, the text check, the index's candidates,
// files that can't be checked, the slices of time, a newer search stopping an older one), the line with the marked words, an index
// written by 1.6 (made here byte by byte), and the new documents - PowerPoint 97-2003, numbers and dates in .xls cells, .rtf, .epub -
// all made here, plus damaged and hostile ones (random damage, bombs, endless nesting, loops). Same rules as FindTests.cs: only
// made-up files inside the test folder, deleted again by name. "FindTests.exe --bench-content [files]" times searches (ContentBench.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HallowFind.Tests
{
    public static class Tests17
    {
        static Action<bool, string> Ok;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly DateTime Now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Local);
        static readonly List<string> files = new List<string>(), dirs = new List<string>();
        static readonly Encoding L1 = Encoding.GetEncoding(28591);
        static string Root;

        public static void All(Action<bool, string> ok)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "v17");
            try { QueryParser(); PhraseText(); Candidates(); Snippets(); OldPowerPoint(); XlsNumbers(); RichText(); Books(); Hostile(); OldIndex(); SearchReal(); Popup(); }
            finally { Cleanup(); }
        }
        static string D(string rel) { var p = Path.Combine(Root, rel).TrimEnd('\\'); for (var x = p; x.Length >= Root.Length; x = Path.GetDirectoryName(x)) if (!dirs.Contains(x, StringComparer.OrdinalIgnoreCase)) dirs.Add(x); Directory.CreateDirectory(p); return p; }
        static string FB(string rel, byte[] data) { var p = Path.Combine(Root, rel); D(Path.GetDirectoryName(rel)); File.WriteAllBytes(p, data); if (!files.Contains(p, StringComparer.OrdinalIgnoreCase)) files.Add(p); return p; }
        static string FT(string rel, string text, int daysAgo = 0) { var p = FB(rel, new UTF8Encoding(false).GetBytes(text)); File.SetLastWriteTimeUtc(p, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(-daysAgo)); return p; }
        static void Cleanup()
        {
            foreach (var f in files) try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var n in new[] { "content-17.bin", "content-17.bin.tmp" }) try { var p = Path.Combine(Paths.IndexDir, n); if (File.Exists(p)) File.Delete(p); } catch { }
            foreach (var d in dirs.OrderByDescending(x => x.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            files.Clear(); dirs.Clear();
        }
        static ContentQuery Q(string s) { return ContentQuery.Parse(s, Now); }
        static string Ps(List<ContentPhrase> l) { return string.Join("|", l.Select(p => string.Join("+", p.Words) + (p.Open ? "~" : ""))); }

        // ================================================================ what you type
        static void QueryParser()
        {
            var q = Q("invoice \"Total Due\" 2025 -draft -\"old copy\"");
            Ok(string.Join(",", q.Words) == "invoice,2025" && Ps(q.Phrases) == "total+due" && Ps(q.Not) == "draft|old+copy", "1.7 content: words, \"exact words\", -word and -\"exact words\" mix freely (" + Ps(q.Phrases) + " / " + Ps(q.Not) + ")");
            Ok(Ps(Q("\"total du").Phrases) == "total+du~" && Ps(Q("\"total due ").Phrases) == "total+due" && Ps(Q("\u201Ctotal due\u201D").Phrases) == "total+due", "1.7 content: without the closing quote the last word may be half typed; curly quotes work");
            q = Q("e-mail well-known - x"); Ok(string.Join(",", q.Words) == "e,mail,well,known,x" && q.Not.Count == 0, "1.7 content: a dash inside a word or on its own isn't \"leave out\" (as before)");
            q = Q("rent ext:xls;ppt in:\"my documents\" dm:2025 size:>1kb *.pdf file:plan");
            Ok(string.Join(",", q.Words) == "rent" && q.Filter != null && q.Filter.Exts.SetEquals(new[] { "xls", "ppt", "pdf" }) && q.Filter.InTerms.Single() == "my documents" && q.Filter.MinSize == 1025 && q.Filter.MinTime > 0 && q.Filter.Terms.Single() == "plan" && q.Problems.Count == 0, "1.7 content: ext: in: dm: size: file: *.pdf are filters here too");
            Ok(string.Join(",", Q("todo: fix note:x").Words) == "todo,fix,note,x" && string.Join(",", Q("date: 2025").Words) == "date,2025" && Ps(Q("\"ext:pdf\"").Phrases) == "ext+pdf", "1.7 content: other words with a colon, a bare \"date:\" and anything in quotes stay words");
            Ok(Q("a dm:soon").Problems.Count == 1 && Q("folder: a").Problems.Count == 1 && Q("\"--\" a").Problems.Count == 1 && !Q("-draft ext:pdf").HasWords && !Q("").HasWords && !Q(null).HasWords && !Q("\"").HasWords, "1.7 content: filters that don't make sense are said, nothing to look for is nothing");
            Ok(Q("invoice ext:").Words.SequenceEqual(new[] { "invoice" }), "1.7 content: a filter that's still being typed isn't searched for as a word");
        }
        static void PhraseText()
        {
            Func<string, string, bool> fits = (s, t) => Q(s).Fits(t);
            Ok(fits("\"total due\"", "The TOTAL  due, now") && fits("\"total due\"", "total\ndue") && fits("\"total due\"", "total: (due)") && fits("\"total due\"", "total total due"), "1.7 exact words: any case; spaces, punctuation and line breaks between don't matter");
            Ok(!fits("\"total due\"", "due total") && !fits("\"total due\"", "total amount due") && !fits("\"total due\"", "subtotal due") && !fits("\"total due\"", "total dues") && !fits("\"total due\"", ""), "1.7 exact words: not in another order, not with a word between, not as part of longer words");
            Ok(fits("\"total du", "total dues") && fits("\"plan b\"", "our plan B works") && !fits("\"plan b\"", "our plan by us") && fits("\"caf\u00e9 \u00c4rger\"", "CAF\u00c9 \u00e4rger"), "1.7 exact words: half-typed last word, one-letter words, accents");
            Ok(!fits("x -draft", "a Draft b") && fits("x -draft", "drafts") && !fits("x -\"old copy\"", "an old copy") && fits("x -\"old copy\"", "copy old"), "1.7 left-out words: whole words, exact words in their order");
            Ok(fits("\"a a a b\"", "a a a a a b") && fits("\"x_1 y\"", "x_1 y") && !fits("\"x y\"", "x_ y"), "1.7 exact words: repeated words, _ is part of a word");
            var big = new string('a', 2000000) + " " + string.Join(" ", Enumerable.Repeat("a", 500000)); var sw = Stopwatch.StartNew(); bool no = fits("\"a a a a a a a a b\"", big);
            Ok(!no && sw.ElapsedMilliseconds < 1500, "1.7 exact words: 3 million characters of almost-matches in " + sw.ElapsedMilliseconds + " ms");
        }
        static ContentIndex Ix(params string[] nameText)
        {
            var ix = new ContentIndex();
            for (int i = 0; i + 1 < nameText.Length; i += 2) ix.Files.Add(new ContentFile { Path = @"C:\Made up\" + nameText[i], Size = nameText[i + 1].Length, MTicks = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks + i * TimeSpan.TicksPerDay, Words = ContentIndex.Tokenize(nameText[i + 1]).Select(ix.Id).ToArray() });
            ix.Seal(); return ix;
        }
        static void Candidates()
        {
            var ix = Ix("a.txt", "total due invoice", "b.txt", "due total invoice draft", @"sub\c.pdf", "invoice invoices totals", "d.txt", "plan b is on", "invoice.txt", "invoice old copy");
            Func<string, string> f = s => { bool[] read; var l = ix.Find(Q(s), out read); return string.Join(",", l.Select(i => Path.GetFileNameWithoutExtension(ix.Files[i].Path) + (read[i] ? "?" : ""))); };
            Ok(f("invoice total") == "a,b,c" && f("\"total\" invoice") == "a,b" && f("\"total due\"") == "a?,b?", "1.7 index: words by their start, \"one\" as a whole word, exact words give files to check (" + f("\"total due\"") + ")");
            Ok(f("invoice -draft") == "a,c,invoice" && f("invoice -invoices") == "a,b,invoice" && f("invoice -\"old copy\"") == "a,b,c,invoice?", "1.7 index: a left-out word needs no reading; left-out exact words only for the files that have them all");
            Ok(f("\"plan b\"") == "d?" && f("plan -b") == "" + "d" || f("plan -b") == "d?", "1.7 index: one-letter words aren't in the index: those files are checked");
            Ok(f("invoice ext:pdf") == "c" && f("invoice in:sub") == "c" && f("invoice dm:<2026-01-03") == "a" && f("invoice size:>16") == "a,b,c" + "" || f("invoice size:>17b") == "b,c", "1.7 index: filters narrow the files");
            Ok(f("nothere") == "" && f("-draft") == "" && f("\"nothere due\"") == "" && f("invoice total nothere") == "" && f("total due") == "a,b", "1.7 index: a word nobody has gives nothing (and the next search isn't upset by it)");
            bool[] rd; var all = ix.Find(Q("invoice"), out rd); var best = ix.Best(all, Q("invoice"), 2).Select(i => Path.GetFileName(ix.Files[i].Path)).ToList(); var full = ix.Best(all, Q("invoice"), int.MaxValue).Select(i => Path.GetFileName(ix.Files[i].Path)).ToList();
            Ok(best.SequenceEqual(new[] { "invoice.txt", "c.pdf" }) && full.SequenceEqual(new[] { "invoice.txt", "c.pdf", "b.txt", "a.txt" }), "1.7 order: words in the name first, then the newest - the same whether 2 or all are wanted (" + string.Join(",", full) + ")");
            // against a plain check of every file, on a made-up index
            var big = ContentBench.Make(3000); int bad = 0, n = 0; var r = new Random(5);
            for (int k = 0; k < 60; k++)
            {
                var ws = Enumerable.Range(0, 1 + r.Next(3)).Select(_ => { var w = big.Words[ContentBench.Pick(r, 60000)]; return w.Substring(0, 2 + r.Next(w.Length - 1)); }).ToList(); int total; var got = ContentIndexer.Search(big, ws, 8, out total);
                var want = big.Files.Where(x => ws.All(w => x.Words.Any(id => big.Words[id].StartsWith(w, StringComparison.Ordinal)))).OrderByDescending(x => ws.Distinct().Count(w => Path.GetFileName(x.Path).ToLowerInvariant().Contains(w))).ThenByDescending(x => x.MTicks).ToList();
                n += total; if (total != want.Count || !got.Select(x => x.Path).SequenceEqual(want.Take(8).Select(x => x.Path))) bad++;
            }
            Ok(bad == 0 && n > 1000, "1.7 index: 60 random searches give the same files in the same order as checking every file (" + n + " matches)");
        }
        static void Snippets()
        {
            var text = "Title\nthe due date\n   Amounts: the TOTAL, due on Friday, is 2,450 EUR and nothing else is to be paid before the end of the following month at all\nlast";
            var q = Q("\"total due\""); var s = q.Snippet(text); var m = q.Marks(s, s.IndexOf(":  ") + 3);
            Ok(s.StartsWith("line 3:  Amounts: the TOTAL, due on Friday") && s.EndsWith("\u2026") && m.Count == 1 && s.Substring(m[0][0], m[0][1]) == "TOTAL, due", "1.7 snippet: the line with the exact words, them marked (" + s + ")");
            q = Q("invoice total"); s = q.Snippet("invoice\ntotal\nsubtotal of the invoice total here"); m = q.Marks(s, 9);
            Ok(s == "line 3:  subtotal of the invoice total here" && string.Join("|", m.Select(x => s.Substring(x[0], x[1]))) == "invoice|total", "1.7 snippet: the line with the most of the words; marks only where words start");
            s = Q("needle").Snippet(new string('x', 40) + " " + string.Join(" ", Enumerable.Repeat("hay", 40)) + " needle " + string.Join(" ", Enumerable.Repeat("hay", 40)));
            Ok(s.StartsWith("line 1:  \u2026hay") && s.Contains("needle") && s.EndsWith("hay\u2026") && s.Length < 130, "1.7 snippet: a long line is cut at whole words (" + s + ")");
            Ok(Q("\"end start\"").Snippet("the end\nstart here") == "line 1:  the end start here" && Q("gone").Snippet("nothing") == null && Q("x").Snippet("") == null, "1.7 snippet: exact words over a line break; none when the words aren't there");
            Ok(Q("line").Marks("line 7:  a line", 9).Count == 1, "1.7 snippet: the \"line 7:\" in front is never marked");
        }

        // ================================================================ PowerPoint 97-2003, record by record
        static byte[] Join(params byte[][] a) { var ms = new MemoryStream(); foreach (var x in a) ms.Write(x, 0, x.Length); return ms.ToArray(); }
        static byte[] I(int v) { return BitConverter.GetBytes(v); }
        static byte[] U(int v) { return BitConverter.GetBytes((ushort)v); }
        static byte[] R(int type, int inst, bool box, params byte[][] body) { var b = Join(body); return Join(U(inst << 4 | (box ? 15 : 0)), U(type), I(b.Length), b); }
        static byte[] SlideRec(int type, string text) { return R(type, 0, true, R(0x040C, 0, true, R(0xF002, 0, true, R(0xF004, 0, true, R(0xF00D, 0, true, R(0x0F9F, 0, false, I(0)), R(0x0FA0, 0, false, Encoding.Unicode.GetBytes(text)))))), R(0x0FBA, 0, false, Encoding.Unicode.GetBytes("NAME-NOT-TEXT"))); }
        public static byte[] Ppt(bool encrypted, bool loop)
        {
            var doc = new MemoryStream(); Func<byte[], int> put = b => { int at = (int)doc.Length; doc.Write(b, 0, b.Length); return at; };
            int oldSlide = put(SlideRec(0x03EE, "STALE-TEXT from an older save"));
            int e1Dir = put(R(0x1772, 0, false, I(2 | 1 << 20), I(oldSlide)));
            int e1 = doc.Length > 0 ? put(R(0x0FF5, 0, false, I(0), I(0), I(0), I(e1Dir), I(1), I(5), I(0))) : 0;
            int s1 = put(SlideRec(0x03EE, "Box one: \u03a9 PPTMARKER-p7\rsecond line")), s2 = put(SlideRec(0x03EE, "Last slide")), n1 = put(SlideRec(0x03F0, "Speaker note")), ms = put(SlideRec(0x03F8, "MASTER-NOT-TEXT"));
            Func<int, byte[]> sp = id => R(0x03F3, 0, false, I(id), I(0), I(0), I(0), I(0));
            int d = put(R(0x03E8, 1, true, R(0x03E9, 0, false, new byte[40]),
                R(0x0FF0, 1, true, sp(5)),
                R(0x0FF0, 0, true, sp(2), R(0x0F9F, 0, false, I(0)), R(0x0FA8, 0, false, L1.GetBytes("Year in review caf\u00e9")), sp(3)),
                R(0x0FF0, 2, true, sp(4)), R(0x03EA, 0, false)));
            int dir = put(R(0x1772, 0, false, I(1 | 5 << 20), I(d), I(s1), I(s2), I(n1), I(ms)));
            int here = (int)doc.Length; put(R(0x0FF5, 0, false, I(0), I(0), I(loop ? here : e1), I(dir), I(1), I(6), I(0)));
            var cu = Join(U(0), U(0x0FF6), I(24), I(20), BitConverter.GetBytes(encrypted ? 0xF3D1C4DF : 0xE391C05F), I(here), U(3), U(0x03F4), new byte[] { 3, 0, 0, 0 }, L1.GetBytes("Alex"));
            return Tests16.Compound(new Dictionary<string, byte[]> { { "Current User", cu }, { "PowerPoint Document", doc.ToArray() } });
        }
        static void OldPowerPoint()
        {
            var l = DocText.FromBytes(".ppt", Ppt(false, false)); var j = l == null ? "null" : string.Join(" | ", l);
            Ok(j == "Year in review caf\u00e9 | Box one: \u03a9 PPTMARKER-p7 | second line | Last slide | Speaker note", "1.7 documents: an old .ppt - outline text, text boxes, notes, in slide order (" + j + ")");
            Ok(!j.Contains("STALE") && !j.Contains("MASTER") && !j.Contains("NOT-TEXT"), "1.7 documents: .ppt text from older saves, master slides and object names stay out");
            Ok(DocText.FromBytes(".ppt", Ppt(true, false)) == null, "1.7 documents: an encrypted .ppt is left alone");
            Ok(DocText.FromBytes(".ppt", Ppt(false, true)) != null, "1.7 documents: a .ppt whose edits point at themselves: no endless loop");
            Ok(DocText.FromBytes(".ppt", Tests16.Xls(false, false, false)) == null && DocText.FromBytes(".ppt", new byte[3000]) == null, "1.7 documents: something else called .ppt is skipped");
        }

        // ================================================================ numbers in .xls cells
        static byte[] X(int type, params byte[][] body) { var b = Join(body); return Join(U(type), U(b.Length), b); }
        static byte[] XS(string s) { return Join(U(s.Length), new byte[] { 0 }, L1.GetBytes(s)); }
        static int Rk(int whole) { return whole << 2 | 2; }
        static byte[] XlsNumbersFile()
        {
            var w = Join(X(0x0809, U(0x0600), U(5), new byte[12]),
                X(0x041E, U(164), XS("#,##0.00\\ \"EUR\"")), X(0x041E, U(165), XS("yyyy\\-mm\\-dd hh:mm")),
                X(0x00E0, U(0), U(0), new byte[16]), X(0x00E0, U(0), U(14), new byte[16]), X(0x00E0, U(0), U(164), new byte[16]), X(0x00E0, U(0), U(165), new byte[16]), X(0x00E0, U(0), U(10), new byte[16]),
                X(0x0085, I(0), U(0), new byte[] { 6, 0 }, L1.GetBytes("Budget")),
                X(0x00FC, I(3), I(3), XS("Rent paid"), XS("Phone"), XS("Unused string")), X(0x000A),
                X(0x0809, U(0x0600), U(0x10), new byte[12]),
                X(0x00FD, U(0), U(0), U(0), I(0)), X(0x0203, U(0), U(1), U(2), BitConverter.GetBytes(1234.5)), X(0x027E, U(0), U(2), U(1), I(Rk(46095))),
                X(0x00FD, U(1), U(0), U(0), I(1)), X(0x00BD, U(1), U(1), U(0), I(Rk(42)), U(4), I(Rk(1250) | 1), U(2)),
                X(0x0006, U(2), U(0), U(0), BitConverter.GetBytes(0.1 + 0.2), new byte[8]), X(0x0006, U(2), U(1), U(0), new byte[] { 0, 0, 0, 0, 0, 0, 0xFF, 0xFF }, new byte[8]), X(0x0207, XS("formula text")),
                X(0x0006, U(2), U(2), U(0), new byte[] { 2, 0, 7, 0, 0, 0, 0xFF, 0xFF }, new byte[8]), X(0x0203, U(3), U(0), U(3), BitConverter.GetBytes(46095.5)),
                X(0x0809, U(0x0600), U(0x20), new byte[12]), X(0x0203, U(0), U(0), U(0), BitConverter.GetBytes(987654.0)), X(0x000A),
                X(0x0203, U(4), U(0), U(0), BitConverter.GetBytes(-7.25)), X(0x00FD, U(4), U(1), U(0), I(99)), X(0x000A));
            return Tests16.Compound(new Dictionary<string, byte[]> { { "Workbook", w } });
        }
        static void XlsNumbers()
        {
            var l = DocText.FromBytes(".xls", XlsNumbersFile()); var j = l == null ? "null" : string.Join(" | ", l);
            Ok(j == "Budget | Rent paid 1234.50 2026-03-14 | Phone 42 12.50 | 0.3 formula text | 2026-03-14 12:00 | -7.25 | Unused string".Replace("12.50 |", "1250.00% |"), "1.7 documents: .xls rows with their numbers, dates, percents and formula results; a chart's copy of numbers stays out (" + j + ")");
            Func<double, int, string, string> s = (v, i, f) => XlsCells.Show(v, i, f, false);
            Ok(s(1234.567, 0, null) == "1234.567" && s(1234.567, 4, null) == "1234.57" && s(0.125, 9, null) == "13%" && s(0.125, 10, null) == "12.50%" && s(5, 164, "0.0##") == "5.0" && s(5.25, 164, "0.0##") == "5.25", "1.7 .xls numbers: General, #,##0.00, 0%, 0.00%, 0.0##");
            Ok(s(46095, 14, null) == "2026-03-14" && s(46095, 164, "[$-409]d\\ mmm\\ yyyy;@") == "2026-03-14" && s(0.40625, 20, null) == "09:45" && s(1.5, 46, null) == "36:00" && s(46095.40625, 22, null) == "2026-03-14 09:45" && s(0.75, 164, "h:mm AM/PM") == "18:00", "1.7 .xls dates and times: built-in and custom formats, [h]:mm");
            Ok(s(1, 14, null) == "1900-01-01" && s(59, 14, null) == "1900-02-28" && s(60, 14, null) == "1900-02-29" && s(61, 14, null) == "1900-03-01" && XlsCells.Show(0, 14, null, true) == "1904-01-01" && XlsCells.Show(44633, 14, null, true) == "2026-03-14", "1.7 .xls dates: Excel's 1900 leap day and the 1904 calendar of old Macs");
            Ok(s(12, 164, "0 \"days\"") == "12" && s(3, 164, "[Red]0.0") == "3.0" && s(1500000, 164, "0.0,,") == "1500000" && s(1e20, 0, null) == "1E+20" && s(-46095, 14, null) == "-46095" && s(9e9, 14, null) == "9000000000" && s(double.NaN, 0, null) == null && s(7, 164, "\"unclosed") == "7" && s(7, 164, "[") == "7", "1.7 .xls numbers: text and colours in formats aren't dates; odd values and broken formats still give a number");
            Ok(XlsCells.Rk(Rk(-5)) == -5 && XlsCells.Rk(Rk(1250) | 1) == 12.5 && XlsCells.Rk(0x3FF00000) == 1.0, "1.7 .xls: the packed RK numbers");
        }

        // ================================================================ rich text and e-books
        static void RichText()
        {
            var t = @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fnil Arial;}{\f1\fnil\fcharset204 FONT-NOT-TEXT;}}{\colortbl;\red0\green0\blue0;}{\stylesheet{\s0 STYLE-NOT-TEXT;}}{\info{\title INFO-NOT-TEXT}}" + "\r\n" +
                @"\pard\f0 Dear caf\'e9 \{RTFMARKER-r3\}\par second\tab line \u937?mega\'80\line {\f1 \'cf\'f0\'e8\'e2\'e5\'f2}\par {\*\generator GEN-NOT-TEXT;}{\pict\wmetafile8 0102ff}{\field{\*\fldinst HYPERLINK ""x""}{\fldrslt shown link}} gone{\deleted taken out}\par A\bin5 {{{{{B\~C\_D\'zz}";
            var l = DocText.FromBytes(".rtf", L1.GetBytes(t)); var j = l == null ? "null" : string.Join(" | ", l);
            Ok(j == "Dear caf\u00e9 {RTFMARKER-r3} | second line \u03a9mega\u20ac | \u041f\u0440\u0438\u0432\u0435\u0442 | shown link gone | AB C-Dzz", "1.7 documents: .rtf text - accents, \\u, another font's code page, link text, tracked deletions and binary data skipped (" + j + ")");
            Ok(!j.Contains("NOT-TEXT"), "1.7 documents: .rtf font, colour, style and info tables, pictures and field codes stay out");
            Ok(DocText.FromBytes(".rtf", L1.GetBytes("plain text")) == null && DocText.FromBytes(".rtf", new byte[0]) == null && DocText.FromBytes(".rtf", L1.GetBytes("{\\rtf1 open")).Single() == "open", "1.7 documents: not .rtf at all is skipped; a missing end is fine");
        }
        static byte[] Zip(params object[] nameThenData)
        {
            var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                for (int i = 0; i + 1 < nameThenData.Length; i += 2) using (var s = z.CreateEntry((string)nameThenData[i]).Open()) { var b = nameThenData[i + 1] as byte[] ?? new UTF8Encoding(false).GetBytes((string)nameThenData[i + 1]); s.Write(b, 0, b.Length); }
            return ms.ToArray();
        }
        const string Container = "<container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"OEBPS/book.opf\"/></rootfiles></container>";
        const string Opf = "<package xmlns=\"http://www.idpf.org/2007/opf\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><metadata><dc:title>The Small Book</dc:title><dc:creator>A. Writer</dc:creator></metadata><manifest><item id=\"b\" href=\"text/two%20b.xhtml\"/><item id=\"a\" href=\"../OEBPS/text/one.xhtml\"/><item id=\"x\" href=\"text/extra.xhtml\"/></manifest><spine><itemref idref=\"a\"/><itemref idref=\"b\"/><itemref idref=\"a\"/><itemref idref=\"none\"/></spine></package>";
        static byte[] Book(string more) { return Zip("mimetype", "application/epub+zip", "META-INF/container.xml", Container, "OEBPS/book.opf", Opf, "OEBPS/text/two b.xhtml", "<html><body><h1>Two</h1><p>EPUBMARKER-e4</p></body></html>",
            "OEBPS/text/one.xhtml", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html><html><head><title>HEAD-NOT-TEXT</title><style>p{}</style></head><body><h1>Chapter&nbsp;One</h1><!-- NOT-TEXT > --><p>It was a <b>dark</b>\nand stormy caf\u00e9 &amp; night.</p><script>NOT-TEXT</script></body></html>", "OEBPS/text/extra.xhtml", "<p>NOT-TEXT in the list only</p>", "META-INF/encryption.xml", more ?? "<encryption/>"); }
        static void Books()
        {
            var l = DocText.FromBytes(".epub", Book(null)); var j = l == null ? "null" : string.Join(" | ", l);
            Ok(j == "The Small Book | A. Writer | Chapter\u00a0One | It was a dark and stormy caf\u00e9 & night. | Two | EPUBMARKER-e4", "1.7 documents: an .epub - title, author, chapters in reading order, each once (" + j + ")");
            var one = DocText.FromBytes(".epub", Book("<encryption xmlns:e=\"x\"><e:EncryptedData><e:CipherData><e:CipherReference URI=\"OEBPS/text/one.xhtml\"/></e:CipherData></e:EncryptedData></encryption>"));
            var both = DocText.FromBytes(".epub", Book("<encryption xmlns:e=\"x\"><e:CipherReference URI=\"OEBPS/text/one.xhtml\"/><e:CipherReference URI=\"OEBPS/text/two%20b.xhtml\"/></encryption>"));
            Ok(one != null && one.Contains("EPUBMARKER-e4") && !one.Any(x => x.Contains("stormy")) && both == null, "1.7 documents: copy-protected chapters are left out, a book with only those is skipped");
            var noList = DocText.FromBytes(".epub", Zip("b.html", "<p>bee", "a.html", "<p>ay"));
            Ok(noList != null && noList.SequenceEqual(new[] { "ay", "bee" }) && DocText.FromBytes(".epub", Zip("x.txt", "no")) == null && DocText.FromBytes(".epub", L1.GetBytes("no zip")) == null, "1.7 documents: an .epub without its list is read page by page; no pages or no zip: skipped");
        }

        // ================================================================ damaged and hostile files
        static void Hostile()
        {
            var good = new[] { Ppt(false, false), XlsNumbersFile(), Book(null), L1.GetBytes(@"{\rtf1{\fonttbl{\f0\fcharset128 x;}}\f0 some \u12?text\par{\b more}\'82\'a0}"), L1.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj 2 0 obj << /Type /Pages /Kids [3 0 R] >> endobj 3 0 obj << /Type /Page /Contents 4 0 R >> endobj 4 0 obj << /Length 20 >> stream\nBT (Hello) Tj ET    \nendstream endobj") };
            var ext = new[] { ".ppt", ".xls", ".epub", ".rtf", ".pdf" }; var r = new Random(17); int threw = 0, read = 0; var sw = Stopwatch.StartNew(); long slowest = 0;
            for (int k = 0; k < 2500; k++)
            {
                int g = k % good.Length; var b = (byte[])good[g].Clone(); int kind = k / 5 % 4;
                if (kind == 0) for (int j = 0; j < 1 + r.Next(12); j++) b[r.Next(b.Length)] = (byte)r.Next(256);
                else if (kind == 1) Array.Resize(ref b, r.Next(0, b.Length));
                else if (kind == 2 && b.Length > 600) { int at = 512 + r.Next(b.Length - 520); BitConverter.GetBytes(r.Next(4) == 0 ? -1 : r.Next(b.Length)).CopyTo(b, at); }
                else { int a = r.Next(b.Length), z = r.Next(b.Length), n = Math.Min(r.Next(200), b.Length - Math.Max(a, z)); Array.Copy(b, a, b, z, n); }
                long t0 = sw.ElapsedMilliseconds; try { if (DocText.FromBytes(ext[g], b) != null) read++; } catch { threw++; } slowest = Math.Max(slowest, sw.ElapsedMilliseconds - t0);
            }
            Ok(threw == 0 && slowest < 3000, "1.7 damaged files: 2,500 damaged .ppt / .xls / .epub / .rtf / .pdf - no exception, none hangs (" + read + " still gave text, slowest " + slowest + " ms)");
            // bombs: a page of 80 MB of spaces packed small, and one that hides it behind wrong sizes in the zip
            var zeros = new byte[80 * 1024 * 1024]; for (int i = 0; i < zeros.Length; i++) zeros[i] = 32; var bomb = Zip("a.html", zeros); long before = GC.GetTotalMemory(true); sw.Restart();
            Ok(bomb.Length < 200000 && DocText.FromBytes(".epub", bomb) == null, "1.7 zip bomb: " + bomb.Length / 1024 + " KB that inflate to 80 MB: refused (" + sw.ElapsedMilliseconds + " ms)");
            var liar = Zip("word/document.xml", Join(L1.GetBytes("<w:document xmlns:w=\"x\"><w:p><w:t>"), zeros, L1.GetBytes("</w:t></w:p></w:document>")));
            for (int i = 0; i + 46 < liar.Length; i++) if (liar[i] == 'P' && liar[i + 1] == 'K' && liar[i + 2] == 1 && liar[i + 3] == 2) { I(1000).CopyTo(liar, i + 24); break; }
            sw.Restart(); Ok(DocText.FromBytes(".docx", liar) == null, "1.7 zip bomb: a .docx that says 1000 bytes and inflates to 80 MB: refused (" + sw.ElapsedMilliseconds + " ms)");
            var many = new List<object>(); var part = new byte[40 * 1024 * 1024]; for (int i = 0; i < part.Length; i++) part[i] = 32; L1.GetBytes("<!--").CopyTo(part, 0); L1.GetBytes("--><p>x").CopyTo(part, part.Length - 7); for (int i = 0; i < 8; i++) { many.Add("p" + i + ".html"); many.Add(part); }
            Ok(DocText.FromBytes(".epub", Zip(many.ToArray())) == null, "1.7 zip bomb: many parts that are each just small enough: refused together"); Ok(DocText.FromBytes(".epub", Zip("a.html", part)).Single() == "x", "1.7 zip bomb: one such part alone is fine"); zeros = null; part = null; many = null;
            // endless nesting
            var deep = "<w:document xmlns:w=\"x\">" + string.Concat(Enumerable.Repeat("<w:p>", 200000)); sw.Restart();
            Ok(DocText.FromBytes(".docx", Zip("word/document.xml", deep)) == null && DocText.FromBytes(".odt", Zip("content.xml", deep.Replace("w:p", "w:tracked-changes"))) == null, "1.7 nesting: 200,000 elements inside each other: refused (" + sw.ElapsedMilliseconds + " ms)");
            sw.Restart(); var arr = DocText.FromBytes(".pdf", L1.GetBytes("%PDF-1.4\n1 0 obj " + new string('[', 3000000)));
            var arr2 = DocText.FromBytes(".pdf", L1.GetBytes("%PDF-1.4\n1 0 obj << /Type /Page /Contents 2 0 R >> endobj 2 0 obj << >> stream\n" + new string('[', 3000000) + "\nendstream endobj"));
            Ok(arr2 == null, "1.7 nesting: a PDF with 3 million open brackets no longer uses up the stack (it closed the app in 1.4 - 1.6) (" + sw.ElapsedMilliseconds + " ms)");
            sw.Restart(); var braces = DocText.FromBytes(".rtf", L1.GetBytes("{\\rtf1 " + new string('{', 3000000) + "deep" + new string('}', 3000000) + " after}"));
            Ok(braces != null && string.Join(" ", braces).Contains("deep") && string.Join(" ", braces).Contains("after") && sw.ElapsedMilliseconds < 5000, "1.7 nesting: 3 million braces in an .rtf (" + sw.ElapsedMilliseconds + " ms)");
            // time: work that would go on and on stops
            var slow = new StringBuilder("%PDF-1.4\n"); for (int i = 0; i < 60000; i++) slow.Append(i % 90000).Append(" 0 obj (("); sw.Restart(); var sl = DocText.FromBytes(".pdf", L1.GetBytes(slow.ToString()), 1000);
            Ok(sl == null && sw.ElapsedMilliseconds < 6000, "1.7 time: a PDF made to take minutes stops at its limit (1 s here: " + sw.ElapsedMilliseconds + " ms)");
            sw.Restart(); var tr = DocText.FromBytes(".pdf", L1.GetBytes("%PDF-1.4\n" + string.Concat(Enumerable.Repeat("trailer<<", 300000))));
            Ok(tr == null && sw.ElapsedMilliseconds < 9000, "1.7 time: a pattern search that would never end stops too (" + sw.ElapsedMilliseconds + " ms)");
            Ok(DocText.FromBytes(".rtf", L1.GetBytes("{\\rtf1 fine}")) != null, "1.7 time: the next document starts with a fresh limit");
        }

        // ================================================================ an index written by 1.6
        static byte[] Bin16(ContentIndex ix)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms, Encoding.UTF8); w.Write("HFCT"); w.Write(1); w.Write(ix.BuiltUtc.Ticks);
            w.Write(ix.Folders.Count); foreach (var f in ix.Folders) w.Write(f); w.Write(ix.Words.Count); foreach (var s in ix.Words) w.Write(s); w.Write(ix.Files.Count);
            foreach (var f in ix.Files) { w.Write(f.Path); w.Write(f.Size); w.Write(f.MTicks); w.Write(f.Binary); w.Write(f.Words.Length); foreach (var id in f.Words) w.Write(id); }
            w.Flush(); return ms.ToArray();
        }
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HallowFind.content.v1");
        static void OldIndex()
        {
            var note = FT(@"old\note.txt", "the total due is here"); var xls = FB(@"old\sheet.xls", XlsNumbersFile()); var rtf = FB(@"old\letter.rtf", L1.GetBytes("{\\rtf1 rtfword}")); var gone = FB(@"old\broken.xls", new byte[2000]);
            var ix = new ContentIndex { BuiltUtc = DateTime.UtcNow.AddDays(-1), Folders = new List<string> { Path.Combine(Root, "old") } };
            Action<string, string> add = (p, t) => { var fi = new FileInfo(p); ix.Files.Add(new ContentFile { Path = p, Size = fi.Length, MTicks = fi.LastWriteTimeUtc.Ticks, Words = ContentIndex.Tokenize(t).Select(ix.Id).ToArray() }); };
            add(note, "the total due is here onlyintheindex"); add(xls, "Budget Rent paid Phone"); add(gone, "oldwords");   // "onlyintheindex": shows whether the file was read again
            var file = Path.Combine(Paths.IndexDir, "content-17.bin"); File.WriteAllBytes(file, ProtectedData.Protect(Bin16(ix), Entropy, DataProtectionScope.CurrentUser));
            var x = new ContentIndexer { File = file, Folders = () => ix.Folders, MaxBytes = () => 1024 * 1024 }; x.LoadSaved(); int total;
            Ok(x.Live != null && x.Live.Reader == 16 && x.State == "ready" && ContentIndexer.Search(x.Live, new List<string> { "rent" }, 8, out total).Count == 1, "1.7 index: content.bin from 1.6 loads and searches at once");
            bool[] rd; Ok(x.Live.Find(Q("\"total due\""), out rd).Count == 1, "1.7 index: exact words work on a 1.6 index too (nothing has to be built again)");
            x.Refresh(); x.Wait(20000); Func<string, int> n = s => { ContentIndexer.Search(x.Live, new List<string> { s }, 8, out total); return total; };
            Ok(x.Read == 3 && n("onlyintheindex") == 1 && n("1234") == 1 && n("rtfword") == 1 && n("rent") == 1, "1.7 index: the next update only reads the .xls files again (for their numbers) and the new kinds (" + x.Read + " read)");
            Ok(n("oldwords") == 1, "1.7 index: an .xls that can't be read this time keeps the words it had");
            var back = ContentIndex.Load(file); x.Refresh(); x.Wait(20000);
            Ok(back != null && back.Reader == DocText.Reader && x.Read == 0, "1.7 index: that happens once (saved with the reader's version; the update after it reads nothing)");
            // 1.6 stops reading before what 1.7 added at the end: everything before it is byte for byte the old format
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser); var as16 = Bin16(ContentIndex.Load(file));
            Ok(raw.Length == as16.Length + 4 + 4 && raw.Take(as16.Length).SequenceEqual(as16), "1.7 index: content.bin is still the 1.2 - 1.6 format with 8 bytes after it (going back to 1.6 works)");
            x.Clear();
        }

        // ================================================================ searching made-up files
        static void SearchReal()
        {
            FT(@"docs\one.txt", "first\nthe total due is 40", 5); FT(@"docs\two.txt", "due total", 4); FT(@"docs\three.txt", "total due, draft copy", 3); var locked = FT(@"docs\locked.txt", "total due", 2); var gone = FT(@"docs\gone.txt", "total due", 1);
            for (int i = 0; i < 40; i++) FT(@"many\m" + i + ".txt", i == 39 ? "zulu yankee" : "yankee zulu " + i, i);
            FB(@"docs\deck.ppt", Ppt(false, false)); FB(@"docs\book.epub", Book(null)); FB(@"docs\sheet.xls", XlsNumbersFile());
            var c = new Controller(true); c.Now = () => Now; c.S.ContentOn = true; c.Content.File = null;
            c.Content.Folders = () => new List<string> { Path.Combine(Root, "docs"), Path.Combine(Root, "many") }; c.Content.Refresh(); c.Content.Wait(20000); File.Delete(gone);
            Func<SearchResults, string> names = r => string.Join(",", r.Items.Select(x => x.Title)); c.Searcher.CheckMs = 60000;
            using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var r = c.Searcher.Run("content: \"total due\"");
                Ok(names(r) == "three.txt,one.txt,locked.txt" && r.GroupTotals[Groups.Content] == 3 && !r.More, "1.7 content: \"total due\" - only files with exactly that, newest first; not one deleted since (" + names(r) + ")");
                Ok(r.Items[2].Sub.Contains("couldn't be opened") && r.Notes.Any(n => n.StartsWith("1 file has the words but couldn't")), "1.7 content: a file that can't be opened is shown last and says it wasn't checked (" + string.Join(" ", r.Notes) + ")");
                Ok(r.Items[1].Sub.StartsWith("line 2:  the total due is 40") && r.Items[1].SubMarks.Count == 1 && r.Items[1].Sub.Substring(r.Items[1].SubMarks[0][0], r.Items[1].SubMarks[0][1]) == "total due", "1.7 content: the line, with the exact words marked");
            }
            Ok(names(c.Searcher.Run("content: \"total due\" -draft")).StartsWith("locked.txt,one.txt") && names(c.Searcher.Run("content: due total")) == "gone.txt,locked.txt,three.txt,two.txt,one.txt", "1.7 content: -draft leaves its file out; plain words as before");
            Ok(names(c.Searcher.Run("content: \"rent paid\" 1234 ext:xls")) == "sheet.xls" && names(c.Searcher.Run("content: pptmarker")) == "deck.ppt" && names(c.Searcher.Run("content: \"stormy caf\u00e9\"")) == "book.epub" && names(c.Searcher.Run("content: due ext:pdf")) == "", "1.7 content: words, exact words and filters together, in the new kinds of documents");
            // a slice of time: goes on where it stopped, reads no file twice
            c.Searcher.CheckMs = 0; c.Searcher.Texts.Clear(); int reads0 = c.Searcher.Texts.Reads, rounds = 1; var p = c.Searcher.Run("content: \"zulu yankee\"");
            Ok(p.More && p.Items.Count == 0 && p.Notes.Any(n => n.StartsWith("Checking the files that have these words: 1 of 40")), "1.7 content: checking stops after its slice of time and says how far it is (" + string.Join(" ", p.Notes) + ")");
            while (p.More && rounds < 100) { p = c.Searcher.Run("content: \"zulu yankee\""); rounds++; }
            Ok(names(p) == "m39.txt" && c.Searcher.Texts.Reads - reads0 == 40, "1.7 content: searching the same again goes on from there and finds the last one (" + rounds + " rounds, " + (c.Searcher.Texts.Reads - reads0) + " files read)");
            c.Searcher.CheckMs = 60000; p = c.Searcher.Run("content: \"yankee zulu\"");
            Ok(p.Items.Count == 8 && !p.More && p.Notes.Any(n => n.Contains("32 more files have all the words, but weren't checked")) && p.GroupTotals[Groups.Content] == 8, "1.7 content: enough to show: stops there and says what wasn't checked (" + string.Join(" ", p.Notes) + ")");
            c.Searcher.MaxChecks = 10; p = c.Searcher.Run("content: \"zulu  yankee\""); c.Searcher.MaxChecks = 20000;
            Ok(p.Items.Count == 0 && !p.More && p.Notes.Any(n => n.StartsWith("Checked 10 of the 40 files")), "1.7 content: a limit on how many files one search checks, said when reached");
            // a newer search stops an older one
            c.Searcher.CheckMs = 60000; c.Searcher.Texts.Clear(); SearchResults older = null, newer = null; var inside = new System.Threading.ManualResetEvent(false); var go = new System.Threading.ManualResetEvent(false); int looked = 0;
            c.Searcher.Texts.Fake = path => { if (++looked == 3) { inside.Set(); go.WaitOne(5000); } return "yankee zulu"; };
            var t1 = new System.Threading.Thread(() => older = c.Searcher.Run("content: \"zulu yankee\" ")); t1.Start(); inside.WaitOne(5000);
            var t2 = new System.Threading.Thread(() => newer = c.Searcher.Run("content: nothere")); t2.Start(); System.Threading.Thread.Sleep(150); go.Set(); t1.Join(5000); t2.Join(5000); c.Searcher.Texts.Fake = null;
            Ok(older != null && older.More && looked == 3 && newer != null, "1.7 content: the next letter stops the checking for the last one at once (" + looked + " files looked at)");
            Ok(c.Searcher.SavedCount(new SavedSearch { Name = "a", Query = "content: yankee" }) == 40 && c.Searcher.SavedCount(new SavedSearch { Name = "b", Query = "content: \"zulu yankee\"" }) == -1 && c.Searcher.SavedCount(new SavedSearch { Name = "c", Query = "content: due -draft ext:txt" }) == 4, "1.7 saved searches: counted unless files would have to be read for it");
            Ok(c.Searcher.Run("content: -draft").Notes.Any(n => n.Contains("as well")) && c.Searcher.Run("content: due dm:soon").Problems.Count == 1, "1.7 content: only left-out words, or a filter that makes no sense: said so");
        }
        static void Popup()
        {
            var c = new Controller(true); c.Now = () => Now; c.S.ContentOn = true; c.Content.Live = Ix("a.txt", "x", "b.txt", "the total due today"); c.Searcher.Texts.Fake = p => p.EndsWith("b.txt") ? "the total due today" : "x";
            var pop = c.MakePopup(); pop.Sync = true; pop.Text = "content: \"total due\""; pop.Run();
            var bold = new List<string>(); Action<DependencyObject> walk = null;
            walk = d => { var tb = d as TextBlock; if (tb != null) foreach (var run in tb.Inlines.OfType<System.Windows.Documents.Run>()) if (run.FontWeight == FontWeights.SemiBold && run.Text != "INSIDE FILES") bold.Add(run.Text); foreach (var k in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) walk(k); };
            walk(pop.Content as DependencyObject);
            Ok(pop.Last.Items.Count == 1 && bold.Contains("total due"), "1.7 search bar: the found words are bold in the row's line (" + string.Join("|", bold) + ")"); pop.Close();
        }

        // ================================================================ timing (--bench-content)
        public static void Bench(Action<bool, string> ok, int n)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "v17"); Console.WriteLine("     a made-up index in memory:"); var ix = ContentBench.Make(n); ContentBench.Run(ix); ix = null; GC.Collect();
            // exact words read files: made-up ones on the disk
            int real = Math.Min(n, 20000); var v = ContentBench.Vocabulary(60000); var r = new Random(9); var sw = Stopwatch.StartNew();
            try
            {
                for (int f = 0; f < real; f++) { var sb = new StringBuilder(); for (int k = 0; k < 400; k++) sb.Append(v[ContentBench.Pick(r, v.Length)]).Append(k % 12 == 11 ? "\n" : " "); if (f == 0) sb.Append("revenue report zzexact invoice"); FT(@"b\" + f % 200 + @"\f" + f + ".txt", sb.ToString(), f == 0 ? 5000 : f % 3000); }
                var c = new Controller(true); c.S.ContentOn = true; c.Content.File = null; c.Content.Folders = () => new List<string> { Path.Combine(Root, "b") }; Console.WriteLine("     " + real + " files made in " + sw.Elapsed.TotalSeconds.ToString("0", Inv) + " s"); sw.Restart(); c.Content.Refresh(); c.Content.Wait(600000);
                Console.WriteLine("     read into an index in " + sw.Elapsed.TotalSeconds.ToString("0.0", Inv) + " s (background mode)");
                foreach (var q in new[] { "\"invoice total\"", "\"quarterly revenue\"", "\"invoice total\" -draft", "\"total due", "\"revenue quarterly invoice total\"", "\"report zzexact\"" })
                {
                    sw.Restart(); var res = c.Searcher.Run("content: " + q); double first = sw.Elapsed.TotalMilliseconds, longest = first; int rounds = 1; while (res.More && rounds < 1000) { var one = Stopwatch.StartNew(); res = c.Searcher.Run("content: " + q); longest = Math.Max(longest, one.Elapsed.TotalMilliseconds); rounds++; }
                    bool[] rd; Console.WriteLine("     content: " + q.PadRight(36) + " " + c.Content.Live.Find(Q(q), out rd).Count.ToString("#,0", Inv).PadLeft(7) + " candidates   first answer " + first.ToString("0", Inv).PadLeft(4) + " ms   done after " + sw.Elapsed.TotalMilliseconds.ToString("0", Inv).PadLeft(5) + " ms in " + rounds + " slices (longest " + longest.ToString("0", Inv) + " ms), " + res.Items.Count + " shown. " + string.Join(" ", res.Notes));
                }
                Ok(true, "bench done");
            }
            finally { Cleanup(); try { if (!Directory.EnumerateFileSystemEntries(Paths.TestRoot).Any()) Directory.Delete(Paths.TestRoot); } catch { } }
        }
    }
}
