// Hallow Find 1.6 tests: catching up at start by folder times (a made-up tree in the test folder whose folders are dated back, changes
// made "while closed", the index against the disk afterwards, the full-walk reasons, the fall-back when most folders changed, index.bin
// after a catch-up); the regex: pre-filter (the literals it pulls out, the fold table against .NET's case-insensitive matching, the
// same results with and without it on a big made-up index, and a timing); OpenDocument and old Word / Excel text (made here: zips with
// System.IO.Compression and compound files written byte by byte - plain, in the mini stream, with fields, encrypted, broken); rename
// (the name checks, IFileOperation on a temp file in the test folder), Open in Terminal, several results at once (recorded, never
// done); saved searches' match counts. "FindTests.exe --bench-catchup [files]" also times a catch-up on a 200,000 file made-up tree.
// Same rules as FindTests.cs: only made-up files inside the test folder, nothing is launched, every file and folder made here is
// deleted again by name - never a recursive delete.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HallowFind.Tests
{
    public static class Tests16
    {
        static Action<bool, string> Ok;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly List<string> files = new List<string>(), dirs = new List<string>();
        static string Root;

        public static void All(Action<bool, string> ok)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "v16");
            try
            {
                CheckAndReasons(); CatchUp(); CatchUpFallsBack();
                RegexLiterals(); FoldMatchesRegexCase(); RegexSame(); RegexTiming();
                OpenDocument(); OldWord(); OldExcel(); CompoundFileSafety(); DocsInIndexer();
                RenameChecks(); RenameForReal(); Terminal(); PopupActions(); SavedCounts();
            }
            finally { Cleanup(); }
        }
        static string D(string rel) { var p = Path.Combine(Root, rel).TrimEnd('\\'); for (var x = p; x.Length >= Root.Length; x = Path.GetDirectoryName(x)) if (!dirs.Contains(x, StringComparer.OrdinalIgnoreCase)) dirs.Add(x); Directory.CreateDirectory(p); return p; }
        static string F(string rel, int bytes) { var p = Path.Combine(Root, rel); D(Path.GetDirectoryName(rel)); File.WriteAllBytes(p, new byte[bytes]); if (!files.Contains(p, StringComparer.OrdinalIgnoreCase)) files.Add(p); return p; }
        static string FB(string rel, byte[] data) { var p = Path.Combine(Root, rel); D(Path.GetDirectoryName(rel)); File.WriteAllBytes(p, data); if (!files.Contains(p, StringComparer.OrdinalIgnoreCase)) files.Add(p); return p; }
        static void Cleanup()
        {
            foreach (var f in files) try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var n in new[] { "catchup-16.bin", "catchup-16.bin.tmp" }) try { var p = Path.Combine(Paths.IndexDir, n); if (File.Exists(p)) File.Delete(p); } catch { }
            foreach (var d in dirs.OrderByDescending(x => x.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }
        static HashSet<string> IndexPaths(FileIndex ix)
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ix.Lock.EnterReadLock(); try { for (int i = 0; i < ix.Count; i++) if (ix.IsLive(i) && (ix.Flags[i] & FileIndex.FRoot) == 0) h.Add(ix.FullPath(i)); } finally { ix.Lock.ExitReadLock(); }
            return h;
        }
        static HashSet<string> DiskPaths(string root) { return new HashSet<string>(Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories), StringComparer.OrdinalIgnoreCase); }

        // ================================================================ catching up at start
        static void CheckAndReasons()
        {
            var now = DateTime.UtcNow;
            var ix = Synthetic.Build(40000, 4, now.AddDays(-2));
            Ok(ix.Check() == null, "1.6 index check: a made-up 40,000 entry index hangs together");
            Ok(IndexService.FullWalkReason(ix, now, true, 7) == null, "1.6 catch-up: a 2-day-old index is caught up, not walked again");
            Ok(IndexService.FullWalkReason(ix, now, false, 7) == "quick catch-up is off", "1.6 catch-up: off in settings -> a full walk (as before 1.6)");
            Ok(IndexService.FullWalkReason(ix, now.AddDays(6), true, 7) != null && IndexService.FullWalkReason(ix, now.AddDays(4), true, 7) == null, "1.6 catch-up: the regular full walk after 7 days (8 days old: walk; 6 days: catch up)");
            ix.BuiltUtc = now.AddDays(3); var future = IndexService.FullWalkReason(ix, now, true, 7);
            ix.BuiltUtc = DateTime.MinValue; var none = IndexService.FullWalkReason(ix, now, true, 7);
            Ok(future != null && none != null, "1.6 catch-up: a walk date in the future or missing -> a full walk (" + future + ")");
            ix.BuiltUtc = now.AddHours(-1);
            ix.Lock.EnterWriteLock(); try { int f = -1; for (int i = 0; i < ix.Count; i++) if (ix.IsLive(i) && !ix.IsDir(i)) { f = i; break; } ix.Add(f, "inside a file.txt", 0, 1, 0); } finally { ix.Lock.ExitWriteLock(); }
            var bad = IndexService.FullWalkReason(ix, now, true, 7);
            Ok(bad != null && bad.Contains("inside a file"), "1.6 catch-up: an index that doesn't hang together is walked again (" + bad + ")");
            Ok(!IndexService.FolderTimesReliableOn(@"\\server\share") && !IndexService.FolderTimesReliableOn("Q:"), "1.6 catch-up: network shares and drives that aren't there aren't trusted to keep folder times");
            var s = new FindSettings(); s.Fix();
            Ok(s.QuickCatchUp && s.FullWalkDays == 7 && s.RefreshAtStart, "1.6 settings: quick catch-up on, a full walk every 7 days");
        }

        static IndexService Service(string root, bool save)
        {
            var s = new IndexService { RootsProvider = () => new List<string> { root }, IndexFile = save ? Path.Combine(Paths.IndexDir, "catchup-16.bin") : null, IgnoreDir = Paths.IndexDir, WalkerThreads = 2 };
            s.ExcludesProvider = () => Excludes.Build(new[] { root }, null, null, null, null);
            s.FolderTimesReliable = r => true;   // (the temp folder is on NTFS on any normal PC; the drive check itself is tested above)
            return s;
        }
        // every folder dated back three days, so only what the test changes looks new
        static void DateBack(string root)
        {
            var old = DateTime.UtcNow.AddDays(-3);
            foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)) Directory.SetLastWriteTimeUtc(d, old);
            Directory.SetLastWriteTimeUtc(root, old);
        }
        static void CatchUp()
        {
            var root = D("tree");
            for (int a = 0; a < 6; a++) for (int b = 0; b < 5; b++) for (int k = 0; k < 8; k++) F(@"tree\top" + a + @"\mid" + b + @"\file" + k + ".dat", 100 + k);
            F(@"tree\readme.txt", 10);
            DateBack(root);
            int folders = Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Length + 1;
            var s1 = Service(root, true); s1.Start(true, false);
            Ok(s1.WaitIdle(30000) && s1.LastRebuild.HasValue, "1.6 catch-up: the first start walks the made-up tree (" + folders + " folders)");
            var built = s1.Live.BuiltUtc; s1.SaveNow(); s1.Dispose();
            // ---- "while Hallow Find was closed"
            F(@"tree\top0\mid0\new-file.txt", 777);                                   // a new file
            File.Delete(Path.Combine(root, @"top1\mid1\file3.dat"));                  // a deleted file
            File.Move(Path.Combine(root, @"top2\mid2\file1.dat"), Path.Combine(root, @"top2\mid2\renamed.dat")); files.Add(Path.Combine(root, @"top2\mid2\renamed.dat"));
            for (int k = 0; k < 3; k++) F(@"tree\top3\mid3\brand-new\deeper\n" + k + ".txt", 5);   // a new folder with a folder in it
            foreach (var f in Directory.GetFiles(Path.Combine(root, @"top4\mid4"))) File.Delete(f);
            Directory.Delete(Path.Combine(root, @"top4\mid4"));                        // a whole folder gone
            var grown = Path.Combine(root, @"top5\mid0\file2.dat"); File.WriteAllBytes(grown, new byte[5000]); Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(grown), DateTime.UtcNow.AddDays(-3));   // only a file's contents changed
            // ---- the next start
            var s2 = Service(root, true);
            s2.Start(true, false);
            Ok(s2.WaitIdle(30000) && s2.LastCatchUp.HasValue && s2.CatchUpNote == null, "1.6 catch-up: the next start catches up instead of walking (" + s2.CatchUpChanged + " of " + s2.CatchUpFolders + " folders had changed, " + (s2.LastCatchUpSeconds * 1000).ToString("0", Inv) + " ms)");
            var ix = s2.Live;
            var want = DiskPaths(root); var have = IndexPaths(ix);
            Ok(have.SetEquals(want), "1.6 catch-up: afterwards the index has exactly what's on the disk (" + have.Count + " entries; missing " + want.Except(have).Count() + ", extra " + have.Except(want).Count() + ")");
            Ok(s2.CatchUpFolders == folders - 0 && s2.CatchUpChanged >= 5 && s2.CatchUpChanged <= 8, "1.6 catch-up: every folder's time was read once, and only the changed ones listed again (" + s2.CatchUpChanged + " of " + s2.CatchUpFolders + ")");
            ix.Lock.EnterReadLock();
            try
            {
                int nf = ix.Find(Path.Combine(root, @"top0\mid0\new-file.txt")), deep = ix.Find(Path.Combine(root, @"top3\mid3\brand-new\deeper\n2.txt"));
                Ok(nf >= 0 && ix.Size[nf] == 777 && deep >= 0, "1.6 catch-up: a new file (with its size) and a new folder's contents are in");
                Ok(ix.Find(Path.Combine(root, @"top4\mid4")) < 0 && ix.Find(Path.Combine(root, @"top2\mid2\file1.dat")) < 0 && ix.Find(Path.Combine(root, @"top2\mid2\renamed.dat")) >= 0, "1.6 catch-up: a removed folder and a renamed file's old name are gone");
                long sum = 0; foreach (var p in want) { if (File.Exists(p)) sum += new FileInfo(p).Length; }
                int g = ix.Find(grown);
                Ok(g >= 0 && ix.Size[g] == 102, "1.6 catch-up: a file whose contents changed in a folder that didn't is NOT seen (as documented: the weekly full walk finds it)");
                int r = ix.Find(root); Ok(r >= 0 && ix.Size[r] == sum - 5000 + 102, "1.6 catch-up: folder sizes add up after a catch-up (the one stale file aside)");
            }
            finally { ix.Lock.ExitReadLock(); }
            Ok(ix.BuiltUtc == built && s2.LastRebuild == built, "1.6 catch-up: \"last full walk\" still says when the last full walk was");
            // ---- index.bin after a catch-up, and a second start with nothing changed
            s2.Dispose();
            var loaded = FileIndex.Load(Path.Combine(Paths.IndexDir, "catchup-16.bin"));
            Ok(loaded != null && IndexPaths(loaded).SetEquals(want), "1.6 catch-up: index.bin is written after a catch-up (and loads with the same entries)");
            var s3 = Service(root, true); s3.QueueCatchUp(DateTime.UtcNow.AddMinutes(2));
            s3.Start(false, false);
            Ok(s3.WaitIdle(30000) && s3.LastCatchUp.HasValue && s3.CatchUpChanged <= 1 && IndexPaths(s3.Live).SetEquals(want), "1.6 catch-up: nothing changed -> nothing listed again (" + s3.CatchUpChanged + " of " + s3.CatchUpFolders + "; the root's own time isn't kept by a walk)");
            s3.Dispose();
        }
        static void CatchUpFallsBack()
        {
            var root = Path.Combine(Root, "tree");
            DateBack(root);
            var s1 = Service(root, true); s1.Start(false, false); s1.WaitIdle(30000); s1.SaveNow(); s1.Dispose();
            foreach (var d in Directory.GetDirectories(root, "mid*", SearchOption.AllDirectories)) Directory.SetLastWriteTimeUtc(d, DateTime.UtcNow);
            var s2 = Service(root, true); s2.CatchUpMaxChanged = 3; s2.CatchUpMaxPercent = 10;
            var before = s2.LastRebuild;
            s2.Start(true, false);
            Ok(s2.WaitIdle(30000) && s2.CatchUpNote != null && s2.CatchUpNote.StartsWith("most folders") && s2.LastRebuild.HasValue && !s2.LastCatchUp.HasValue, "1.6 catch-up: when most folders changed it walks everything instead (" + s2.CatchUpNote + "; walk " + s2.LastRebuild + ", caught up " + s2.LastCatchUp + ", state " + s2.State + ")");
            Ok(IndexPaths(s2.Live).SetEquals(DiskPaths(root)), "1.6 catch-up: ... and that walk is complete");
            s2.Dispose();
        }

        // ================================================================ regex: pre-filter
        static void RegexLiterals()
        {
            Func<string, string> L = p => string.Join("|", FileSearch.RegexLiterals(p));
            var cases = new[] {
                new[] { @"report_\d+\.pdf", "report_|.pdf" }, new[] { @"^img_\d{4}", "img_" }, new[] { "colou?r", "colo" }, new[] { "a|b", "" }, new[] { "(foo|bar)baz", "baz" },
                new[] { "abc+d", "abc|cd" }, new[] { "ab{0,2}cd", "cd" }, new[] { "x{2}yz", "xyz" }, new[] { "[abc]def", "def" }, new[] { @"\bword\b", "word" },
                new[] { "(?x) a b", "" }, new[] { @"file\.txt$", "file.txt" }, new[] { "Report", "report" }, new[] { @"\p{L}+abc", "abc" }, new[] { "abc*", "ab" },
                new[] { "ab.*cd", "ab|cd" }, new[] { "abc{", "abc" }, new[] { "invoice-(19|20)\\d\\d", "invoice-" }, new[] { "caf\u00e9 menu", "caf| menu" }, new[] { "[a-z]+", "" },
                new[] { @"\x41bc", "bc" }, new[] { "ab??cd", "cd" }, new[] { "(?i)photo", "photo" }, new[] { "summer|winter", "" }, new[] { "a(b|c)d", "" }, new[] { "notes\\(1\\)", "notes(1)" } };
            var bad = cases.Where(c => L(c[0]) != c[1]).Select(c => c[0] + " -> \"" + L(c[0]) + "\" (want \"" + c[1] + "\")").ToList();
            Ok(bad.Count == 0, "1.6 regex pre-filter: the plain text every match must contain (" + cases.Length + " patterns" + (bad.Count == 0 ? "" : "; " + string.Join("; ", bad)) + ")");
        }
        // the pre-filter compares on the folded pool: every character .NET's case-insensitive regex treats as an ASCII letter or digit
        // must fold to that very byte, or the filter could drop a real match
        static void FoldMatchesRegexCase()
        {
            var wrong = new List<string>();
            foreach (var l in "abcdefghijklmnopqrstuvwxyz0123456789_-.")
            {
                var rx = new Regex("^" + Regex.Escape(l.ToString()) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                for (int c = 0; c < 65536; c++)
                {
                    if (c >= 0xD800 && c <= 0xDFFF) continue;
                    var ch = (char)c;
                    if (rx.IsMatch(ch.ToString()) && FileIndex.FoldMap[c] != (byte)l) wrong.Add("U+" + c.ToString("X4") + " ~ " + l);
                }
            }
            Ok(wrong.Count == 0, "1.6 regex pre-filter: the fold table agrees with .NET's case-insensitive regex for every character" + (wrong.Count == 0 ? "" : " - " + string.Join(", ", wrong.Take(8))));
        }
        static FileIndex big;
        static FileIndex Big() { if (big == null) big = Synthetic.Build(1500000, 42, DateTime.UtcNow); return big; }
        static readonly string[] Patterns = { @"^dragon.*\.png$", @"report_\w+\.pdf", @"invoice-\d{4}\.pdf", @"^img_2019\d{4}_\d+\.jpg$", @"summer holiday \d{4}", @"(?:alpha|beta)-gamma", @"^[a-z]+_[a-z]+\.cs$",
            @"backup.*\.zip$", @"theme-icon-v\d", @"^Final Summary", @"\.(mp3|flac)$", @"castle(_| )tower", @"colou?r", @"^x", @"draft\s\(\d\)" };
        static void RegexSame()
        {
            var ix = Big(); var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime());
            var diff = new List<string>();
            foreach (var p in Patterns)
            {
                FileSearch.RegexPrefilter = false; var a = FileSearch.Run(ix, FileQuery.Parse("regex:\"" + p + "\"", now), 20, nm, null);
                FileSearch.RegexPrefilter = true; var b = FileSearch.Run(ix, FileQuery.Parse("regex:\"" + p + "\"", now), 20, nm, null);
                if (a.Total != b.Total || !a.Top.Select(h => h.Id).SequenceEqual(b.Top.Select(h => h.Id)) || a.RegexStopped || b.RegexStopped) diff.Add(p + " (" + a.Total + " / " + b.Total + ")");
            }
            FileSearch.RegexPrefilter = true;
            Ok(diff.Count == 0, "1.6 regex pre-filter: the same matches and the same top 20 with and without it, " + Patterns.Length + " patterns on 1.5 M names" + (diff.Count == 0 ? "" : " - differ: " + string.Join(", ", diff)));
        }
        static void RegexTiming()
        {
            var ix = Big(); var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime());
            var lines = new List<string>(); double offSum = 0, onSum = 0; int faster = 0, withLits = 0;
            foreach (var p in Patterns)
            {
                var q = FileQuery.Parse("regex:\"" + p + "\"", now);
                Func<bool, double> best = on => { FileSearch.RegexPrefilter = on; double m = double.MaxValue; for (int k = 0; k < 3; k++) m = Math.Min(m, FileSearch.Run(ix, q, 8, nm, null).Ms); return m; };
                best(true); best(false);   // warm up
                double off = best(false), on2 = best(true);
                bool lits = FileSearch.RegexLiterals(p).Count > 0;
                if (lits) { withLits++; offSum += off; onSum += on2; if (on2 < off) faster++; }
                lines.Add(p + " " + off.ToString("0", Inv) + " -> " + on2.ToString("0", Inv) + " ms" + (lits ? "" : " (no literal)"));
            }
            FileSearch.RegexPrefilter = true;
            Console.WriteLine("     regex on 1.5 M names, best of 3 (without -> with the pre-filter): " + string.Join("; ", lines));
            Ok(withLits > 0 && onSum * 2 < offSum && faster >= withLits - 1, "1.6 regex pre-filter: patterns with plain text in them run " + (offSum / Math.Max(1, onSum)).ToString("0.0", Inv) + "x faster (" + offSum.ToString("0", Inv) + " -> " + onSum.ToString("0", Inv) + " ms over " + withLits + " patterns)");
            big = null;
        }

        // ================================================================ OpenDocument
        static byte[] Zip(params string[] nameThenXml)
        {
            var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                for (int i = 0; i + 1 < nameThenXml.Length; i += 2)
                    using (var w = new StreamWriter(z.CreateEntry(nameThenXml[i]).Open(), new UTF8Encoding(false))) w.Write(nameThenXml[i + 1]);
            return ms.ToArray();
        }
        const string ODF = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        static byte[] Odt() { return Zip("mimetype", "application/vnd.oasis.opendocument.text", "content.xml", "<office:document-content " + ODF + "><office:automatic-styles><text:p>STYLE-NOT-TEXT</text:p></office:automatic-styles><office:body><office:text>" +
            "<text:tracked-changes><text:changed-region><text:deletion><text:p>DELETED-TEXT</text:p></text:deletion></text:changed-region></text:tracked-changes>" +
            "<text:h text:outline-level=\"1\">Trip plan</text:h><text:p>Flights<text:s text:c=\"3\"/>and<text:tab/>hotels <text:span>ODTMARKER-o1</text:span></text:p><text:p>line one<text:line-break/>line two</text:p></office:text></office:body></office:document-content>"); }
        static byte[] Ods() { return Zip("content.xml", "<office:document-content " + ODF + "><office:body><office:spreadsheet><table:table table:name=\"Budget\"><table:table-row><table:table-cell><text:p>Rent</text:p></table:table-cell><table:table-cell><text:p>1200</text:p></table:table-cell></table:table-row><table:table-row><table:table-cell><text:p>ODSMARKER-s2</text:p></table:table-cell></table:table-row></table:table></office:spreadsheet></office:body></office:document-content>"); }
        static byte[] Odp() { return Zip("content.xml", "<office:document-content " + ODF + "><office:body><office:presentation><draw:page><draw:frame><draw:text-box><text:p>Kick-off ODPMARKER-p3</text:p></draw:text-box></draw:frame></draw:page></office:presentation></office:body></office:document-content>"); }
        static void OpenDocument()
        {
            var t = DocText.FromBytes(".odt", Odt());
            Ok(t != null && t.Contains("Trip plan") && t.Contains("Flights and hotels ODTMARKER-o1") && t.Contains("line one") && t.Contains("line two"), "1.6 documents: an .odt's headings, paragraphs, spaces, tabs and line breaks (" + (t == null ? "null" : string.Join(" | ", t)) + ")");
            Ok(t != null && !t.Any(l => l.Contains("DELETED-TEXT") || l.Contains("STYLE-NOT-TEXT")), "1.6 documents: deleted text kept for tracked changes (and anything outside the body) is left out");
            var s = DocText.FromBytes(".ods", Ods()); var p = DocText.FromBytes(".odp", Odp());
            Ok(s != null && s.Contains("Rent") && s.Contains("1200") && s.Contains("ODSMARKER-s2") && p != null && p.Contains("Kick-off ODPMARKER-p3"), "1.6 documents: .ods cells and .odp slides");
            Ok(DocText.FromBytes(".odt", Zip("mimetype", "x", "styles.xml", "<a/>")) == null && DocText.FromBytes(".odt", Encoding.ASCII.GetBytes("not a zip")) == null, "1.6 documents: an .odt without content.xml, or not a zip at all: skipped");
            var dtd = Zip("content.xml", "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><office:document-content " + ODF + "><office:body><text:p>&e;</text:p></office:body></office:document-content>");
            Ok(DocText.FromBytes(".odt", dtd) == null, "1.6 documents: an .odt with a DTD / external entity is refused (nothing outside the file is read)");
            Ok(DocText.IsDoc("a.ODT") && DocText.IsDoc("b.ods") && DocText.IsDoc("c.odp") && DocText.IsDoc("d.doc") && DocText.IsDoc("e.xls") && !DocText.IsDoc("f.ppt"), "1.6 documents: .odt .ods .odp .doc .xls are documents now (.ppt isn't read)");
        }

        // ================================================================ compound files, written here byte by byte
        // version 3, 512-byte sectors; streams under 4096 bytes go in the mini stream (64-byte mini sectors), as Office writes them
        public static byte[] Compound(Dictionary<string, byte[]> streams)
        {
            const int S = 512; var sectors = new List<byte[]>(); var fat = new List<int>();
            Func<byte[], int> chain = data =>
            {
                if (data.Length == 0) return -2;
                int first = sectors.Count, n = (data.Length + S - 1) / S;
                for (int k = 0; k < n; k++) { var sec = new byte[S]; Array.Copy(data, k * S, sec, 0, Math.Min(S, data.Length - k * S)); sectors.Add(sec); fat.Add(k == n - 1 ? -2 : first + k + 1); }
                return first;
            };
            var names = streams.Keys.ToList(); var starts = new int[names.Count];
            var mini = new MemoryStream(); var miniFat = new List<int>();
            for (int i = 0; i < names.Count; i++)
            {
                var data = streams[names[i]];
                if (data.Length >= 4096) { starts[i] = chain(data); continue; }
                int first = (int)(mini.Length / 64), n = (data.Length + 63) / 64;
                var padded = new byte[n * 64]; Array.Copy(data, padded, data.Length); mini.Write(padded, 0, padded.Length);
                for (int k = 0; k < n; k++) miniFat.Add(k == n - 1 ? -2 : first + k + 1);
                starts[i] = n == 0 ? -2 : first;
            }
            int miniStart = chain(mini.ToArray());
            var mf = new byte[Math.Max(1, (miniFat.Count * 4 + S - 1) / S) * S]; for (int i = 0; i < mf.Length / 4; i++) BitConverter.GetBytes(i < miniFat.Count ? miniFat[i] : -1).CopyTo(mf, 4 * i);
            int miniFatStart = miniFat.Count == 0 ? -2 : chain(mf);
            var dir = new byte[((names.Count + 1 + 3) / 4) * 4 * 128];
            Action<int, string, byte, int, long, int, int> entry = (k, name, type, start, size, right, child) =>
            {
                int o = k * 128; var nb = Encoding.Unicode.GetBytes(name); Array.Copy(nb, 0, dir, o, nb.Length);
                BitConverter.GetBytes((ushort)(nb.Length + 2)).CopyTo(dir, o + 64); dir[o + 66] = type; dir[o + 67] = 1;
                BitConverter.GetBytes(-1).CopyTo(dir, o + 68); BitConverter.GetBytes(right).CopyTo(dir, o + 72); BitConverter.GetBytes(child).CopyTo(dir, o + 76);
                BitConverter.GetBytes(start).CopyTo(dir, o + 116); BitConverter.GetBytes((uint)size).CopyTo(dir, o + 120);
            };
            entry(0, "Root Entry", 5, miniStart, mini.Length, -1, names.Count > 0 ? 1 : -1);
            for (int i = 0; i < names.Count; i++) entry(i + 1, names[i], 2, starts[i], streams[names[i]].Length, i + 2 <= names.Count ? i + 2 : -1, -1);
            for (int k = names.Count + 1; k < dir.Length / 128; k++) { BitConverter.GetBytes(-1).CopyTo(dir, k * 128 + 68); BitConverter.GetBytes(-1).CopyTo(dir, k * 128 + 72); BitConverter.GetBytes(-1).CopyTo(dir, k * 128 + 76); }
            int dirStart = chain(dir);
            // the FAT itself: enough sectors to cover every sector, its own included
            int nFat = 1; while (nFat * (S / 4) < sectors.Count + nFat) nFat++;
            int fatStart = sectors.Count; for (int k = 0; k < nFat; k++) { sectors.Add(new byte[S]); fat.Add(-3); }
            for (int i = 0; i < nFat * (S / 4); i++) BitConverter.GetBytes(i < fat.Count ? fat[i] : -1).CopyTo(sectors[fatStart + i / (S / 4)], 4 * (i % (S / 4)));
            var h = new byte[S];
            new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(h, 0);
            BitConverter.GetBytes((ushort)0x3E).CopyTo(h, 0x18); BitConverter.GetBytes((ushort)3).CopyTo(h, 0x1A); BitConverter.GetBytes((ushort)0xFFFE).CopyTo(h, 0x1C);
            BitConverter.GetBytes((ushort)9).CopyTo(h, 0x1E); BitConverter.GetBytes((ushort)6).CopyTo(h, 0x20);
            BitConverter.GetBytes(nFat).CopyTo(h, 0x2C); BitConverter.GetBytes(dirStart).CopyTo(h, 0x30); BitConverter.GetBytes(4096).CopyTo(h, 0x38);
            BitConverter.GetBytes(miniFatStart).CopyTo(h, 0x3C); BitConverter.GetBytes(miniFat.Count == 0 ? 0 : mf.Length / S).CopyTo(h, 0x40);
            BitConverter.GetBytes(-2).CopyTo(h, 0x44); BitConverter.GetBytes(0).CopyTo(h, 0x48);
            for (int i = 0; i < 109; i++) BitConverter.GetBytes(i < nFat ? fatStart + i : -1).CopyTo(h, 0x4C + 4 * i);
            var all = new MemoryStream(); all.Write(h, 0, S); foreach (var sec in sectors) all.Write(sec, 0, S);
            return all.ToArray();
        }
        static void Put16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        static void Put32(byte[] b, int o, int v) { BitConverter.GetBytes(v).CopyTo(b, o); }
        // a Word 97 file: piece 1 8-bit (Windows-1252), piece 2 UTF-16, piece 3 past ccpText (a header - not the main text)
        public static byte[] Doc(bool encrypted, bool small)
        {
            var p1 = "Quarterly plan\r\x13 HYPERLINK \"http://example.invalid\" \x14" + "Click here\x15 for more\rcaf\u00e9 menu\x07next cell\x07\r";
            var p2 = "Z\u00fcrich \u03a9mega DOCMARKER-w7\r";
            var p3 = "HEADER SECRET\r";
            int t1 = 0x800, t2 = 0xA00, t3 = 0xC00;
            var wd = new byte[small ? 0xE00 : 0x1400];
            Put16(wd, 0, 0xA5EC); Put16(wd, 2, 0xC1); Put16(wd, 0x0A, 0x0200 | (encrypted ? 0x0100 : 0)); Put16(wd, 0x20, 14); Put16(wd, 0x3E, 22); Put16(wd, 0x98, 0x5D);
            Put32(wd, 0x4C, p1.Length + p2.Length);
            Encoding.GetEncoding(1252).GetBytes(p1).CopyTo(wd, t1); Encoding.Unicode.GetBytes(p2).CopyTo(wd, t2); Encoding.GetEncoding(1252).GetBytes(p3).CopyTo(wd, t3);
            var tb = new MemoryStream();
            tb.Write(new byte[] { 0x01, 0x02, 0x00, 0xAA, 0xBB }, 0, 5);   // a Prc (formatting) block, skipped
            var plc = new byte[4 * 4 + 3 * 8];
            Put32(plc, 0, 0); Put32(plc, 4, p1.Length); Put32(plc, 8, p1.Length + p2.Length); Put32(plc, 12, p1.Length + p2.Length + p3.Length);
            Put32(plc, 16 + 2, (t1 * 2) | 0x40000000); Put32(plc, 24 + 2, t2); Put32(plc, 32 + 2, (t3 * 2) | 0x40000000);
            tb.WriteByte(0x02); tb.Write(BitConverter.GetBytes(plc.Length), 0, 4); tb.Write(plc, 0, plc.Length);
            var table = tb.ToArray();
            Put32(wd, 0x1A2, 0); Put32(wd, 0x1A6, table.Length);
            if (!small) { var padded = new byte[5000]; table.CopyTo(padded, 0); table = padded; }
            return Compound(new Dictionary<string, byte[]> { { "WordDocument", wd }, { "1Table", table }, { "\u0005SummaryInformation", new byte[200] } });
        }
        static void OldWord()
        {
            var big = DocText.FromBytes(".doc", Doc(false, false)); var small = DocText.FromBytes(".doc", Doc(false, true));
            Func<List<string>, bool> good = t => t != null && t.Contains("Quarterly plan") && t.Contains("Click here for more") && t.Contains("caf\u00e9 menu") && t.Contains("next cell") && t.Contains("Z\u00fcrich \u03a9mega DOCMARKER-w7");
            Ok(good(big), "1.6 documents: an old Word .doc - 8-bit and UTF-16 pieces, paragraph and cell marks, a field's shown text (" + (big == null ? "null" : string.Join(" | ", big)) + ")");
            Ok(good(small), "1.6 documents: ... also when its streams are small enough to sit in the compound file's mini stream");
            Ok(big != null && !big.Any(l => l.Contains("HYPERLINK") || l.Contains("HEADER SECRET")), "1.6 documents: a field's code and text after the main text (headers ...) are left out");
            Ok(DocText.FromBytes(".doc", Doc(true, false)) == null, "1.6 documents: an encrypted .doc is left alone");
            var broken = Doc(false, false); var cf = Cfb.Open(broken);
            Ok(cf != null && cf.Names.Contains("WordDocument") && cf.Names.Contains("1Table"), "1.6 compound files: the directory lists the streams (" + (cf == null ? "-" : string.Join(", ", cf.Names.Select(n => n.Replace("\u0005", "\\5")))) + ")");
            Ok(DocText.FromBytes(".doc", Compound(new Dictionary<string, byte[]> { { "WordDocument", new byte[0x600] } })) == null && DocText.FromBytes(".doc", Docx16()) == null, "1.6 documents: a .doc without Word's header, or a .docx renamed to .doc: skipped");
        }
        static byte[] Docx16() { return Zip("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body/></w:document>"); }
        // Excel 97: BOF, a sheet name, shared strings split over a CONTINUE record (which switches to 16-bit characters), a label, EOF
        static byte[] Rec(int type, byte[] body) { var b = new byte[4 + body.Length]; Put16(b, 0, type); Put16(b, 2, body.Length); body.CopyTo(b, 4); return b; }
        public static byte[] Xls(bool encrypted, bool biff5, bool small)
        {
            var w = new MemoryStream(); var enc = Encoding.GetEncoding(1252);
            Action<byte[]> put = b => w.Write(b, 0, b.Length);
            var bof = new byte[16]; Put16(bof, 0, biff5 ? 0x0500 : 0x0600); Put16(bof, 2, 5); put(Rec(0x0809, bof));
            if (encrypted) put(Rec(0x002F, new byte[] { 1, 0, 1, 0 }));
            var sheet = new List<byte> { 0, 0, 0, 0, 0, 0, 6, 0 }; sheet.AddRange(enc.GetBytes("Budget")); put(Rec(0x0085, sheet.ToArray()));
            var sst = new List<byte>(); sst.AddRange(BitConverter.GetBytes(3)); sst.AddRange(BitConverter.GetBytes(3));
            sst.AddRange(new byte[] { 5, 0, 0 }); sst.AddRange(enc.GetBytes("Alpha"));
            sst.AddRange(new byte[] { 9, 0, 0x08, 1, 0 }); sst.AddRange(enc.GetBytes("Rent paid")); sst.AddRange(new byte[] { 0, 0, 1, 0 });   // rich text: one run (4 bytes after the characters)
            sst.AddRange(new byte[] { 23, 0, 0 }); sst.AddRange(enc.GetBytes("Z\u00fcri"));                                                   // 4 of its 23 characters here ...
            put(Rec(0x00FC, sst.ToArray()));
            var cont = new List<byte> { 1 }; cont.AddRange(Encoding.Unicode.GetBytes("ch \u03a9ffice XLSMARKER"));                             // ... the rest in 16-bit after a fresh flag byte
            put(Rec(0x003C, cont.ToArray()));
            var label = new List<byte> { 0, 0, 0, 0, 0, 0, 9, 0, 0 }; label.AddRange(enc.GetBytes("Total due")); put(Rec(0x0204, label.ToArray()));
            put(Rec(0x000A, new byte[0]));
            var wb = w.ToArray();
            if (!small) { var padded = new byte[6000]; wb.CopyTo(padded, 0); wb = padded; }
            return Compound(new Dictionary<string, byte[]> { { "Workbook", wb } });
        }
        static void OldExcel()
        {
            var t = DocText.FromBytes(".xls", Xls(false, false, false)); var s = DocText.FromBytes(".xls", Xls(false, false, true));
            Func<List<string>, bool> good = x => x != null && x.Contains("Budget") && x.Contains("Alpha") && x.Contains("Rent paid") && x.Contains("Z\u00fcrich \u03a9ffice XLSMARKER") && x.Contains("Total due");
            Ok(good(t) && good(s), "1.6 documents: an old Excel .xls - sheet names, shared strings (rich text, one split over a CONTINUE record into 16-bit), labels (" + (t == null ? "null" : string.Join(" | ", t)) + ")");
            Ok(DocText.FromBytes(".xls", Xls(true, false, false)) == null && DocText.FromBytes(".xls", Xls(false, true, false)) == null, "1.6 documents: an encrypted .xls (FILEPASS) and an Excel 5/95 one are left alone");
        }
        // every kind of damage: flipped bytes, cut short, loops in the FAT - never an exception, never a hang
        static void CompoundFileSafety()
        {
            var r = new Random(16); var sw = Stopwatch.StartNew(); int threw = 0, read = 0;
            var good = new[] { Doc(false, false), Doc(false, true), Xls(false, false, false), Xls(false, false, true) };
            for (int k = 0; k < 600; k++)
            {
                var b = (byte[])good[k % good.Length].Clone();
                int kind = k % 3;
                if (kind == 0) for (int j = 0; j < 1 + r.Next(12); j++) b[r.Next(b.Length)] = (byte)r.Next(256);
                else if (kind == 1) Array.Resize(ref b, r.Next(1, b.Length));
                else { int at = 512 + 4 * r.Next(128 * 2); if (at + 4 <= b.Length) Put32(b, at, r.Next(0, 6)); }   // FAT / directory entries pointing anywhere
                try { var l = DocText.FromBytes(k % 2 == 0 ? ".doc" : ".xls", b); if (l != null) read++; } catch { threw++; }
            }
            var ms = sw.ElapsedMilliseconds;
            Ok(threw == 0 && ms < 15000, "1.6 compound files: 600 damaged files - no exception, no hang (" + read + " still gave text, " + ms + " ms)");
            Ok(Cfb.Open(new byte[2000]) == null && Cfb.Open(null) == null && Cfb.Open(Encoding.ASCII.GetBytes(new string('x', 4000))) == null, "1.6 compound files: anything without the signature is refused at once");
        }
        static void DocsInIndexer()
        {
            var dir = D("docs");
            FB(@"docs\trip.odt", Odt()); FB(@"docs\old report.doc", Doc(false, false)); FB(@"docs\budget.xls", Xls(false, false, false)); FB(@"docs\locked.doc", Doc(true, false));
            var ci = new ContentIndexer { Folders = () => new List<string> { dir }, MaxBytes = () => 1024 * 1024 };
            ci.Refresh(); ci.Wait(20000);
            int total; Func<string, List<string>> find = w => ContentIndexer.Search(ci.Live, ContentIndex.QueryWords(w), 10, out total).Select(f => Path.GetFileName(f.Path)).ToList();
            Ok(ci.Live != null && find("odtmarker").SequenceEqual(new[] { "trip.odt" }) && find("docmarker").SequenceEqual(new[] { "old report.doc" }) && find("xlsmarker").SequenceEqual(new[] { "budget.xls" }), "1.6 inside files: .odt, .doc and .xls are read into the inside-files index");
            Ok(ci.Live != null && ci.Live.Files.Any(f => f.Path.EndsWith("locked.doc") && f.Binary), "1.6 inside files: an encrypted .doc is noted as unreadable (not read again until it changes)");
            var sn = ContentIndex.Snippet(Path.Combine(dir, "old report.doc"), new List<string> { "docmarker" }, 1024 * 1024);
            Ok(sn != null && sn.Contains("DOCMARKER-w7"), "1.6 inside files: the result row's line comes from the old .doc too (" + sn + ")");
        }

        // ================================================================ result actions
        static void RenameChecks()
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Docs\report.pdf", @"C:\Docs\budget.xlsx" };
            Func<string, string, string> why = (p, n) => FileOps.RenameProblem(p, n, x => have.Contains(x));
            Ok(why(@"C:\Docs\report.pdf", "report-final.pdf") == null && why(@"C:\Docs\report.pdf", "Report.pdf") == null, "1.6 rename: a new name, or only the case changed: fine");
            Ok(why(@"C:\Docs\report.pdf", "budget.xlsx").Contains("already") && why(@"C:\Docs\report.pdf", "report.pdf").Contains("its name already"), "1.6 rename: a name that's taken, or the same name: said so");
            var bads = new[] { "", "   ", "a?b.pdf", "x:y", "a/b", "trailing.", "trailing ", " leading", "CON", "nul.txt", "COM1.log", new string('n', 256) };
            Ok(bads.All(n => why(@"C:\Docs\report.pdf", n) != null), "1.6 rename: empty, \\ / : * ? \" < > |, a trailing dot or space, a leading space, CON / NUL / COM1 and over 255 characters are refused");
            Ok(why("C:", "x") != null, "1.6 rename: a drive isn't renamed here");
        }
        static void RenameForReal()
        {
            var a = F(@"rename\draft.txt", 3); var target = Path.Combine(Path.GetDirectoryName(a), "final.txt"); files.Add(target);
            var err = FileOps.Rename(a, "final.txt");
            Ok(err == null && File.Exists(target) && !File.Exists(a), "1.6 rename: IFileOperation renames a temp file in the test folder (the real code path, undoable in Explorer)" + (err == null ? "" : " - " + err));
            F(@"rename\other.txt", 1);
            Ok(FileOps.Rename(target, "other.txt") != null && File.Exists(target), "1.6 rename: onto a name that's there already - refused, nothing touched");
            var outside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "win.ini");
            Ok(FileOps.Rename(outside, "x.ini").StartsWith("Test mode") && File.Exists(outside), "1.6 rename: test mode refuses anything outside the test folder");
            var many = new[] { F(@"rename\m1.txt", 1), F(@"rename\m2.txt", 1), F(@"rename\m3.txt", 1) };
            Ok(FileOps.Delete(many, false) == null && many.All(p => !File.Exists(p)), "1.6 several at once: one IFileOperation deletes three temp files (the Recycle Bin path is the same call with undo)");
        }
        static void Terminal()
        {
            var wt = FileOps.TerminalCommand(@"C:\Projects\site", true, @"X:\wt.exe"); var drive = FileOps.TerminalCommand("C:", true, @"X:\wt.exe"); var ps = FileOps.TerminalCommand(@"D:\Work", false, null);
            Ok(wt[0] == @"X:\wt.exe" && wt[1] == "-d \"C:\\Projects\\site\"" && drive[1] == "-d \"C:\\.\"" && drive[2] == "C:\\", "1.6 terminal: Windows Terminal with -d (a drive as C:\\. so the quote isn't swallowed)");
            Ok(ps[0] == "powershell.exe" && ps[2] == @"D:\Work", "1.6 terminal: PowerShell in that folder when Windows Terminal isn't there");
        }
        static void PopupActions()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var rec = (RecordingLauncher)c.Launcher;
            var p = c.MakePopup(); p.Sync = true; string asked = null; p.Confirm = q => { asked = q; return true; };
            p.Text = "invoice-10"; p.Run();
            int f0 = p.Last.Items.FindIndex(Groups.IsFile); p.SelectIndex(f0); var r0 = p.Selected;
            // terminal
            p.DoAction("terminal"); Ok(rec.Log.Last() == @"terminal C:\Users\Alex\Documents\Invoices", "1.6 terminal: Ctrl+T opens a terminal in the file's folder (recorded)");
            var menu = p.MenuFor(r0).Items.OfType<System.Windows.Controls.MenuItem>().Select(m => (string)m.Header).ToList();
            Ok(menu.Contains("Open in Terminal") && menu.Contains("Rename...") && menu.Contains("Open with..."), "1.6 the right-click menu has Open in Terminal and Rename... (" + string.Join(", ", menu) + ")");
            // rename
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); r0 = p.Selected;
            p.ShowRenameBar();
            Ok(p.RenameBarOpen && p.RenameName == r0.Title, "1.6 rename: F2 opens the strip with the current name");
            p.RenameName = "invoice-1040.pdf"; Ok(p.RenameMessage.Contains("already"), "1.6 rename: a name that's taken is said while you type (" + p.RenameMessage + ")");
            p.RenameName = "bad|name.pdf"; int n0 = rec.Log.Count;
            Ok(p.CommitRename() != null && rec.Log.Count == n0 && p.RenameBarOpen, "1.6 rename: Enter on a bad name renames nothing and keeps the strip open");
            p.RenameName = "invoice-1041 paid.pdf";
            Ok(p.CommitRename() == null && rec.Log.Last() == "rename " + r0.Path + " -> invoice-1041 paid.pdf" && !p.RenameBarOpen, "1.6 rename: Enter renames (recorded) and closes the strip");
            // several at once
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0);
            p.ToggleMark(f0 + 1); p.ToggleMark(f0 + 2);
            Ok(p.MarkedCount == 3 && p.Chosen.Count == 3, "1.6 several: Ctrl+click adds rows (the one you were on comes along)");
            p.ToggleMark(f0 + 2); Ok(p.MarkedCount == 2, "1.6 several: Ctrl+click again takes one out");
            p.ToggleMark(f0 + 1); Ok(p.MarkedCount == 0 && p.Chosen.Count == 1, "1.6 several: down to one - back to the plain selection");
            p.ClearMarks(); p.SelectIndex(f0); p.MarkTo(f0 + 3); Ok(p.MarkedCount == 4, "1.6 several: Shift+click picks the run between");
            var paths = p.Chosen.Select(x => x.Path).ToList();
            p.DoMany("copypaths"); Ok(rec.Log.Last() == "copy " + string.Join("\r\n", paths), "1.6 several: Ctrl+Shift+C copies all their paths, one per line (recorded)");
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); p.MarkTo(f0 + 3);
            p.DoMany("copyfiles"); Ok(rec.Log.Last() == "copyfiles " + string.Join("|", paths), "1.6 several: Ctrl+C copies them as files (recorded)");
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); p.MarkTo(f0 + 3);
            p.Confirm = q => { asked = q; return false; }; n0 = rec.Log.Count;
            Ok(p.DoMany("recycle") == "cancelled" && rec.Log.Count == n0 && asked.Contains("these 4 items"), "1.6 several: Delete asks first (\"" + asked.Split('\n')[0] + "\") - No touches nothing");
            p.Confirm = q => true;
            Ok(p.DoMany("recycle") == null && rec.Log.Last() == "recyclemany " + string.Join("|", paths), "1.6 several: ... Yes moves them to the Recycle Bin in one go (recorded)");
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); p.MarkTo(f0 + 2); n0 = rec.Log.Count;
            p.GoMany(false); var opened = rec.Log.Skip(n0).ToList();
            Ok(opened.Count == 3 && opened.All(l => l.StartsWith("open ")), "1.6 several: Enter opens each of them (recorded: " + opened.Count + ")");
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); p.MarkTo(f0 + 2); n0 = rec.Log.Count;
            p.GoMany(true); var folders = rec.Log.Skip(n0).ToList();
            Ok(folders.Count == 1 && folders[0].StartsWith("folder "), "1.6 several: Ctrl+Enter opens the folder they're in once, not three times");
            p.Text = "invoice-10"; p.Run(); p.SelectIndex(f0); p.MarkTo(f0 + 2);
            var mm = p.MenuFor(p.Selected).Items.OfType<System.Windows.Controls.MenuItem>().Select(m => (string)m.Header).ToList();
            Ok(mm.Contains("Open all 3") && mm.Contains("Copy 3 paths") && mm.Contains("Move 3 to the Recycle Bin"), "1.6 several: the right-click menu works on all of them (" + string.Join(", ", mm) + ")");
            p.ShowRenameBar(); Ok(!p.RenameBarOpen, "1.6 several: F2 with several picked doesn't rename (one at a time)");
            p.ClearMarks(); Ok(p.MarkedCount == 0, "1.6 several: Esc lets them go");
            p.Text = "notepad"; p.Run(); p.ToggleMark(0); Ok(p.MarkedCount == 0, "1.6 several: apps can't be picked");
            p.Close(); c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }
        static void SavedCounts()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var r = c.Searcher.Run("");
            var saved = r.Items.Where(x => x.Group == Groups.Saved).ToList();
            var inv = saved.FirstOrDefault(x => x.SavedName == "This month's invoices"); var readme = saved.FirstOrDefault(x => x.SavedName == "Website readmes");
            int direct = FileSearch.Run(c.Index.Live, FileQuery.Parse("ext:pdf invoice dm:month", Snaps.When), 5, Native.Minutes(Snaps.When.ToUniversalTime()), null).Total;
            Ok(inv != null && inv.SavedCount == direct && inv.Sub.StartsWith(Searcher.CountText(direct)), "1.6 saved searches: the empty bar shows what each one finds now (" + (inv == null ? "-" : inv.Sub) + ")");
            Ok(readme != null && readme.SavedCount == 1 && readme.Sub.StartsWith("1 match"), "1.6 saved searches: a saved search in a folder counts only in that folder");
            int runs = c.Searcher.SavedCountRuns; c.Searcher.Run("");
            Ok(c.Searcher.SavedCountRuns == runs, "1.6 saved searches: counts are kept a little while (opening the bar again runs no search)");
            var regex = new SavedSearch { Name = "rx", Query = "regex:^a.*b$" }; var sum = new SavedSearch { Name = "sum", Query = "= 2+2" }; var web = new SavedSearch { Name = "web", Query = "g weather" };
            var content = new SavedSearch { Name = "c", Query = "content: invoice total" };
            Ok(c.Searcher.SavedCount(regex) == -1 && c.Searcher.SavedCount(sum) == -1 && c.Searcher.SavedCount(web) == -1, "1.6 saved searches: regex:, sums and web searches aren't counted (no count shown)");
            int cn; ContentIndexer.Search(c.Content.Live, ContentIndex.QueryWords("invoice total"), 1, out cn);
            Ok(cn > 0 && c.Searcher.SavedCount(content) == cn, "1.6 saved searches: content: ones count the files with those words (" + c.Searcher.SavedCount(content) + ")");
            Ok(Searcher.CountText(0) == "No matches" && Searcher.CountText(1) == "1 match" && Searcher.CountText(12345) == "12,345 matches", "1.6 saved searches: the count's wording");
            c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }

        // ================================================================ FindTests.exe --bench-catchup [files]: a 200,000 file made-up tree
        public static void Bench(Action<bool, string> ok, int filesWanted)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "bench16");
            var made = new List<string>(); var madeDirs = new List<string>();
            try
            {
                var sw = Stopwatch.StartNew();
                if (!Directory.Exists(Paths.TestRoot)) madeDirs.Add(Paths.TestRoot);
                Directory.CreateDirectory(Root); madeDirs.Add(Root);
                int perLeaf = 20, leaves = Math.Max(1, filesWanted / perLeaf), tops = 20, mids = Math.Max(1, leaves / (tops * 20));
                int n = 0;
                for (int a = 0; a < tops && n < filesWanted; a++)
                    for (int b = 0; b < mids * 20 / 20 + 0 && n < filesWanted; b++)
                    {
                        var mid = Path.Combine(Root, "area" + a.ToString("00", Inv), "group" + b.ToString("00", Inv));
                        for (int l = 0; l < 20 && n < filesWanted; l++)
                        {
                            var leaf = Path.Combine(mid, "set" + l.ToString("00", Inv)); Directory.CreateDirectory(leaf); madeDirs.Add(leaf);
                            for (int k = 0; k < perLeaf && n < filesWanted; k++) { var f = Path.Combine(leaf, "item-" + k.ToString("00", Inv) + ".dat"); using (File.Create(f)) { } made.Add(f); n++; }
                        }
                        if (!madeDirs.Contains(mid)) madeDirs.Add(mid);
                    }
                foreach (var d in Directory.GetDirectories(Root)) if (!madeDirs.Contains(d)) madeDirs.Add(d);
                int nFolders = Directory.GetDirectories(Root, "*", SearchOption.AllDirectories).Length + 1;
                Console.WriteLine("     made " + n.ToString("#,0", Inv) + " files in " + nFolders.ToString("#,0", Inv) + " folders in " + sw.Elapsed.TotalSeconds.ToString("0", Inv) + " s");
                DateBack(Root);
                var s1 = Service(Root, true); s1.WalkerThreads = 4; s1.Start(true, false); s1.WaitIdle(600000);
                var walk1 = s1.LastRebuildSeconds; s1.SaveNow();
                s1.Rebuild(); Thread.Sleep(50); s1.WaitIdle(600000); var walk2 = s1.LastRebuildSeconds; s1.SaveNow(); s1.Dispose();
                var s2 = Service(Root, true); s2.WalkerThreads = 4; s2.QueueCatchUp(DateTime.UtcNow.AddDays(-1)); s2.Start(false, false); s2.WaitIdle(600000);
                var none = s2.LastCatchUpSeconds; int noneChanged = s2.CatchUpChanged; s2.Dispose();
                var rnd = new Random(5); var leafDirs = madeDirs.Where(d => Path.GetFileName(d).StartsWith("set")).ToList();
                for (int k = 0; k < 50; k++) { var f = Path.Combine(leafDirs[rnd.Next(leafDirs.Count)], "changed-" + k + ".txt"); File.WriteAllText(f, "x"); made.Add(f); }
                var s3 = Service(Root, true); s3.WalkerThreads = 4; s3.QueueCatchUp(DateTime.UtcNow.AddDays(-1)); s3.Start(false, false); s3.WaitIdle(600000);
                var some = s3.LastCatchUpSeconds; int someChanged = s3.CatchUpChanged; bool same = IndexPaths(s3.Live).SetEquals(DiskPaths(Root)); s3.Dispose();
                Console.WriteLine("     full walk " + walk1.ToString("0.00", Inv) + " s (again, warm: " + walk2.ToString("0.00", Inv) + " s); catch-up, nothing changed " + none.ToString("0.00", Inv) + " s (" + noneChanged + " listed); 50 folders changed " + some.ToString("0.00", Inv) + " s (" + someChanged + " listed)");
                Ok(same && some < walk2, "1.6 bench: catch-up on " + n.ToString("#,0", Inv) + " files: " + some.ToString("0.00", Inv) + " s vs a warm full walk " + walk2.ToString("0.00", Inv) + " s (" + (walk2 / Math.Max(0.001, some)).ToString("0.0", Inv) + "x), index = disk afterwards");
            }
            finally
            {
                foreach (var f in made) try { if (File.Exists(f)) File.Delete(f); } catch { }
                foreach (var nm in new[] { "catchup-16.bin", "catchup-16.bin.tmp" }) try { var p = Path.Combine(Paths.IndexDir, nm); if (File.Exists(p)) File.Delete(p); } catch { }
                foreach (var d in madeDirs.OrderByDescending(x => x.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            }
        }
    }
}
