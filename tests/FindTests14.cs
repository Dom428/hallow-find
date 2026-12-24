// Hallow Find 1.4 tests: the text inside documents (.docx / .xlsx / .pptx made here with System.IO.Compression, PDFs built here byte by
// byte - plain, Flate-compressed with a Type0 font and a ToUnicode map inside an object stream, and an encrypted one that must be left
// alone) and in the inside-files index; saved searches (name, replace, pin, delete after asking, order, limits) and recent searches;
// the search bar's save strip, Enter on a saved / recent search, the settings window's Saved searches page, old settings / history files,
// and status (counts only). Same rules as FindTests.cs: only made-up files inside the test folder, nothing is launched, and every file
// and folder made here is deleted again by name - never a recursive delete.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace HallowFind.Tests
{
    public static class Tests14
    {
        static Action<bool, string> Ok;
        static readonly List<string> files = new List<string>(), dirs = new List<string>();
        static string Root;

        public static void All(Action<bool, string> ok)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "v14");
            try { Office(); Pdfs(); DocIndexer(); SavedStore(); SearcherGroups(); PopupSaving(); MainPage(); OldFiles(); }
            finally { Cleanup(); }
        }
        static string D(string rel) { var p = Path.Combine(Root, rel).TrimEnd('\\'); for (var x = p; x.Length > Paths.TestRoot.Length; x = Path.GetDirectoryName(x)) if (!dirs.Contains(x)) dirs.Add(x); Directory.CreateDirectory(p); return p; }
        static string FB(string rel, byte[] data) { var p = Path.Combine(Root, rel); D(Path.GetDirectoryName(rel)); File.WriteAllBytes(p, data); if (!files.Contains(p)) files.Add(p); return p; }
        static void Cleanup()
        {
            foreach (var f in files) try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var n in new[] { "content-14.bin", "content-14.bin.tmp", "history-14.json", "history-14.json.tmp" })
                try { var p = Path.Combine(Paths.IndexDir, n); if (File.Exists(p)) File.Delete(p); } catch { }
            foreach (var d in dirs.OrderByDescending(x => x.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }

        // ---------------- made-up documents
        static byte[] Zip(params string[] nameThenXml)
        {
            var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                for (int i = 0; i + 1 < nameThenXml.Length; i += 2)
                    using (var w = new StreamWriter(z.CreateEntry(nameThenXml[i]).Open(), new UTF8Encoding(false))) w.Write(nameThenXml[i + 1]);
            return ms.ToArray();
        }
        const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        const string A = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";
        const string X = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        static byte[] Docx() { return Zip("[Content_Types].xml", "<Types/>", "word/document.xml", "<w:document " + W + "><w:body><w:p><w:r><w:t>Quarterly</w:t></w:r><w:r><w:t xml:space=\"preserve\"> report</w:t></w:r></w:p><w:p><w:r><w:t>Revenue</w:t><w:tab/><w:t>grew</w:t><w:br/><w:t>WORDMARKER-d4</w:t></w:r></w:p></w:body></w:document>", "word/header1.xml", "<w:hdr " + W + "><w:p><w:r><w:t>HEADERMARKER-h2</w:t></w:r></w:p></w:hdr>"); }
        static byte[] Xlsx() { return Zip("xl/sharedStrings.xml", "<sst " + X + "><si><t>Month</t></si><si><r><t>Reve</t></r><r><t>nue</t></r></si><si><t>SHEETMARKER-s9</t></si></sst>", "xl/worksheets/sheet1.xml", "<worksheet " + X + "><sheetData><row><c t=\"s\"><v>0</v></c><c t=\"s\"><v>1</v></c></row><row><c t=\"inlineStr\"><is><t>INLINEMARKER-i5</t></is></c><c><v>4200</v></c></row></sheetData></worksheet>"); }
        static byte[] Pptx() { return Zip("ppt/slides/slide10.xml", "<p:sld " + A + "><a:p><a:r><a:t>Tenth slide</a:t></a:r></a:p></p:sld>", "ppt/slides/slide2.xml", "<p:sld " + A + "><a:p><a:r><a:t>Second</a:t></a:r><a:r><a:t> slide SLIDEMARKER-p3</a:t></a:r></a:p></p:sld>", "ppt/notesSlides/notesSlide1.xml", "<p:notes " + A + "><a:p><a:r><a:t>NOTESMARKER-n8</a:t></a:r></a:p></p:notes>"); }
        static void Office()
        {
            var d = DocText.FromBytes(".docx", Docx());
            Ok(d != null && d.Contains("Quarterly report") && d.Contains("Revenue grew") && d.Contains("WORDMARKER-d4") && d.Contains("HEADERMARKER-h2"), "documents: a .docx's paragraphs, runs, tabs, breaks and headers (" + (d == null ? "null" : string.Join(" | ", d)) + ")");
            var x = DocText.FromBytes(".xlsx", Xlsx());
            var xs = x == null ? "" : string.Join(" | ", x);
            Ok(xs.Contains("Revenue") && xs.Contains("SHEETMARKER-s9") && xs.Contains("INLINEMARKER-i5") && xs.Contains("4200") && !xs.Contains(" 0 ") && !xs.Contains(" 1 "), "documents: an .xlsx's shared strings (rich runs joined), inline strings and numbers - not the string indexes (" + xs + ")");
            var p = DocText.FromBytes(".pptx", Pptx());
            Ok(p != null && p.IndexOf("Second slide SLIDEMARKER-p3") >= 0 && p.IndexOf("Second slide SLIDEMARKER-p3") < p.IndexOf("Tenth slide") && p.Contains("NOTESMARKER-n8"), "documents: a .pptx's slides in number order (2 before 10) and the notes");
            Ok(DocText.FromBytes(".docx", Encoding.ASCII.GetBytes("not a zip at all")) == null && DocText.FromBytes(".docx", Zip("other.xml", "<x/>")) == null, "documents: a broken or empty .docx gives nothing (no exception)");
            var dtd = DocText.FromBytes(".docx", Zip("word/document.xml", "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><w:document " + W + "><w:body><w:p><w:r><w:t>&e;</w:t></w:r></w:p></w:body></w:document>"));
            Ok(dtd == null || !string.Join(" ", dtd).Contains("fonts"), "documents: DTDs / external entities are refused (nothing outside the file is read)");
            Ok(Updater.Pretty(new Version(1, 4)) == "1.4" && Updater.Pretty(new Version(1, 4, 1)) == "1.4.1" && Updater.Pretty(new Version(1, 4, 0)) == "1.4" && Updater.Pretty(new Version(1, 4, 0, 0)) == "1.4", "update text: v1.4, v1.4.1 for a patch release, v1.4 for 1.4.0");
            Ok(DocText.IsDoc(@"C:\a\b.DOCX") && DocText.IsDoc("x.pdf") && DocText.IsDoc("x.doc") && !DocText.IsDoc("x.pub") && !DocText.IsDoc("x.txt"), "documents: .docx .xlsx .pptx .pdf (1.6: and .odt .ods .odp .doc .xls; 1.7: and .ppt .rtf .epub)");
            Ok(ContentIndexer.Wanted(@"C:\a\r.docx", 5000, 1024) && !ContentIndexer.Wanted(@"C:\a\r.docx", 1024 * DocText.SizeFactor + 1, 1024) && !ContentIndexer.Wanted(@"C:\a\r.txt", 5000, 1024), "inside files: documents may be " + DocText.SizeFactor + "x the size cap (they're compressed); text files keep the cap");
        }

        // ---------------- made-up PDFs
        static byte[] Zlib(byte[] raw)
        {
            var ms = new MemoryStream(); ms.WriteByte(0x78); ms.WriteByte(0x9C);
            using (var ds = new DeflateStream(ms, CompressionMode.Compress, true)) ds.Write(raw, 0, raw.Length);
            uint a = 1, b = 0; foreach (var x in raw) { a = (a + x) % 65521; b = (b + a) % 65521; }
            uint ad = (b << 16) | a; ms.WriteByte((byte)(ad >> 24)); ms.WriteByte((byte)(ad >> 16)); ms.WriteByte((byte)(ad >> 8)); ms.WriteByte((byte)ad);
            return ms.ToArray();
        }
        static readonly Encoding L1 = Encoding.GetEncoding(28591);
        // objects: (number, dictionary text, stream bytes or null)
        static byte[] PdfFile(string trailer, params object[] objs)
        {
            var ms = new MemoryStream(); Action<string> put = s => { var b = L1.GetBytes(s); ms.Write(b, 0, b.Length); };
            put("%PDF-1.5\n%\xE2\xE3\xCF\xD3\n");
            for (int i = 0; i + 2 < objs.Length; i += 3)
            {
                put(objs[i] + " 0 obj\n" + objs[i + 1]);
                var data = objs[i + 2] as byte[];
                if (data != null) { put("\nstream\n"); ms.Write(data, 0, data.Length); put("\nendstream"); }
                put("\nendobj\n");
            }
            put("trailer\n" + trailer + "\n%%EOF\n");
            return ms.ToArray();
        }
        static string Hex2(string s) { return string.Concat(s.Select(ch => ch == ' ' ? "0020" : ((int)(ch - 'a' + 1)).ToString("X4"))); }
        static void Pdfs()
        {
            var content1 = L1.GetBytes("BT /F1 12 Tf 72 720 Td (Hello \\(PDF\\) world) Tj 0 -14 Td [(Invo) -20 (ice) -300 (total)] TJ T* (caf\\351 PDFMARKER-a1) Tj ET\n" +
                "BI /W 2 /H 2 /BPC 8 /CS /G ID \x01\x02\x03\x04 EI\nBT /F1 12 Tf (after the picture) Tj ET");
            var plain = PdfFile("<< /Root 1 0 R >>",
                1, "<< /Type /Catalog /Pages 2 0 R >>", null,
                2, "<< /Type /Pages /Kids [3 0 R] /Count 1 /Resources << /Font << /F1 4 0 R >> >> >>", null,
                3, "<< /Type /Page /Parent 2 0 R /Contents 5 0 R >>", null,
                4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>", null,
                5, "<< /Length " + content1.Length + " >>", content1);
            var t = Pdf.Text(plain) ?? "";
            Ok(t.Contains("Hello (PDF) world") && t.Contains("Invoice total") && t.Contains("café PDFMARKER-a1") && t.Contains("after the picture"), "PDF: Tj / TJ (kerning joined, wide gaps a space), escapes, Windows-1252, inline pictures skipped, inherited resources (" + t.Replace("\n", " | ").Trim() + ")");
            var lines = DocText.FromBytes(".pdf", plain);
            Ok(lines != null && lines.Any(l => l.Contains("Hello (PDF) world")) && lines.Any(l => l.Contains("Invoice total")), "PDF: a new line for each line of text (Td down, T*)");

            // compressed: a Type0 font whose two-byte codes only make sense through its ToUnicode map, the font inside an object stream
            var cmap = L1.GetBytes("/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n1 begincodespacerange <0000> <FFFF> endcodespacerange\n1 beginbfchar <0020> <0020> endbfchar\n1 beginbfrange <0001> <001A> <0061> endbfrange\nendcmap end end");
            var content2 = Zlib(L1.GetBytes("BT /F2 10 Tf 50 700 Td <" + Hex2("quarterly revenue") + "> Tj 0 -12 Td [<" + Hex2("hidden") + "> -500 <" + Hex2("glyphs") + ">] TJ ET"));
            var header = "6 0 "; // one object at offset 0 after /First
            var objStm = Zlib(L1.GetBytes(header).Concat(L1.GetBytes("<< /Type /Font /Subtype /Type0 /BaseFont /ABCDEF+Made /Encoding /Identity-H /ToUnicode 8 0 R >>")).ToArray());
            var packed = PdfFile("<< /Root 1 0 R >>",
                1, "<< /Type /Catalog /Pages 2 0 R >>", null,
                2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", null,
                3, "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F2 6 0 R >> >> /Contents [5 0 R] >>", null,
                5, "<< /Length " + content2.Length + " /Filter /FlateDecode >>", content2,
                7, "<< /Type /ObjStm /N 1 /First " + header.Length + " /Filter /FlateDecode /Length " + objStm.Length + " >>", objStm,
                8, "<< /Length " + cmap.Length + " >>", cmap);
            var t2 = Pdf.Text(packed) ?? "";
            Ok(t2.Contains("quarterly revenue") && t2.Contains("hidden glyphs"), "PDF: Flate streams, an object stream, a Type0 font decoded through its ToUnicode map (" + t2.Replace("\n", " | ").Trim() + ")");

            var nomap = PdfFile("<< /Root 1 0 R >>", 1, "<< /Type /Catalog /Pages 2 0 R >>", null, 2, "<< /Type /Pages /Kids [3 0 R] >>", null,
                3, "<< /Type /Page /Resources << /Font << /F2 4 0 R >> >> /Contents 5 0 R >>", null, 4, "<< /Type /Font /Subtype /Type0 >>", null,
                5, "<< >>", L1.GetBytes("BT /F2 9 Tf <00410042> Tj ET"));
            Ok((Pdf.Text(nomap) ?? "x").Trim().Length == 0, "PDF: two-byte glyph codes with no map give no made-up letters");
            var enc = PdfFile("<< /Root 1 0 R /Encrypt 9 0 R >>", 1, "<< /Type /Catalog /Pages 2 0 R >>", null, 2, "<< /Type /Pages /Kids [3 0 R] >>", null,
                3, "<< /Type /Page /Contents 5 0 R >>", null, 5, "<< >>", L1.GetBytes("BT (SECRETMARKER) Tj ET"), 9, "<< /Filter /Standard /V 2 >>", null);
            Ok(DocText.FromBytes(".pdf", enc) == null, "PDF: an encrypted PDF is left alone");
            Ok(DocText.FromBytes(".pdf", Encoding.ASCII.GetBytes("hello, not a pdf")) == null && Pdf.Text(new byte[3]) == null, "PDF: not a PDF -> nothing");
            var cut = new byte[packed.Length * 2 / 3]; Array.Copy(packed, cut, cut.Length);
            string err = null; try { DocText.FromBytes(".pdf", cut); } catch (Exception e) { err = e.Message; }
            Ok(err == null, "PDF: a truncated file doesn't throw");
            pdfPlain = plain; pdfPacked = packed;
        }
        static byte[] pdfPlain, pdfPacked;

        // ---------------- documents in the background indexer, on files in the test folder
        static void DocIndexer()
        {
            FB(@"docs\report.docx", Docx()); FB(@"docs\sheet.xlsx", Xlsx()); FB(@"docs\deck.pptx", Pptx());
            FB(@"docs\plain.pdf", pdfPlain); FB(@"docs\packed.pdf", pdfPacked);
            FB(@"docs\broken.docx", Encoding.ASCII.GetBytes("PK this is not really a zip"));
            var big = new List<byte>(pdfPlain); big.AddRange(L1.GetBytes("%" + new string('p', 1024 * DocText.SizeFactor) + "\n")); FB(@"docs\big.pdf", big.ToArray());
            var x = new ContentIndexer { File = Path.Combine(Paths.IndexDir, "content-14.bin"), Folders = () => new List<string> { Path.Combine(Root, "docs") }, MaxBytes = () => 1024 };
            x.Refresh();
            Ok(x.Wait(20000) && x.State == "ready" && x.Live != null, "inside files: the indexer reads documents (and finishes)");
            int total;
            Func<string, string> find = q => string.Join(",", ContentIndexer.Search(x.Live, ContentIndex.QueryWords(q), 10, out total).Select(f => Path.GetFileName(f.Path)).OrderBy(n => n));
            Ok(find("wordmarker") == "report.docx" && find("headermarker") == "report.docx" && find("sheetmarker") == "sheet.xlsx" && find("inlinemarker") == "sheet.xlsx" && find("slidemarker") == "deck.pptx" && find("notesmarker") == "deck.pptx", "content: finds words in Word, Excel and PowerPoint files");
            Ok(find("pdfmarker") == "plain.pdf" && find("quarterly hidden glyphs") == "packed.pdf", "content: finds words in PDFs (" + find("pdfmarker") + " / " + find("quarterly hidden glyphs") + ")");
            var broken = x.Live.Files.FirstOrDefault(f => f.Path.EndsWith("broken.docx"));
            Ok(broken != null && broken.Binary && !x.Live.Files.Any(f => f.Path.EndsWith("big.pdf")), "a broken document is marked (not read again until it changes); one over " + DocText.SizeFactor + "x the cap is left out");
            var snip = ContentIndex.Snippet(Path.Combine(Root, @"docs\report.docx"), new List<string> { "revenue" }, 1024);
            Ok(snip != null && snip.StartsWith("line ") && snip.Contains("Revenue grew"), "content: the result row shows the document's line (" + snip + ")");
            var again = ContentIndex.Load(x.File);
            Ok(again != null && again.Files.Count == x.Live.Files.Count, "content.bin keeps the documents' words (DPAPI, format unchanged)");
            x.Read = 0; x.Refresh(); x.Wait(20000);
            Ok(x.Read == 0, "unchanged documents aren't read again on the next update");
            x.Stop(); x.Wait(5000);
        }

        // ---------------- saved / recent searches in history.json
        static void SavedStore()
        {
            var file = Path.Combine(Paths.IndexDir, "history-14.json");
            var h = new History(file); h.Load(); int now = 29000000;
            Ok(h.SaveSearch("", "ext:pdf", null, now) != null && h.SaveSearch("Bills", "  ", null, now) != null && h.SaveSearch(new string('n', History.MaxName + 1), "x", null, now) != null, "saved searches: a name and a search are needed; long names refused");
            Ok(h.SaveSearch("Bills", "ext:pdf invoice dm:month", null, now) == null && h.SaveSearch("Readmes", "readme", @"C:\Made\Up\site", now + 1) == null && h.Saved.Count == 2, "saved searches: saved (with filters, and a folder)");
            Ok(h.SaveSearch("bills", "ext:pdf invoice dm:year", null, now + 2) == null && h.Saved.Count == 2 && h.FindSaved("BILLS").Query == "ext:pdf invoice dm:year", "the same name (any case) replaces that search");
            Ok(h.TogglePinSaved("Readmes") == true && h.Saved[0].Name == "Readmes" && h.TogglePinSaved("nope") == null, "pin: a pinned saved search goes first");
            h.TogglePinSaved("Readmes"); h.UsedSaved("Bills", now + 50);
            Ok(h.Saved[0].Name.Equals("bills", StringComparison.OrdinalIgnoreCase), "then the most recently used first");
            Ok(h.SavedFor(new[] { "invoice" }).Count == 1 && h.SavedFor(new[] { "read" }).Count == 1 && h.SavedFor(new[] { "zzz" }).Count == 0 && h.SavedFor(null).Count == 2, "saved searches found by name or by their text");
            h.NoteSearch("budget 2026", null, now); h.NoteSearch("tax", null, now + 1); h.NoteSearch("Budget 2026", null, now + 2); h.NoteSearch("x", null, now + 3);
            Ok(h.RecentSearches(10).Select(r => r.Text).SequenceEqual(new[] { "Budget 2026", "tax" }), "recent searches: newest first, no duplicates, one letter isn't kept");
            for (int i = 0; i < 30; i++) h.NoteSearch("search " + i, null, now + 10 + i);
            Ok(h.RecentSearches(100).Count == History.MaxSearches && h.RecentSearches(1)[0].Text == "search 29", "recent searches: at most " + History.MaxSearches);
            h.Save();
            var h2 = new History(file); h2.Load();
            Ok(h2.Saved.Count == 2 && h2.FindSaved("readmes").Scope == @"C:\Made\Up\site" && h2.RecentSearches(1)[0].Text == "search 29", "kept in history.json (local)");
            h2.ForgetSearch("search 29", null); Ok(h2.RecentSearches(1)[0].Text == "search 28", "forget one recent search");
            h2.ClearSearches(); h2.ClearOpened(); Ok(h2.RecentSearches(5).Count == 0 && h2.Saved.Count == 2, "clearing recent searches (and the opened history) keeps saved searches");
            Ok(h2.DeleteSaved("Bills") && !h2.DeleteSaved("Bills") && h2.Saved.Count == 1, "delete a saved search");
            for (int i = 0; i < History.MaxSaved + 2; i++) h2.SaveSearch("s" + i, "q" + i, null, now);
            Ok(h2.Saved.Count == History.MaxSaved && h2.SaveSearch("one more", "q", null, now).Contains("delete one"), "at most " + History.MaxSaved + " saved searches");
        }

        // ---------------- the results: empty box and typing
        static void SearcherGroups()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var r = c.Searcher.Run("");
            var order = r.Items.Select(x => x.Group).Distinct().ToList();
            Ok(order.Take(4).SequenceEqual(new[] { Groups.Pinned, Groups.Saved, Groups.Apps, Groups.Searches }) && order.Contains(Groups.Recent), "empty box: Pinned, Saved searches, Recent apps, Recent searches, Recent files ... (" + string.Join(", ", order) + ")");
            var saved = r.Items.Where(x => x.Group == Groups.Saved).ToList();
            Ok(saved.Count == 4 && saved[0].SavedName == "This month's invoices" && saved[0].SavedPinned && saved[0].Hint == "Search" && saved.All(x => x.Search != null), "saved searches: pinned first, Enter searches");
            Ok(r.Items.Where(x => x.Group == Groups.Searches).Select(x => x.Title).SequenceEqual(new[] { "server.cs", "budget 2026", "in:projects todo" }), "recent searches: newest first");
            r = c.Searcher.Run("receipts");
            Ok(r.Items.Any(x => x.Group == Groups.Saved && x.SavedName == "Receipts this year"), "typing a saved search's name offers it");
            r = c.Searcher.Run("ext:pdf invoice dm:month");
            Ok(!r.Items.Any(x => x.Group == Groups.Saved), "a filter search doesn't list saved searches (and never the one in the box)");
            r = c.Searcher.Run("website");
            Ok(r.Items.Any(x => x.SavedName == "Website readmes" && x.SearchScope != null) && r.Items.FindIndex(x => x.Group == Groups.Saved) < r.Items.FindIndex(x => x.Group != Groups.Pinned && x.Group != Groups.Saved), "a saved search keeps its folder and sits above the other results (" + string.Join(", ", r.Items.Select(x => x.Group).Distinct()) + ")");
            c.S.RememberSearches = false; r = c.Searcher.Run("");
            Ok(!r.Items.Any(x => x.Group == Groups.Searches) && r.Items.Any(x => x.Group == Groups.Saved), "Remember my searches off: no recent searches (saved ones stay)");
            c.S.RememberSearches = true;
            c.History.NoteSearch("ext:pdf invoice dm:month", null, 1); r = c.Searcher.Run("");
            Ok(!r.Items.Any(x => x.Group == Groups.Searches && x.Search == "ext:pdf invoice dm:month"), "a recent search that's also saved shows once (as the saved one)");
            r = c.Searcher.Run("content: quarterly revenue");
            Ok(r.Items.Select(x => x.Ext).Distinct().Count() >= 3 && r.Items.Any(x => x.Ext == ".pdf") && r.Items.Any(x => x.Ext == ".docx"), "content: lists documents with text files");
            var st = c.StatusJson();
            Ok(st.Contains("\"savedSearches\":4") && st.Contains("\"rememberSearches\":true") && !st.Contains("invoices") && !st.Contains("ext:pdf") && !st.Contains("budget"), "status: how many saved searches - never their names or text");
            c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }

        // ---------------- the search bar: Enter on a saved / recent search, the save strip, pin, delete (asks), recent from use
        static void PopupSaving()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var p = c.MakePopup(); p.Sync = true;
            p.Text = ""; p.Run();
            var t = Texts(p.Content as DependencyObject);
            Ok(t.Contains("SAVED SEARCHES") && t.Contains("RECENT SEARCHES"), "empty bar: Saved searches and Recent searches");
            Func<Func<Result, bool>, int> at = f => p.Last.Items.FindIndex(x => f(x));
            p.SelectIndex(at(x => x.SavedName == "Website readmes")); p.Go(false);
            Ok(p.Text == "readme" && p.Scope != null && p.Scope.EndsWith("website") && p.Last.Mode == "scoped" && c.History.FindSaved("Website readmes").Used > 0, "Enter on a saved search: its text and folder go in the box and it runs");
            p.Scope = null; p.Text = ""; p.Run();
            p.SelectIndex(at(x => x.Group == Groups.Searches && x.Search == "budget 2026")); p.Go(false);
            Ok(p.Text == "budget 2026" && p.Last.Items.Count > 0, "Enter on a recent search runs it again");
            var rec = (RecordingLauncher)c.Launcher; int before = rec.Log.Count;
            p.SelectIndex(at(x => Groups.IsFile(x))); p.Go(false);
            Ok(rec.Log.Count == before + 1 && c.History.RecentSearches(1)[0].Text == "budget 2026", "opening a result remembers the search");
            c.S.RememberSearches = false; p.Text = "aurora"; p.Run(); p.SelectIndex(at(x => Groups.IsFile(x))); p.Go(false);
            Ok(c.History.RecentSearches(1)[0].Text == "budget 2026", "... unless Remember my searches is off");
            c.S.RememberSearches = true;
            // the save strip
            p.Text = "ext:psd logo"; p.Run(); p.ShowSaveBar(p.Text, null);
            Ok(p.SaveBarOpen && p.SaveName == "ext:psd logo", "Ctrl+S: the save strip opens with the search as its name");
            p.SaveName = "  "; var e1 = p.CommitSave();
            Ok(e1 != null && p.SaveBarOpen && p.SaveMessage == e1 && c.History.FindSaved("ext:psd logo") == null, "no name: it says so and stays open");
            p.SaveName = "Logos"; var e2 = p.CommitSave();
            Ok(e2 == null && !p.SaveBarOpen && c.History.FindSaved("Logos") != null && c.History.FindSaved("Logos").Query == "ext:psd logo", "Save: kept under its name");
            p.Text = "logos"; p.Run();
            Ok(p.Last.Items.Any(x => x.SavedName == "Logos"), "... and found by typing its name");
            p.Scope = @"C:\Users\Alex\Projects\website"; p.Text = "todo"; p.ShowSaveBar(p.Text, p.Scope); p.SaveName = "Site todos"; p.CommitSave(); p.Scope = null;
            Ok(c.History.FindSaved("Site todos").Scope == @"C:\Users\Alex\Projects\website", "a scoped search is saved with its folder");
            p.Text = "x"; p.ShowSaveBar(p.Text, null); p.CancelSave(); Ok(!p.SaveBarOpen && c.History.FindSaved("x") == null, "Esc / Cancel: nothing saved");
            p.ShowSaveBar("", null); Ok(!p.SaveBarOpen, "nothing typed: nothing to save");
            // menu, pin, delete
            p.Text = ""; p.Run(); p.SelectIndex(at(x => x.SavedName == "Big videos"));
            var menu = p.MenuFor(p.Selected).Items.OfType<MenuItem>().Select(m => m.Header as string).ToList();
            Ok(menu.Contains("Pin to the top") && menu.Contains("Delete this saved search...") && !menu.Contains("Move to the Recycle Bin"), "right-click on a saved search: Search, Pin, Delete (never file actions)");
            var msg = p.Pin();
            Ok(msg != null && c.History.FindSaved("Big videos").Pinned && p.Last.Items.First(x => x.Group == Groups.Saved).SavedPinned, "Ctrl+Shift+P pins a saved search among them");
            p.SelectIndex(at(x => x.Group == Groups.Searches));
            var rmenu = p.MenuFor(p.Selected).Items.OfType<MenuItem>().Select(m => m.Header as string).ToList();
            Ok(rmenu.Contains("Save this search...") && rmenu.Contains("Forget it"), "right-click on a recent search: Save, Forget");
            string asked = null; p.Confirm = q => { asked = q; return false; };
            p.Text = "logos"; p.Run(); p.SelectIndex(at(x => x.SavedName == "Logos")); var d1 = p.DeleteSelectedSaved();
            Ok(d1 == "cancelled" && c.History.FindSaved("Logos") != null && asked != null && asked.Contains("can't be undone"), "Delete asks first (and says it can't be undone); No keeps it");
            p.Confirm = q => true; p.Text = "logos"; p.Run(); p.SelectIndex(at(x => x.SavedName == "Logos")); p.DeleteSelectedSaved();
            Ok(c.History.FindSaved("Logos") == null && !p.Last.Items.Any(x => x.SavedName == "Logos"), "Yes deletes it");
            p.Close(); c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }
        static List<string> Texts(DependencyObject d)
        {
            var l = new List<string>(); if (d == null) return l;
            var t = d as TextBlock; if (t != null) l.Add(t.Text);
            foreach (var o in LogicalTreeHelper.GetChildren(d)) { var dd = o as DependencyObject; if (dd != null) l.AddRange(Texts(dd)); }
            return l;
        }

        // ---------------- the settings window's Saved searches page
        static void MainPage()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var mw = new MainWindow(c); mw.Go("saved");
            var t = Texts(mw.Content as DependencyObject);
            Ok(mw.Page == "saved" && t.Any(x => x.StartsWith("SAVED SEARCHES")) && t.Contains("This month's invoices") && t.Contains("RECENT SEARCHES") && t.Contains("server.cs"), "settings window: a Saved searches page (saved and recent)");
            Ok(mw.AddSaved("", "ext:zip") != null && mw.AddSaved("Zips", "ext:zip") == null && c.History.FindSaved("Zips") != null, "add a saved search there");
            string asked = null; mw.Confirm = q => { asked = q; return false; };
            Ok(!mw.DeleteSaved("Zips") && c.History.FindSaved("Zips") != null && asked.Contains("can't be undone"), "delete there asks first (and says it can't be undone)");
            mw.Confirm = q => true;
            Ok(mw.DeleteSaved("Zips") && c.History.FindSaved("Zips") == null, "... Yes deletes it");
            mw.Confirm = q => false; mw.ClearRecentSearches(); Ok(c.History.RecentSearches(5).Count == 3, "clear recent searches asks first");
            mw.Confirm = q => true; mw.ClearRecentSearches(); Ok(c.History.RecentSearches(5).Count == 0 && c.History.Saved.Count == 4, "... Yes forgets them; saved searches stay");
            mw.CloseForReal(); c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }

        // ---------------- settings.json and history.json from 1.3
        static void OldFiles()
        {
            var s = new FindSettings(); s.Fix();
            Ok(s.RememberSearches, "settings: Remember my searches is on by default");
            var json = "{\"Engine\":\"bing\",\"RememberOpened\":false}";
            var ser = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(FindSettings));
            FindSettings old; using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json))) old = (FindSettings)ser.ReadObject(ms); old.Fix();
            Ok(old.Engine == "bing" && !old.RememberOpened && old.RememberSearches, "a 1.3 settings.json loads (Remember my searches on)");
            var file = Path.Combine(Paths.IndexDir, "history-14.json");
            File.WriteAllText(file, "{\"Files\":[],\"Folders\":[],\"Pins\":[]}");
            var h = new History(file); h.Load();
            Ok(h.Saved.Count == 0 && h.RecentSearches(5).Count == 0 && h.SaveSearch("ok", "q", null, 1) == null, "a 1.3 history.json loads (no saved / recent searches yet)");
        }
    }
}
