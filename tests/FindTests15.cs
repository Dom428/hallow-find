// Hallow Find 1.5 tests: folder sizes (summed up the parent links, kept right through adds, size changes, removes, renames, a
// graft and Compact, rebuilt after index.bin loads - which still holds 0 for folders), size: on folders, sizes on folder rows and in
// the preview; wildcards inside words (? and * on the folded pool: parser, matching, non-ASCII names, -word, ranking, refining while
// typing, the bold letters, a brute-force check and a timing on a big made-up pool); recently opened files ranking a little higher.
// Same rules as FindTests.cs: made-up indexes in memory, the one index.bin written here goes in the test folder and is deleted again;
// nothing is launched.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HallowFind.Tests
{
    public static class Tests15
    {
        static Action<bool, string> Ok;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void All(Action<bool, string> ok)
        {
            Ok = ok;
            FolderSizes(); FolderSizesStayRight(); FolderSizesOnDisk(); SizeOnFolders();
            WildParser(); WildMatching(); WildRefine(); WildMarks(); WildBruteForce(); WildTiming();
            Boosts(); BoostRanking(); SearcherBoost();
        }

        // a small made-up index: Z:\Users\Sam\... (sizes picked so the sums are easy to check)
        static FileIndex Small(int now)
        {
            var ix = new FileIndex();
            ix.Lock.EnterWriteLock();
            try
            {
                int z = ix.AddRoot("Z:");
                int users = ix.Add(z, "Users", Native.AttrDirectory, 0, now - 50000), sam = ix.Add(users, "Sam", Native.AttrDirectory, 0, now - 50000);
                int docs = ix.Add(sam, "Documents", Native.AttrDirectory, 0, now - 100), proj = ix.Add(sam, "Projects", Native.AttrDirectory, 0, now - 100);
                int site = ix.Add(proj, "site", Native.AttrDirectory, 0, now - 100), src = ix.Add(site, "src", Native.AttrDirectory, 0, now - 100);
                ix.Add(docs, "report.pdf", 0, 2000000, now - 30);
                ix.Add(docs, "Old Report 2019.docx", 0, 40000, now - 3 * 365 * 1440);
                ix.Add(docs, "quarterly-report-final.pdf", 0, 300000000, now - 9 * 1440);
                ix.Add(docs, "café menu.png", 0, 1200, now - 40);
                ix.Add(docs, "STRASSE.txt", 0, 10, now - 40);
                ix.Add(src, "report.js", 0, 1200, now - 30);
                ix.Add(src, "main.cs", 0, 900, now - 60);
                ix.Add(site, "README.md", 0, 400, now - 60);
                ix.Add(proj, "report", Native.AttrDirectory, 0, now - 20000);
                ix.Add(proj, "empty one", Native.AttrDirectory, 0, now - 20000);
                ix.Add(docs, "rapport.txt", 0, 5, now - 400000);
            }
            finally { ix.Lock.ExitWriteLock(); }
            return ix;
        }
        static long Sz(FileIndex ix, string path) { int i = ix.Find(path); return i < 0 ? -99 : ix.Size[i]; }
        // every live folder's size against a from-scratch sum of the live files under it
        static bool SumsRight(FileIndex ix, out string why)
        {
            var want = new long[ix.Count];
            for (int i = ix.Count - 1; i >= 0; i--)
            {
                if (!ix.IsLive(i)) continue;
                long own = ix.IsDir(i) ? want[i] : ix.Size[i];
                int p = ix.Parent[i]; if (p >= 0) want[p] += own;
            }
            for (int i = 0; i < ix.Count; i++)
                if (ix.IsLive(i) && ix.IsDir(i) && ix.Size[i] != want[i]) { why = ix.FullPath(i) + " has " + ix.Size[i] + ", files under it add up to " + want[i]; return false; }
            why = null; return true;
        }

        // ---------------- folder sizes
        static void FolderSizes()
        {
            int nm = Native.Minutes(DateTime.UtcNow); var ix = Small(nm);
            long docs = 2000000 + 40000 + 300000000 + 1200 + 10 + 5, src = 1200 + 900, site = src + 400;
            Ok(Sz(ix, @"Z:\Users\Sam\Documents") == docs && Sz(ix, @"Z:\Users\Sam\Projects\site\src") == src && Sz(ix, @"Z:\Users\Sam\Projects\site") == site, "1.5 folder sizes: a folder is the files in it and in its subfolders added up");
            Ok(Sz(ix, @"Z:\Users\Sam\Projects") == site && Sz(ix, @"Z:\Users") == docs + site && Sz(ix, "Z:") == docs + site && Sz(ix, @"Z:\Users\Sam\Projects\empty one") == 0, "1.5 folder sizes: all the way up to the drive; an empty folder is 0");
            ix.Lock.EnterWriteLock();
            try
            {
                int f = ix.Find(@"Z:\Users\Sam\Projects\site\src\main.cs");
                ix.Update(f, 0, 5900, nm);
                Ok(Sz(ix, @"Z:\Users\Sam\Projects\site\src") == src + 5000 && Sz(ix, "Z:") == docs + site + 5000, "1.5 folder sizes: a file that grows adds the difference to every folder above it");
                ix.Remove(ix.Find(@"Z:\Users\Sam\Documents\quarterly-report-final.pdf"));
                Ok(Sz(ix, @"Z:\Users\Sam\Documents") == docs - 300000000 && Sz(ix, "Z:") == docs - 300000000 + site + 5000, "1.5 folder sizes: a removed file comes off");
                ix.Remove(ix.Find(@"Z:\Users\Sam\Projects\site"));
                Ok(Sz(ix, @"Z:\Users\Sam\Projects") == 0 && Sz(ix, "Z:") == docs - 300000000, "1.5 folder sizes: a removed folder takes its whole total off the folders above");
                ix.Rename(ix.Find(@"Z:\Users\Sam\Documents"), "Docs");
                Ok(Sz(ix, @"Z:\Users\Sam\Docs") == docs - 300000000, "1.5 folder sizes: a renamed folder keeps its size");
                int dl = ix.Add(ix.Find(@"Z:\Users\Sam"), "Downloads", Native.AttrDirectory, 0, nm);
                ix.Add(dl, "big.iso", 0, 4000000000L, nm);
                Ok(Sz(ix, @"Z:\Users\Sam\Downloads") == 4000000000L && Sz(ix, "Z:") == docs - 300000000 + 4000000000L, "1.5 folder sizes: sizes over 4 GB add up (64-bit)");
            }
            finally { ix.Lock.ExitWriteLock(); }
            string why; Ok(SumsRight(ix, out why), "1.5 folder sizes: after all that every folder equals a from-scratch sum" + (why == null ? "" : " - " + why));
        }
        // random changes on a bigger made-up index, then a graft and Compact: the running sums never drift from a fresh sum
        static void FolderSizesStayRight()
        {
            var ix = Synthetic.Build(60000, 3, DateTime.UtcNow); var r = new Random(11); int nm = Native.Minutes(DateTime.UtcNow);
            string why;
            Ok(SumsRight(ix, out why), "1.5 folder sizes: a 60,000 entry walk adds up as it goes" + (why == null ? "" : " - " + why));
            ix.Lock.EnterWriteLock();
            try
            {
                for (int k = 0; k < 4000; k++)
                {
                    int i = r.Next(ix.Count); if (!ix.IsLive(i) || (ix.Flags[i] & FileIndex.FRoot) != 0) continue;
                    switch (r.Next(4))
                    {
                        case 0: if (!ix.IsDir(i)) ix.Update(i, 0, r.Next(0, 9000000), nm); break;
                        case 1: if (r.Next(20) == 0 || !ix.IsDir(i)) ix.Remove(i); break;
                        case 2: if (ix.IsDir(i)) ix.Add(i, "new " + k + ".bin", 0, r.Next(1, 5000000), nm); break;
                        default: ix.Rename(i, "renamed " + k); break;
                    }
                }
            }
            finally { ix.Lock.ExitWriteLock(); }
            Ok(SumsRight(ix, out why), "1.5 folder sizes: 4,000 random changes (sizes, removes, adds, renames) keep every folder right" + (why == null ? "" : " - " + why));
            // a refresh walked on the side and grafted in (network shares), then Compact
            var side = new FileIndex(); int sroot, a;
            side.Lock.EnterWriteLock();
            try { sroot = side.AddRoot("Q:"); a = side.Add(sroot, "shared", Native.AttrDirectory, 0, nm); side.Add(a, "x.bin", 0, 7000, nm); side.Add(sroot, "y.bin", 0, 300, nm); }
            finally { side.Lock.ExitWriteLock(); }
            ix.Lock.EnterWriteLock();
            try
            {
                int target = -1; for (int i = 1; i < ix.Count && target < 0; i++) if (ix.IsLive(i) && ix.IsDir(i) && ix.FirstChild[i] >= 0 && ix.Size[i] > 0) target = i;
                long was = ix.Size[ix.Roots[0]], under = ix.Size[target];
                ix.Graft(target, side, sroot);
                Ok(ix.Size[target] == 7300 && ix.Size[ix.Roots[0]] == was - under + 7300, "1.5 folder sizes: a grafted refresh swaps the folder's total");
                ix.Compact();
            }
            finally { ix.Lock.ExitWriteLock(); }
            Ok(SumsRight(ix, out why) && ix.Deleted == 0, "1.5 folder sizes: still right after Compact" + (why == null ? "" : " - " + why));
        }
        // index.bin: folders written as 0 (the format Hallow Files reads is unchanged), summed again on load
        static void FolderSizesOnDisk()
        {
            int nm = Native.Minutes(DateTime.UtcNow); var ix = Small(nm);
            var bin = Path.Combine(Paths.IndexDir, "sizes-15.bin");
            try
            {
                ix.Lock.EnterReadLock(); try { ix.Save(bin); } finally { ix.Lock.ExitReadLock(); }
                // read the raw size array back: header, roots, n, parent[] flags[] size[]
                bool zero = true; int n;
                using (var rd = new BinaryReader(File.OpenRead(bin)))
                {
                    rd.ReadInt32(); rd.ReadInt32(); rd.ReadInt64(); rd.ReadDouble();
                    int rc = rd.ReadInt32(); for (int k = 0; k < rc; k++) rd.ReadString();
                    n = rd.ReadInt32(); rd.ReadBytes(n * 4); var flags = rd.ReadBytes(n);
                    for (int i = 0; i < n; i++) { long s = rd.ReadInt64(); if ((flags[i] & FileIndex.FDir) != 0 && s != 0) zero = false; }
                }
                Ok(zero && n == ix.LiveCount, "1.5 folder sizes: index.bin still writes 0 for folders (same format as 1.4 - Hallow Files reads it)");
                var back = FileIndex.Load(bin); string why;
                Ok(back != null && Sz(back, @"Z:\Users\Sam\Documents") == Sz(ix, @"Z:\Users\Sam\Documents") && Sz(back, "Z:") == Sz(ix, "Z:") && SumsRight(back, out why), "1.5 folder sizes: summed again when index.bin loads");
            }
            finally { foreach (var p in new[] { bin, bin + ".tmp" }) if (File.Exists(p)) File.Delete(p); }
        }
        static List<string> Names(FileIndex ix, string query, int max)
        {
            var now = DateTime.Now; var r = FileSearch.Run(ix, FileQuery.Parse(query, now), max, Native.Minutes(now.ToUniversalTime()), null);
            return r.Top.Select(h => h.Name).ToList();
        }
        static void SizeOnFolders()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            var q = FileQuery.Parse("folder: size:>1mb", now);
            Ok(q.FoldersOnly && !q.FilesOnly && q.MinSize == 1048577, "1.5: folder: with size: asks for folders (in any order: " + (FileQuery.Parse("size:>1mb folder:", now).FilesOnly ? "no" : "yes") + ")");
            Ok(FileQuery.Parse("size:>1mb", now).FilesOnly && FileQuery.Parse("size:empty", now).FilesOnly && FileQuery.Parse("file: size:<1kb", now).FilesOnly, "size: on its own is still files only (as before)");
            var big = Names(ix, "folder: size:>1mb", 50);
            Ok(big.OrderBy(x => x).SequenceEqual(new[] { "Documents", "Sam", "Users" }), "1.5: folder: size:>1mb = the folders with more than 1 MB in them (" + string.Join(", ", big) + ")");
            Ok(Names(ix, "folder: size:empty", 50).OrderBy(x => x).SequenceEqual(new[] { "empty one", "report" }) && Names(ix, "folder: site size:1kb..10kb", 50).SequenceEqual(new[] { "site" }), "1.5: folder: size:empty / a range on folders");
            Ok(Names(ix, "size:>1mb", 50).OrderBy(x => x).SequenceEqual(new[] { "quarterly-report-final.pdf", "report.pdf" }), "size:>1mb alone still lists files only");
            var hit = FileSearch.Run(ix, FileQuery.Parse("documents", now), 5, nm, null).Top.First(h => h.IsDir);
            var row = Searcher.FileResult(hit, new List<string> { "documents" }, nm);
            Ok(row.Sub.Contains("288.1 MB") || row.Sub.Contains(Searcher.Size(hit.Size)), "1.5: a folder row shows its size (" + row.Sub + ")");
            Ok(row.FolderSize == hit.Size && Searcher.FileResult(FileSearch.Run(ix, FileQuery.Parse("main.cs", now), 5, nm, null).Top[0], null, nm).FolderSize == -1, "1.5: the preview gets the folder's size (files keep their own)");
        }

        // ---------------- wildcards inside words
        static void WildParser()
        {
            var now = DateTime.Now;
            Ok(FileQuery.Parse("rep*rt", now).Terms.SequenceEqual(new[] { "rep*rt" }) && FileQuery.Parse("IMG_20??", now).Terms.SequenceEqual(new[] { "img_20??" }), "1.5 wildcards: ? and * inside a word stay in it");
            Ok(FileQuery.Parse("*report*", now).Terms.SequenceEqual(new[] { "report" }) && FileQuery.Parse("a**b", now).Terms.SequenceEqual(new[] { "a*b" }) && FileQuery.Parse("*", now).IsEmpty, "1.5 wildcards: * at either end means nothing (dropped, as before); ** is one *");
            var q = FileQuery.Parse("*.pdf -dr?ft file:inv*ce", now);
            Ok(q.Exts.Contains("pdf") && q.NotTerms.SequenceEqual(new[] { "dr?ft" }) && q.Terms.SequenceEqual(new[] { "inv*ce" }) && q.FilesOnly, "1.5 wildcards: *.pdf is still a type; -word and file:word can have them too");
            Ok(FileQuery.Parse("path:src*app", now).PathTerms.SequenceEqual(new[] { "src*app" }) && FileQuery.IsWild("a?") && !FileQuery.IsWild("abc"), "1.5 wildcards: path terms are left as they are");
        }
        static void WildMatching()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            Func<string, List<string>> run = t => Names(ix, t, 50).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var reports = new[] { "Old Report 2019.docx", "quarterly-report-final.pdf", "report", "report.js", "report.pdf" };
            Ok(run("rep*rt").SequenceEqual(reports), "1.5 wildcards: rep*rt finds every report (" + string.Join(", ", run("rep*rt")) + ")");
            Ok(run("r?p*rt").SequenceEqual(reports.Concat(new[] { "rapport.txt" }).OrderBy(x => x, StringComparer.Ordinal)), "1.5 wildcards: ? is exactly one character (r?p*rt finds rapport too)");
            Ok(run("re?ort").SequenceEqual(reports) && run("rep??rt").Count == 0 && run("re*o*t.pdf").SequenceEqual(new[] { "report.pdf" }) && run("re*o*t*.pdf").SequenceEqual(new[] { "quarterly-report-final.pdf", "report.pdf" }), "1.5 wildcards: re?ort yes, rep??rt no, several *s in order");
            Ok(run("q*final").SequenceEqual(new[] { "quarterly-report-final.pdf" }) && run("final*q").Count == 0, "1.5 wildcards: the pieces must come in order");
            Ok(run("caf?").SequenceEqual(new[] { "café menu.png" }) && run("CAFÉ*png").SequenceEqual(new[] { "café menu.png" }) && run("cafe*png").Count == 0, "1.5 wildcards: ? stands for a non-ASCII letter too; non-ASCII pieces are checked exactly");
            Ok(run("st?asse").SequenceEqual(new[] { "STRASSE.txt" }) && run("r*t -q*final -old").SequenceEqual(new[] { "Projects", "STRASSE.txt", "rapport.txt", "report", "report.js", "report.pdf" }), "1.5 wildcards: any case; -word with wildcards leaves names out");
            Ok(run("rep*rt ext:pdf").SequenceEqual(new[] { "quarterly-report-final.pdf", "report.pdf" }) && run("in:projects r*t").SequenceEqual(new[] { "report", "report.js" }), "1.5 wildcards: with filters");
            var top = Names(ix, "rep*rt", 3);
            Ok(top[0] == "report" || top[0] == "report.pdf", "1.5 wildcards: a match of the whole name still ranks first (" + string.Join(", ", top) + ")");
        }
        // typing a wildcard word letter by letter, with the refine cache: always the same as a fresh search
        static void WildRefine()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Synthetic.Build(40000, 21, DateTime.UtcNow);
            bool same = true; string where = "";
            foreach (var word in new[] { "re*o?t final", "s?mm*r 20", "d*g*n c?st" })
            {
                var cache = new SearchCache();
                for (int k = 1; k <= word.Length; k++)
                {
                    var t = word.Substring(0, k);
                    var a = FileSearch.Run(ix, FileQuery.Parse(t, now), 20, nm, cache); var b = FileSearch.Run(ix, FileQuery.Parse(t, now), 20, nm, null);
                    if (a.Total != b.Total || !a.Top.Select(h => h.Id).SequenceEqual(b.Top.Select(h => h.Id))) { same = false; where = t; }
                }
            }
            Ok(same, "1.5 wildcards: typing them keystroke by keystroke (refining) = a fresh search every time" + (same ? "" : " - differs at \"" + where + "\""));
        }
        static void WildMarks()
        {
            Func<string, string, string> marks = (text, w) => { var m = new bool[text.Length]; SearchPopup.MarkWord(text.ToLowerInvariant(), w, m); return new string(m.Select(x => x ? '^' : '.').ToArray()); };
            Ok(marks("report.pdf", "r?p*rt") == "^.^.^^...." && marks("Old Report", "rep*rt") == "....^^^.^^" && marks("report", "rep") == "^^^...", "1.5 wildcards: the bold letters are the ones typed (not what ? or * stood for)");
            int end; Ok(FileQuery.WildFind("quarterly-report", "q*rep?rt", out end) == 0 && end == 16 && FileQuery.WildFind("abc", "c*a", out end) == -1, "1.5 wildcards: WildFind start / end");
        }
        // against a brute force on the names as strings (100,000 made-up entries)
        static void WildBruteForce()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Synthetic.Build(100000, 33, DateTime.UtcNow);
            bool all = true; var said = new List<string>();
            foreach (var w in new[] { "rep*rt", "img_20??", "s?mm*r", "d?ag*n", "a*e*i*o", "?", "b??k", "x-v?", ".?s", "e*e*e" })
            {
                int want = 0;
                for (int i = 0; i < ix.Count; i++)
                {
                    if (!ix.IsLive(i)) continue;   // (roots too: a search with words looks at them)
                    int e; if (FileQuery.WildFind(ix.Name(i).ToLowerInvariant(), w, out e) >= 0) want++;
                }
                var got = FileSearch.Run(ix, FileQuery.Parse(w, now), 8, nm, null).Total;
                said.Add(w + " " + got); if (got != want) { all = false; said[said.Count - 1] += " (want " + want + ")"; }
            }
            Ok(all, "1.5 wildcards: the same matches as a brute force on the names (" + string.Join(", ", said) + ")");
        }
        // the folded pool, 1.5 million made-up entries: wildcard words must stay as quick as plain ones
        static void WildTiming()
        {
            var ix = Synthetic.Build(1500000, 42, DateTime.UtcNow); int nm = Native.Minutes(DateTime.UtcNow); var now = DateTime.Now;
            for (int i = 0; i < 3; i++) { FileSearch.Run(ix, FileQuery.Parse("rep*rt", now), 8, nm, null); FileSearch.Run(ix, FileQuery.Parse("report", now), 8, nm, null); }
            var wild = new[] { "rep*rt", "img_20??", "s?mm*r", "d?agon*castle", "b*d*t 2019", "*.p?f", "a*e*i", "e?e", "x*z", "pl?n ext:pdf" };
            var plain = new[] { "report", "img_2024", "summer", "dragon castle", "budget 2019", "pdf", "ai", "ee", "xz", "plan ext:pdf" };
            Func<string[], List<double>> time = qs => { var l = new List<double>(); for (int pass = 0; pass < 5; pass++) foreach (var t in qs) { var r = FileSearch.Run(ix, FileQuery.Parse(t, now), 8, nm, null); if (pass > 0) l.Add(r.Ms); } l.Sort(); return l; };
            var tw = time(wild); var tp = time(plain);
            double wm = tw[tw.Count / 2], wp95 = tw[(int)Math.Ceiling(tw.Count * 0.95) - 1], pm = tp[tp.Count / 2];
            // typing a wildcard word with the refine cache
            var typed = new List<double>();
            foreach (var word in new[] { "rep*rt final", "img_20?? 3", "d?agon*castle" })
            {
                var cache = new SearchCache();
                for (int k = 1; k <= word.Length; k++) { var r = FileSearch.Run(ix, FileQuery.Parse(word.Substring(0, k), now), 8, nm, cache); typed.Add(r.Ms); }
            }
            typed.Sort(); double tp95 = typed[(int)Math.Ceiling(typed.Count * 0.95) - 1];
            Console.WriteLine("     1.5 wildcards on 1.5 M entries: median " + wm.ToString("0.0", Inv) + " ms, p95 " + wp95.ToString("0.0", Inv) + " ms (plain words: median " + pm.ToString("0.0", Inv) + " ms); typing p95 " + tp95.ToString("0.0", Inv) + " ms");
            Ok(wm < 30 && wp95 < 60, "1.5 wildcards: 1.5 M entries - median " + wm.ToString("0.0", Inv) + " ms (< 30 ms), p95 " + wp95.ToString("0.0", Inv) + " ms (< 60 ms)");
            Ok(wm < Math.Max(3 * pm, pm + 10), "1.5 wildcards: about as quick as plain words (" + wm.ToString("0.0", Inv) + " vs " + pm.ToString("0.0", Inv) + " ms median) - no name strings are built");
            Ok(tp95 < 30, "1.5 wildcards: p95 while typing one " + tp95.ToString("0.0", Inv) + " ms (< 30 ms)");
            ix = null; GC.Collect();
        }

        // ---------------- recently opened files rank a little higher
        static void Boosts()
        {
            int now = 10000000; var h = new History(null);
            h.Note(@"Z:\a\today.txt", false, now - 60); h.Note(@"Z:\a\often.txt", false, now - 100); h.Note(@"Z:\a\often.txt", false, now - 90); h.Note(@"Z:\a\often.txt", false, now - 80);
            h.Note(@"Z:\a\long ago.txt", false, now - 200 * 1440);
            var b = h.RecentBoosts(now);
            Ok(b.ContainsKey(@"Z:\a\today.txt") && b[@"Z:\a\today.txt"] >= 95 && b[@"Z:\a\today.txt"] <= 100 && b[@"Z:\a\often.txt"] == History.BoostMax, "1.5 recent ranking: a file opened today gets ~100 points, one opened often the most (" + History.BoostMax + ")");
            Ok(!b.ContainsKey(@"Z:\a\long ago.txt") && !b.ContainsKey(@"Z:\a"), "1.5 recent ranking: a file opened once months ago gets nothing; folders aren't boosted");
            Ok(b.ContainsKey(@"z:\A\TODAY.TXT"), "1.5 recent ranking: paths compare without case");
        }
        static void BoostRanking()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            Func<string, Dictionary<string, int>, List<string>> run = (t, boost) => { var q = FileQuery.Parse(t, now); q.Boost = boost; return FileSearch.Run(ix, q, 20, nm, null).Top.Select(x => x.Name).ToList(); };
            var plain = run("report", null);
            var lifted = run("report", new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { @"Z:\Users\Sam\Projects\site\src\report.js", 100 } });
            Ok(plain.IndexOf("report.pdf") < plain.IndexOf("report.js") && lifted.IndexOf("report.js") < lifted.IndexOf("report.pdf"), "1.5 recent ranking: a recently opened file climbs above an equally good match (" + string.Join(", ", lifted.Take(4)) + ")");
            var old = run("report", new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { @"Z:\Users\Sam\Documents\Old Report 2019.docx", History.BoostMax } });
            Ok(old.IndexOf("report.pdf") < old.IndexOf("Old Report 2019.docx"), "1.5 recent ranking: only a little - a much better name match still wins");
            Ok(run("report", new Dictionary<string, int> { { @"Z:\nowhere\report.txt", 150 } }).SequenceEqual(plain) && run("main", new Dictionary<string, int>()).SequenceEqual(new[] { "main.cs" }), "1.5 recent ranking: a path that isn't in the index changes nothing");
            var q1 = FileQuery.Parse("report", now); q1.Boost = new Dictionary<string, int> { { "x", 1 } };
            Ok(q1.FilterKey == FileQuery.Parse("report", now).FilterKey, "1.5 recent ranking: ranking only (the typing cache is still reused)");
        }
        static void SearcherBoost()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            var s = new Searcher { Index = () => ix, S = new FindSettings(), History = new History(null), Now = () => now };
            s.S.RememberOpened = true; s.S.WebFallback = false;
            Func<string, List<string>> files = t => s.Run(t).Items.Where(x => x.Group == Groups.Files).Select(x => x.Title).ToList();
            var before = files("report");
            s.NoteOpened(@"Z:\Users\Sam\Projects\site\src\report.js", false);
            var after = files("report");
            Ok(before.IndexOf("report.js") > before.IndexOf("report.pdf") && after.IndexOf("report.js") < after.IndexOf("report.pdf"), "1.5 recent ranking: opening a file from the bar lifts it in the next search (" + string.Join(", ", after.Take(3)) + ")");
            var scoped = s.Run("report", @"Z:\Users\Sam").Items.Select(x => x.Title).ToList();
            Ok(scoped.IndexOf("report.js") < scoped.IndexOf("report.pdf"), "1.5 recent ranking: in a folder-scoped search too");
            s.S.RememberOpened = false;
            Ok(files("report").SequenceEqual(before), "1.5 recent ranking: off with \"Remember what I open\"");
        }
    }
}
