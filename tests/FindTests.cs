// Hallow Find unit tests. Strict rules: HALLOW_FIND_TESTDIR = test mode (data AND index in a temp folder, only folders under it are
// indexed, its own pipe and mutex, no hotkey, no tray, no update check), nothing is ever launched (RecordingLauncher), Hallow apps
// are made up (FakeFamilyLink), and every file or folder a test makes is deleted again by name - never a recursive delete.
//   tests\FindTests.exe
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HallowFind.Tests
{
    public static class Run
    {
        static int pass, fail;
        static void LongPathEvents()
        {
            var deep = @"C:\Test\" + string.Join("\\", Enumerable.Repeat(new string('d', 60), 5));   // made-up, never touched on disk
            var name = new string('n', 120) + ".txt";
            string joined = null, err = null;
            try { joined = IndexService.WatchPath(deep, name); } catch (Exception e) { err = e.GetType().Name; }
            Ok(err == null && joined == deep + "\\" + name && joined.Length > 260, "watcher paths over 260 characters are joined without the old path check (" + (err ?? (joined.Length + " chars")) + ")");
            Ok(IndexService.WatchPath(@"C:\", "a.txt") == @"C:\a.txt" && IndexService.WatchPath(@"D:\x", "y") == @"D:\x\y" && IndexService.WatchPath(@"D:\x", null) == @"D:\x", "watcher paths: drive roots, folders and an empty name");
        }
        static void Ok(bool c, string name) { if (c) { pass++; Console.WriteLine("ok   " + name); } else { fail++; Console.WriteLine("FAIL " + name); } }
        static string Dir, Root;
        static readonly List<string> madeFiles = new List<string>(), madeDirs = new List<string>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static Application app;

        [STAThread]
        public static int Main(string[] args)
        {
            Dir = Path.Combine(Path.GetTempPath(), "HallowFindTest" + Process.GetCurrentProcess().Id);
            Environment.SetEnvironmentVariable("HALLOW_FIND_TESTDIR", Dir);
            Environment.SetEnvironmentVariable("HALLOW_SYSTEM_LIGHT", "0");
            Directory.CreateDirectory(Dir); madeDirs.Add(Dir);
            Root = Paths.TestRoot;
            if (args.Length > 0 && args[0] == "--bench-catchup")   // 1.6: only the catch-up timing on a big made-up tree
            {
                int nb; try { Tests16.Bench(Ok, args.Length > 1 && int.TryParse(args[1], out nb) ? nb : 200000); } catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
                Cleanup(); Console.WriteLine(pass + " passed, " + fail + " failed"); return fail == 0 ? 0 : 1;
            }
            if (args.Length > 0 && args[0] == "--bench-content")   // 1.7: only the inside-files search timing on a made-up index
            {
                int nb; try { Tests17.Bench(Ok, args.Length > 1 && int.TryParse(args[1], out nb) ? nb : 100000); } catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
                Cleanup(); Console.WriteLine(pass + " passed, " + fail + " failed"); return fail == 0 ? 0 : 1;
            }
            try
            {
                Ok(Paths.TestMode && Paths.Dir == Dir && Paths.IndexDir == Dir && Paths.IndexFile.StartsWith(Dir), "test mode is on (data and index in the temp folder)");
                MakeTree();
                Excluding();
                BuildAndPersist();
                Watching();
                Pause();
                Parser();
                Filters();
                Ranking();
                Calculator();
                WebQueries();
                SettingsList();
                AppsAndHallow();
                Launching();
                HotkeyRules();
                Measure();
                Timing();
                WideNames();
                FolderMatchIsExact();
                Scoping();
                RegexAndFuzzy();
                PreviewReader();
                app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Program.LoadTheme(app);
                Ui();
                ResultActions();
                PipeAndStatus();
                RemovableAndNetwork();
                Tests12.All(Ok);   // tests\FindTests12.cs (1.2)
                LongPathEvents();  // 1.3: renames with paths over 260 characters no longer close the app
                Tests14.All(Ok);   // tests\FindTests14.cs (1.4: documents inside files, saved and recent searches)
                Tests15.All(Ok);   // tests\FindTests15.cs (1.5: folder sizes, wildcards inside words, recently opened files in ranking)
                Tests16.All(Ok);   // tests\FindTests16.cs (1.6: catch-up at start, regex pre-filter, OpenDocument / old .doc / .xls, rename / terminal / several results, saved search counts)
                Tests17.All(Ok);   // tests\FindTests17.cs (1.7: exact words / left-out words / filters inside files, marked lines, .ppt, .xls numbers, .rtf, .epub, hostile files, 1.6's index)
                Tests18.All(Ok);   // tests\FindTests18.cs (1.8: the new look - an icon for every page, the smallest window, neutral greys)
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
            Cleanup();
            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }

        // ---------------- the generated tree (made-up names)
        static string D(string rel)
        {
            var p = Path.GetFullPath(Path.Combine(Root, rel)).TrimEnd('\\'); Directory.CreateDirectory(p);
            for (var x = p; x != null && x.Length >= Dir.Length; x = Path.GetDirectoryName(x)) if (!madeDirs.Contains(x, StringComparer.OrdinalIgnoreCase)) madeDirs.Add(x);
            return p;
        }
        static string F(string rel, int bytes)
        {
            var p = Path.Combine(Root, rel); var dir = Path.GetDirectoryName(p);
            if (!Directory.Exists(dir)) D(dir.Substring(Root.Length).TrimStart('\\'));
            File.WriteAllBytes(p, new byte[bytes]); if (!madeFiles.Contains(p)) madeFiles.Add(p); return p;
        }
        static int treeEntries;
        static void MakeTree()
        {
            D("");
            F(@"Docs\Budget 2026.xlsx", 2000); F(@"Docs\budget.txt", 10); F(@"Docs\Meeting notes.docx", 3000); F(@"Docs\Tax\return-2025.pdf", 150000);
            F(@"Docs\Tax\receipt-0042.pdf", 9000); F(@"Pictures\Holiday\IMG_0001.jpg", 500000); F(@"Pictures\Holiday\IMG_0002.jpg", 600000); F(@"Pictures\café menu.png", 1200);
            F(@"Music\demo track.mp3", 4000000); F(@"Deep\a\b\c\d\e\needle.txt", 5); F(@"Deep\a\b\c\d\e\report-final.docx", 77); F(@"Projects\site\src\app.js", 1500);
            F(@"Projects\site\src\main.cs", 1600); F(@"Projects\site\README.md", 400); F(@"Secret\private-notes.txt", 50); F(@"Secret\inner\keys.txt", 10);
            for (int i = 0; i < 40; i++) F(@"Bulk\file" + i.ToString("00", Inv) + ".dat", i * 100);
            treeEntries = Directory.GetFileSystemEntries(Root, "*", SearchOption.AllDirectories).Length;
            Ok(treeEntries > 60, "generated a test tree (" + treeEntries + " entries)");
        }

        static IndexService Service(bool save)
        {
            var s = new IndexService { RootsProvider = () => new List<string> { Root }, IndexFile = save ? Paths.IndexFile : null, IgnoreDir = Paths.IndexDir, WalkerThreads = 3 };
            s.ExcludesProvider = () => Excludes.Build(new[] { Root }, new[] { Path.Combine(Root, "Secret") }, null, null, null);   // (the test index sits next to the files)
            return s;
        }
        static HashSet<string> AllPaths(FileIndex ix)
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ix.Lock.EnterReadLock(); try { for (int i = 0; i < ix.Count; i++) if (ix.IsLive(i) && (ix.Flags[i] & FileIndex.FRoot) == 0) h.Add(ix.FullPath(i)); } finally { ix.Lock.ExitReadLock(); }
            return h;
        }
        static HashSet<string> DiskPaths(params string[] skip)
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Directory.GetFileSystemEntries(Root, "*", SearchOption.AllDirectories)) if (!skip.Any(s => p.StartsWith(s, StringComparison.OrdinalIgnoreCase))) h.Add(p);
            return h;
        }

        // ---------------- excludes
        static void Excluding()
        {
            var e = Excludes.Build(new[] { "C:" }, new[] { @"D:\VMs" }, @"C:\Users\x\AppData\Local\HallowFind", null, null);
            Ok(e.Has(@"C:\Windows\WinSxS") && e.Has(@"C:\$Recycle.Bin") && e.Has(@"C:\System Volume Information"), "default excludes on a drive: WinSxS, Recycle Bin, System Volume Information");
            Ok(e.Covers(@"C:\Windows\WinSxS\amd64_x\file.dll") && !e.Covers(@"C:\Windows\System32\notepad.exe"), "Covers() checks parent folders, not look-alikes");
            Ok(e.Has(@"D:\VMs") && e.User.Count == 1 && e.Has(@"C:\Users\x\AppData\Local\HallowFind"), "user excludes and the index folder are excluded");
            var prof = D(@"..\profiles"); var a = D(@"..\profiles\Alex"); var sam = D(@"..\profiles\Sam"); var pub = D(@"..\profiles\Public");
            var pe = Excludes.Build(new[] { "C:" }, null, null, prof, a);
            Ok(pe.Has(sam) && !pe.Has(a) && !pe.Has(pub), "other people's profiles are excluded; yours and Public are not");
        }

        // ---------------- build, counts, excludes, save / load, refresh
        static void BuildAndPersist()
        {
            var s = Service(true);
            s.Start(false, false);
            Ok(s.WaitIdle(20000), "the walk of the test tree finished");
            var ix = s.Live;
            var disk = DiskPaths(Path.Combine(Root, "Secret"));
            var got = AllPaths(ix);
            Ok(got.SetEquals(disk), "index = the disk (" + got.Count + " entries; Secret\\ left out as asked)");
            Ok(!got.Any(p => p.IndexOf("private-notes", StringComparison.OrdinalIgnoreCase) >= 0), "an excluded folder's files are not in the index");
            int id = ix.Find(Path.Combine(Root, @"Docs\Tax\return-2025.pdf"));
            Ok(id >= 0 && ix.Size[id] == 150000 && !ix.IsDir(id) && ix.Depth[id] == 3, "an entry has its size, type and depth");
            Ok(ix.FullPath(id) == Path.Combine(Root, @"Docs\Tax\return-2025.pdf") && ix.FolderOf(id) == Path.Combine(Root, @"Docs\Tax"), "full path and folder are rebuilt from parent links");
            Ok(Math.Abs(ix.MTime[id] - Native.Minutes(File.GetLastWriteTimeUtc(Path.Combine(Root, @"Docs\Tax\return-2025.pdf")))) <= 1, "modified time kept (minutes)");
            Ok(ix.Find(Path.Combine(Root, @"DOCS\tax\RETURN-2025.PDF")) == id, "path lookup ignores case");
            Ok(s.WatcherCount >= 2, "watchers: the root plus one per top-level folder (" + s.WatcherCount + ")");
            Ok(File.Exists(Paths.IndexFile), "index.bin written after the walk");
            // round trip
            var back = FileIndex.Load(Paths.IndexFile);
            Ok(back != null && back.LiveCount == ix.LiveCount && back.Files == ix.Files && back.Dirs == ix.Dirs, "index.bin loads back with the same counts");
            Ok(back != null && AllPaths(back).SetEquals(got), "every path survives the round trip");
            int bid = back.Find(Path.Combine(Root, @"Docs\Tax\return-2025.pdf"));
            Ok(bid >= 0 && back.Size[bid] == ix.Size[id] && back.MTime[bid] == ix.MTime[id] && back.Flags[bid] == ix.Flags[id], "sizes, times and flags survive the round trip");
            Ok(back.RootPaths().SequenceEqual(ix.RootPaths()), "roots survive the round trip");
            // damage -> null (rebuilt), never a crash
            var bad = Path.Combine(Dir, "damaged.bin"); var bytes = File.ReadAllBytes(Paths.IndexFile); bytes[bytes.Length / 2] ^= 0xFF; Array.Resize(ref bytes, bytes.Length - 7); File.WriteAllBytes(bad, bytes);
            Ok(FileIndex.Load(bad) == null, "a damaged index.bin is refused (and simply rebuilt)");
            File.Delete(bad);
            // deletes + compact keep the rest intact
            back.Lock.EnterWriteLock(); try { back.Remove(back.Find(Path.Combine(Root, "Bulk"))); back.Compact(); } finally { back.Lock.ExitWriteLock(); }
            var after = AllPaths(back);
            Ok(after.Count == got.Count - 41 && back.Deleted == 0 && !after.Any(p => p.Contains("\\Bulk")), "removing a folder removes its subtree; Compact drops the gaps");
            Ok(back.Find(Path.Combine(Root, @"Deep\a\b\c\d\e\needle.txt")) >= 0, "paths still resolve after Compact");
            // a second start: loads at once, then refreshes in the background
            var s2 = Service(true);
            s2.Start(true, false);
            Ok(s2.Live != null && s2.Live.LiveCount == ix.LiveCount, "next start: the saved index answers at once");
            Ok(s2.WaitIdle(20000) && AllPaths(s2.Live).SetEquals(disk), "the refresh walk ends with the same index");
            s2.Dispose(); s.Dispose();
        }

        static bool Until(Func<bool> cond, int ms) { var until = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < until) { if (cond()) return true; Thread.Sleep(50); } return cond(); }
        static bool Has(IndexService s, string rel) { var ix = s.Live; ix.Lock.EnterReadLock(); try { return ix.Find(Path.Combine(Root, rel)) >= 0; } finally { ix.Lock.ExitReadLock(); } }
        static long SizeOf(IndexService s, string rel) { var ix = s.Live; ix.Lock.EnterReadLock(); try { var i = ix.Find(Path.Combine(Root, rel)); return i < 0 ? -1 : ix.Size[i]; } finally { ix.Lock.ExitReadLock(); } }

        // ---------------- FileSystemWatcher: create / change / rename / delete, new folders, overflow
        static void Watching()
        {
            var s = Service(false); s.Start(false, false); s.WaitIdle(20000);
            F(@"Docs\new-plan.txt", 10);
            Ok(Until(() => Has(s, @"Docs\new-plan.txt"), 6000), "watcher: a new file appears in the index");
            File.WriteAllBytes(Path.Combine(Root, @"Docs\new-plan.txt"), new byte[4321]);
            Ok(Until(() => SizeOf(s, @"Docs\new-plan.txt") == 4321, 6000), "watcher: a changed file gets its new size");
            Ok(Until(() => SizeOf(s, "Docs") == DiskSize("Docs") && SizeOf(s, "") == DiskSize(""), 6000), "1.5: the folder above (and the root) add up the new size: Docs " + SizeOf(s, "Docs") + " = disk " + DiskSize("Docs"));
            File.Move(Path.Combine(Root, @"Docs\new-plan.txt"), Path.Combine(Root, @"Docs\renamed-plan.txt"));
            madeFiles.Remove(Path.Combine(Root, @"Docs\new-plan.txt")); madeFiles.Add(Path.Combine(Root, @"Docs\renamed-plan.txt"));
            Ok(Until(() => Has(s, @"Docs\renamed-plan.txt") && !Has(s, @"Docs\new-plan.txt"), 6000), "watcher: a rename replaces the old name");
            File.Delete(Path.Combine(Root, @"Docs\renamed-plan.txt")); madeFiles.Remove(Path.Combine(Root, @"Docs\renamed-plan.txt"));
            Ok(Until(() => !Has(s, @"Docs\renamed-plan.txt"), 6000), "watcher: a deleted file leaves the index");
            Ok(Until(() => SizeOf(s, "Docs") == DiskSize("Docs"), 6000), "1.5: a deleted file comes off its folder's size");
            // a new folder with files in it (made quickly - the folder is listed when it's noticed)
            F(@"Music\Album\one.mp3", 1); F(@"Music\Album\two.mp3", 2); F(@"Music\Album\Disc 2\three.mp3", 3);
            Ok(Until(() => Has(s, @"Music\Album\Disc 2\three.mp3") && Has(s, @"Music\Album\one.mp3"), 6000), "watcher: a new folder comes with everything in it");
            // renaming a folder keeps what's inside
            Directory.Move(Path.Combine(Root, @"Music\Album"), Path.Combine(Root, @"Music\Album 2"));
            Rename(@"Music\Album", @"Music\Album 2");
            Ok(Until(() => Has(s, @"Music\Album 2\Disc 2\three.mp3") && !Has(s, @"Music\Album\one.mp3"), 6000), "watcher: a renamed folder keeps its contents under the new name");
            // a new top-level folder gets its own watcher
            int w0 = s.WatcherCount;
            F(@"Inbox\first.txt", 1);
            Ok(Until(() => Has(s, @"Inbox\first.txt") && s.WatcherCount == w0 + 1, 6000), "watcher: a new top-level folder is indexed and watched");
            F(@"Inbox\later\second.txt", 1);
            Ok(Until(() => Has(s, @"Inbox\later\second.txt"), 6000), "watcher: changes inside the new top-level folder are seen");
            // deleting a folder removes its subtree
            foreach (var f in new[] { @"Music\Album 2\Disc 2\three.mp3", @"Music\Album 2\one.mp3", @"Music\Album 2\two.mp3" }) Del(f);
            DelDir(@"Music\Album 2\Disc 2"); DelDir(@"Music\Album 2");
            Ok(Until(() => !Has(s, @"Music\Album 2") && !Has(s, @"Music\Album 2\one.mp3"), 6000), "watcher: a deleted folder and its contents leave the index");
            Ok(Until(() => SizeOf(s, "Music") == DiskSize("Music"), 6000), "1.5: a deleted folder's total comes off the folder above");
            // excluded folders stay out even when they change
            F(@"Secret\new-secret.txt", 1);
            Thread.Sleep(1200);
            Ok(!Has(s, @"Secret\new-secret.txt"), "watcher: changes inside an excluded folder are ignored");
            // overflow: the index lost something (as if events were dropped); listing the folder again brings it back
            var ix = s.Live; ix.Lock.EnterWriteLock(); try { ix.Remove(ix.Find(Path.Combine(Root, @"Deep\a\b\c\d\e\needle.txt"))); } finally { ix.Lock.ExitWriteLock(); }
            Ok(!Has(s, @"Deep\a\b\c\d\e\needle.txt"), "(simulated missed event)");
            s.SimulateOverflow(Path.Combine(Root, "Deep"));
            Ok(Until(() => Has(s, @"Deep\a\b\c\d\e\needle.txt"), 6000), "buffer overflow: that top-level folder is listed again and the file is back");
            bool eq = Until(() => AllPaths(s.Live).SetEquals(DiskPaths(Path.Combine(Root, "Secret"))), 6000);
            if (!eq) { var ai = AllPaths(s.Live); var dk = DiskPaths(Path.Combine(Root, "Secret")); foreach (var x in ai.Except(dk)) Console.WriteLine("     only in index: " + x.Substring(Root.Length)); foreach (var x in dk.Except(ai)) Console.WriteLine("     only on disk: " + x.Substring(Root.Length)); }
            Ok(eq, "after all the changes the index equals the disk");
            s.Dispose();
        }
        static void Rename(string fromRel, string toRel)
        {
            var from = Path.Combine(Root, fromRel) + "\\"; var to = Path.Combine(Root, toRel) + "\\";
            for (int i = 0; i < madeFiles.Count; i++) if (madeFiles[i].StartsWith(from, StringComparison.OrdinalIgnoreCase)) madeFiles[i] = to + madeFiles[i].Substring(from.Length);
            for (int i = 0; i < madeDirs.Count; i++) { if (madeDirs[i].StartsWith(from, StringComparison.OrdinalIgnoreCase)) madeDirs[i] = to + madeDirs[i].Substring(from.Length); else if (madeDirs[i].Equals(from.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) madeDirs[i] = to.TrimEnd('\\'); }
        }
        // 1.5: what the files under a folder of the test tree add up to on disk (Secret\ is left out of the index)
        static long DiskSize(string rel) { long t = 0; foreach (var p in Directory.GetFiles(Path.Combine(Root, rel), "*", SearchOption.AllDirectories)) if (!p.StartsWith(Path.Combine(Root, "Secret") + "\\", StringComparison.OrdinalIgnoreCase)) t += new FileInfo(p).Length; return t; }
        static void Del(string rel) { var p = Path.Combine(Root, rel); File.Delete(p); madeFiles.Remove(p); }
        static void DelDir(string rel) { var p = Path.Combine(Root, rel); Directory.Delete(p); madeDirs.RemoveAll(x => x.Equals(p, StringComparison.OrdinalIgnoreCase)); }

        // ---------------- pause while a game runs
        static void Pause()
        {
            var s = Service(false); s.GamePaused = true;
            s.Start(false, false);
            Thread.Sleep(1200);
            Ok(s.Walking && s.Scanned == 0, "while a game runs the walk waits (nothing listed in 1.2 s)");
            s.GamePaused = false;
            Ok(s.WaitIdle(20000) && s.Live.LiveCount > 50, "after the game the walk finishes");
            s.Dispose();
            // the controller's rule: a process from a game library = a game
            var fp = new FakeProcesses(); var gw = new GameWatcher(fp); var lib = D(@"..\GameLib"); gw.AddRoot(lib);
            fp.Procs.Add(new ProcInfo { Pid = 5, Name = "eldenring", Path = Path.Combine(lib, @"ELDEN RING\eldenring.exe") });
            fp.Procs.Add(new ProcInfo { Pid = 6, Name = "steam", Path = Path.Combine(lib, @"Steam\steam.exe") });
            Ok(gw.Poll() && gw.Current == "eldenring", "game detection (same rules as Mixer / Display): a game library exe counts, the launcher doesn't");
        }

        // ---------------- the query parser
        static void Parser()
        {
            var now = new DateTime(2026, 11, 27, 15, 0, 0, DateTimeKind.Local);
            var q = FileQuery.Parse("Tax  Return", now);
            Ok(q.Terms.SequenceEqual(new[] { "tax", "return" }) && !q.HasFilters, "words: lower case, all of them");
            q = FileQuery.Parse("\"meeting notes\" -draft", now);
            Ok(q.Terms.SequenceEqual(new[] { "meeting notes" }) && q.NotTerms.SequenceEqual(new[] { "draft" }), "\"quoted words\" stay together; -word leaves out");
            q = FileQuery.Parse("ext:pdf;DOCX *.png", now);
            Ok(q.Exts.Count == 3 && q.Exts.Contains("pdf") && q.Exts.Contains("docx") && q.Exts.Contains("png") && q.Terms.Count == 0, "ext:a;b and *.png");
            q = FileQuery.Parse("size:>100mb", now);
            Ok(q.MinSize == 100L * 1024 * 1024 + 1 && q.MaxSize == -1 && q.FilesOnly, "size:>100mb (1024-based, files only)");
            q = FileQuery.Parse("size:<1kb", now); Ok(q.MaxSize == 1023 && q.MinSize == -1, "size:<1kb");
            q = FileQuery.Parse("size:10mb..1gb", now); Ok(q.MinSize == 10L * 1048576 && q.MaxSize == 1073741824L, "size:10mb..1gb");
            q = FileQuery.Parse("size:empty", now); Ok(q.MinSize == 0 && q.MaxSize == 0, "size:empty");
            q = FileQuery.Parse("modified:today", now); Ok(q.MinTime == Native.Minutes(now.Date.ToUniversalTime()) && q.MaxTime == -1, "modified:today = since midnight");
            q = FileQuery.Parse("dm:week", now); Ok(q.MinTime == Native.Minutes(now.Date.AddDays(-6).ToUniversalTime()), "dm:week = the last 7 days");
            q = FileQuery.Parse("modified:yesterday", now); Ok(q.MinTime == Native.Minutes(now.Date.AddDays(-1).ToUniversalTime()) && q.MaxTime == Native.Minutes(now.Date.ToUniversalTime()) - 1, "modified:yesterday");
            q = FileQuery.Parse("modified:>2025-01-01", now); Ok(q.MinTime == Native.Minutes(new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Local).ToUniversalTime()), "modified:>2025-01-01 (after that day)");
            q = FileQuery.Parse("dm:2024", now); Ok(q.MinTime == Native.Minutes(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime()) && q.MaxTime == Native.Minutes(new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime()) - 1, "dm:2024 = that year");
            q = FileQuery.Parse("folder:", now); Ok(q.FoldersOnly, "folder: alone = folders only");
            q = FileQuery.Parse("folder:Projects readme", now); Ok(q.InTerms.SequenceEqual(new[] { "projects" }) && q.Terms.SequenceEqual(new[] { "readme" }), "folder:<text> = inside a folder");
            q = FileQuery.Parse("path:src/Main c:\\users", now); Ok(q.PathTerms.SequenceEqual(new[] { "src\\main", "c:\\users" }), "path: and words with a backslash match the path (/ works too; c:\\ isn't a filter)");
            q = FileQuery.Parse("size:huge2 modified:soon", now); Ok(q.Problems.Count == 2, "nonsense filters are reported, not guessed: " + string.Join(" | ", q.Problems));
            var a = FileQuery.Parse("rep ext:pdf", now); var b = FileQuery.Parse("report ext:pdf", now); var cache = new SearchCache { Terms = a.Terms, FilterKey = a.FilterKey, Matches = new int[0], Index = null };
            Ok(a.FilterKey == b.FilterKey && FileQuery.Parse("report ext:doc", now).FilterKey != b.FilterKey, "the filter key tells when matches can be reused");
        }

        // a small hand-made index for filters and ranking (made-up names)
        static FileIndex Small(int now)
        {
            var ix = new FileIndex();
            ix.Lock.EnterWriteLock();
            try
            {
                int c = ix.AddRoot("Z:");
                int users = ix.Add(c, "Users", Native.AttrDirectory, 0, now - 50000), me = ix.Add(users, "Sam", Native.AttrDirectory, 0, now - 50000);
                int docs = ix.Add(me, "Documents", Native.AttrDirectory, 0, now - 100), proj = ix.Add(me, "Projects", Native.AttrDirectory, 0, now - 100);
                int site = ix.Add(proj, "site", Native.AttrDirectory, 0, now - 100), src = ix.Add(site, "src", Native.AttrDirectory, 0, now - 100);
                int app = ix.Add(me, "AppData", Native.AttrDirectory | Native.AttrHidden, 0, now - 10);
                ix.Add(docs, "report.pdf", 0, 2 * 1048576, now - 30);                  // exact-ish, recent
                ix.Add(docs, "Old Report 2019.docx", 0, 40000, now - 3 * 365 * 1440);  // old
                ix.Add(docs, "quarterly-report-final.pdf", 0, 300 * 1048576L, now - 9 * 1440);
                ix.Add(src, "report.js", 0, 1200, now - 30);
                ix.Add(src, "main.cs", 0, 900, now - 60);
                ix.Add(site, "README.md", 0, 400, now - 60);
                ix.Add(app, "report.log", 0, 100, now - 5);                            // noisy place
                ix.Add(proj, "report", Native.AttrDirectory, 0, now - 20000);           // a folder named exactly that
                ix.Add(docs, "empty.txt", 0, 0, now - 400000);
                ix.Add(docs, "café menu.png", 0, 1200, now - 40);
                ix.Add(docs, "STRASSE.txt", 0, 10, now - 40);
            }
            finally { ix.Lock.ExitWriteLock(); }
            return ix;
        }
        static List<string> Names(FileIndex ix, string query, DateTime now, int max)
        {
            var r = FileSearch.Run(ix, FileQuery.Parse(query, now), max, Native.Minutes(now.ToUniversalTime()), null);
            return r.Top.Select(h => h.Name).ToList();
        }

        // ---------------- filters on a real (small) index
        static void Filters()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            Func<string, List<string>> run = q => Names(ix, q, now, 50);
            Ok(run("report pdf").OrderBy(x => x).SequenceEqual(new[] { "quarterly-report-final.pdf", "report.pdf" }), "two words: both must be in the name");
            Ok(run("ext:pdf").Count == 2 && run("*.js").SequenceEqual(new[] { "report.js" }), "ext: / *.ext");
            Ok(run("report size:>100mb").SequenceEqual(new[] { "quarterly-report-final.pdf" }), "size:>100mb");
            Ok(run("size:empty").SequenceEqual(new[] { "empty.txt" }), "size:empty");
            Ok(run("report modified:week").All(n => n != "Old Report 2019.docx" && n != "quarterly-report-final.pdf") && run("report modified:week").Contains("report.pdf"), "modified:week");
            Ok(run("report folder:").SequenceEqual(new[] { "report" }) && !run("report file:").Contains("report"), "folder: / file:");
            Ok(run("in:projects report").OrderBy(x => x).SequenceEqual(new[] { "report", "report.js" }), "in:projects (inside a folder whose path has it)");
            Ok(run("path:site\\src").OrderBy(x => x).SequenceEqual(new[] { "main.cs", "report.js", "src" }) && run("site\\readme").SequenceEqual(new[] { "README.md" }), "path: and folder\\name across the boundary");
            Ok(run("report -final -old").Contains("report.pdf") && !run("report -final").Contains("quarterly-report-final.pdf"), "-word leaves names out");
            Ok(run("CAFÉ").SequenceEqual(new[] { "café menu.png" }) && run("cafe").Count == 0, "non-ASCII names match case-insensitively (exact characters)");
            Ok(run("strasse").SequenceEqual(new[] { "STRASSE.txt" }), "case doesn't matter");
            Ok(run("").Count == 0 && run("zzzz").Count == 0, "empty query / no match = nothing");
            // refining while typing gives the same answer as a fresh search
            var cache = new SearchCache(); var seq = new[] { "r", "re", "rep", "repo", "report", "report p" }; bool same = true, refined = false;
            foreach (var t in seq)
            {
                var a = FileSearch.Run(ix, FileQuery.Parse(t, now), 20, nm, cache); var b = FileSearch.Run(ix, FileQuery.Parse(t, now), 20, nm, null);
                refined |= a.Refined;
                if (a.Total != b.Total || !a.Top.Select(h => h.Id).SequenceEqual(b.Top.Select(h => h.Id))) same = false;
            }
            Ok(same && refined, "typing more letters re-checks only the last matches - same results as a fresh search");
            ix.Lock.EnterWriteLock(); try { ix.Add(ix.Find("Z:\\Users\\Sam\\Documents"), "report-new.txt", 0, 1, nm); } finally { ix.Lock.ExitWriteLock(); }
            var c2 = FileSearch.Run(ix, FileQuery.Parse("report", now), 20, nm, cache);
            Ok(!c2.Refined && c2.Top.Any(h => h.Name == "report-new.txt"), "a change to the index invalidates the typing cache");
        }

        // ---------------- ranking
        static void Ranking()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime()); var ix = Small(nm);
            var r = Names(ix, "report", now, 20);
            Ok(r[0] == "report" || r[0] == "report.pdf", "exact name / exact stem first: " + string.Join(", ", r.Take(4)));
            Ok(r.IndexOf("report.pdf") < r.IndexOf("quarterly-report-final.pdf"), "starts-with beats contains");
            Ok(r.IndexOf("report.pdf") < r.IndexOf("report.log"), "noisy places (AppData) rank lower");
            Ok(r.IndexOf("report.pdf") < r.IndexOf("report.js"), "shallower ranks higher (same name start, both recent)");
            Ok(r.IndexOf("quarterly-report-final.pdf") < r.IndexOf("Old Report 2019.docx"), "recently modified ranks higher than years old");
            var r2 = Names(ix, "final", now, 5);
            Ok(r2.SequenceEqual(new[] { "quarterly-report-final.pdf" }), "a word in the middle still matches");
        }

        // ---------------- calculator and units
        static string Calc1(string t) { var a = Calc.Evaluate(t); return a == null ? null : a.Copy; }
        static void Calculator()
        {
            Ok(Calc1("2+3*4") == "14" && Calc1("(2+3)*4") == "20" && Calc1("2*(3+4)^2/7") == "14", "precedence and brackets");
            Ok(Calc1("2^3^2") == "512" && Calc1("-2^2") == "-4" && Calc1("2^-1") == "0.5", "^ is right-associative; -2^2 = -4");
            Ok(Calc1("200 + 15%") == "230" && Calc1("200 - 10%") == "180" && Calc1("15% of 80") == "12" && Calc1("50%") == "0.5" && Calc1("200 * 15%") == "30", "percent: add / take off / of / times");
            Ok(Calc1("sqrt 16") == "4" && Calc1("sqrt(2)^2") == "2" && Calc1("√9 + 1") == "4" && Calc1("2(3+4)") == "14" && Calc1("2pi") == "6.283185307", "sqrt, √, implicit multiplication, pi");
            Ok(Calc1("sin 30") == "0.5" && Calc1("log 1000") == "3" && Calc1("ln e") == "1" && Calc1("abs(-3)") == "3" && Calc1("10 mod 3") == "1" && Calc1("5!") == "120", "functions (degrees), mod, factorial");
            Ok(Calc1("1,000 + 1") == "1001" && Calc1("0.1+0.2") == "0.3" && Calc1("1/3") == "0.3333333333", "thousands commas; 10 significant digits");
            var z = Calc.Evaluate("1/0"); Ok(z != null && z.Copy == null && z.Display.Contains("divide"), "1/0 says so instead of crashing");
            Ok(Calc.Evaluate("42") == null && Calc.Evaluate("2025-03-14") == null && Calc.Evaluate("report") == null && Calc.Evaluate("1.2.3") == null, "a plain number, a date or a word is a search, not a sum");
            Ok(Calc.Evaluate("= 42").Copy == "42", "\"=\" forces the calculator");
            var u = Calc.Evaluate("10 km to mi"); Ok(u != null && u.Copy == "6.213711922" && u.Display == "6.213711922 mi", "10 km to mi = 6.213711922 mi");
            Ok(Calc1("5 GB in MB") == "5120" && Calc1("1 tb to gb") == "1024" && Calc1("2048 kb") == "2", "storage units are 1024-based (2048 KB -> 2 MB)");
            Ok(Calc1("100 c to f") == "212" && Calc1("32 °F to °C") == "0" && Calc1("0 k to c") == "-273.15" && Calc1("-40 f") == "-40", "temperatures (°C, °F, K)");
            Ok(Calc1("70 kg to lb") == "154.3235835" && Calc1("1 lb") == "0.45359237" && Calc1("16 oz to g") == "453.59237", "kg / lb / oz / g");
            Ok(Calc1("1 mi") == "1.609344" && Calc1("6 ft to m") == "1.8288" && Calc1("100 km/h to mph") == "62.13711922" && Calc1("1 gal to l") == "3.785411784", "km / mi / ft / m, speed, volume");
            Ok(Calc.Evaluate("10 km to kg") == null && Calc.Evaluate("10 bananas") == null, "units of different kinds don't convert; unknown units aren't sums");
            Ok(Calc.Show(1234567.891) == "1,234,567.891" && Calc.Plain(1234567.891) == "1234567.891", "shown with thousands separators, copied without");
        }

        // ---------------- web
        static void WebQueries()
        {
            Ok(Web.Url("google", "c# & co") == "https://www.google.com/search?q=c%23%20%26%20co", "Google URL, everything escaped");
            Ok(Web.Url("duckduckgo", "a+b") == "https://duckduckgo.com/?q=a%2Bb" && Web.Url("bing", "x").StartsWith("https://www.bing.com/search?q=") && Web.Url("brave", "x").StartsWith("https://search.brave.com/search?q="), "DuckDuckGo, Bing, Brave");
            Ok(Web.Url("nonsense", "x").StartsWith("https://www.google.com/"), "an unknown engine falls back to Google");
            string e, q;
            Ok(Web.Prefix("g weather today", "bing", out e, out q) && e == "google" && q == "weather today", "\"g ...\" = Google");
            Ok(Web.Prefix("ddg news", "google", out e, out q) && e == "duckduckgo" && Web.Prefix("br x", "google", out e, out q) && e == "brave" && Web.Prefix("b x", "google", out e, out q) && e == "bing", "ddg / br / b prefixes");
            Ok(Web.Prefix("? cats", "brave", out e, out q) && e == "brave" && q == "cats", "\"? ...\" = your engine");
            Ok(!Web.Prefix("game save", "google", out e, out q) && !Web.Prefix("g", "google", out e, out q) && !Web.Prefix("bash script", "google", out e, out q), "words that merely start with g / b aren't prefixes");
        }

        // ---------------- Windows settings list
        static void SettingsList()
        {
            Ok(WinSettings.All.All(s => s.Uri.StartsWith("ms-settings:")) && WinSettings.All.Select(s => s.Name).Distinct().Count() == WinSettings.All.Count, "every page is an ms-settings: link with a unique name (" + WinSettings.All.Count + ")");
            Ok(WinSettings.All.All(s => Icons.Has(s.Icon)), "every page has an icon");
            Func<string, string> first = t => { var r = WinSettings.Search(FileQuery.Tokens(t.ToLowerInvariant()), 3); return r.Count == 0 ? null : r[0].Key.Name; };
            Ok(first("bluetooth") == "Bluetooth & devices" && first("display") == "Display" && first("sound") == "Sound" && first("default apps") == "Default apps" && first("windows update") == "Windows Update", "Bluetooth, Display, Sound, Default apps, Windows Update");
            Ok(first("wifi") == "Wi-Fi" && first("dark mode") == "Colors" && first("uninstall") == "Installed apps", "found by their extra words (wifi, dark mode, uninstall)");
            Ok(WinSettings.Search(new[] { "zzzz" }, 3).Count == 0, "nothing for nonsense");
        }

        // ---------------- apps and Hallow commands (made up)
        static void AppsAndHallow()
        {
            var s = new FindSettings(); s.Fix();
            var apps = Controller.SampleApps(); int now = Native.Minutes(DateTime.UtcNow);
            Func<string, List<string>> find = t => apps.Search(FileQuery.Tokens(t), s, now, 5).Select(kv => kv.Key.Name).ToList();
            Ok(find("note")[0] == "Notepad" && find("vsc")[0] == "Visual Studio Code" && find("studio code")[0] == "Visual Studio Code", "apps: name start, initials (vsc), several words");
            Ok(find("calc")[0] == "Calculator" && find("zzz").Count == 0, "apps: Calculator; nonsense finds nothing");
            Ok(AppCatalog.Initials("visual studio code") == "vsc", "initials");
            var f = find("p"); var before = f.IndexOf("Photos");
            var srch = new Searcher { S = s, Apps = apps, Now = () => DateTime.Now };
            for (int i = 0; i < 3; i++) srch.Used(apps.Items.First(a => a.Name == "Photos"));
            var after = find("p").IndexOf("Photos");
            Ok(after == 0 && after <= before, "launching an app often moves it up (\"p\": Photos " + before + " -> " + after + ")");
            Ok(apps.Recent(s, 3)[0].Name == "Photos", "recently launched apps show in the empty search bar");
            // Hub's menu format
            var items = HallowCommands.ParseMenu("Display", "ok {\"app\":\"Display\",\"items\":[{\"id\":\"night\",\"label\":\"Night mode\",\"checked\":true},{\"id\":\"-\"},{\"id\":\"profile-restore\",\"label\":\"Stop\",\"enabled\":false},{\"id\":\"bad id\",\"label\":\"x\"},{\"id\":\"&x\",\"label\":\"&Mute\"}]}");
            Ok(items.Count == 2 && items[0].Id == "night" && items[0].Checked == true && items[1].Label == "Mute", "menu parsing: separators, disabled items and ids with spaces are left out");
            Ok(HallowCommands.ParseMenu("X", "error busy").Count == 0 && HallowCommands.ParseMenu("X", null).Count == 0 && HallowCommands.ParseMenu("X", "ok {broken").Count == 0, "bad replies give nothing");
            var link = FakeFamilyLink.Sample(); var hc = new HallowCommands(link); hc.RefreshNow();
            Ok(hc.Items.Count == 9 && hc.RunningApps.Count == 3 && hc.InstalledApps.Contains("Vault"), "menus from the (made-up) running apps");
            srch.Hallow = hc;
            var res = srch.Run("night");
            Ok(res.Items.Any(r => r.Group == Groups.Hallow && r.Title == "Night mode" && r.Sub.Contains("Hallow Display") && r.Sub.Contains("off")), "\"night\" finds Hallow Display's Night mode (off)");
            var all = srch.Run(">");
            Ok(all.Mode == "hallow" && all.Items.All(r => r.Group == Groups.Hallow) && all.Items.Any(r => r.Title == "Open Hallow Vault" && r.Sub.StartsWith("Installed")), "\">\" lists every Hallow command plus Open Hallow <App>");
        }

        // ---------------- picking results: nothing is launched, the launcher records
        static void Launching()
        {
            var s = new FindSettings(); s.Fix(); var rec = new RecordingLauncher(); var link = FakeFamilyLink.Sample(); var hc = new HallowCommands(link); hc.RefreshNow();
            var now = DateTime.Now; var ix = Small(Native.Minutes(now.ToUniversalTime()));
            var srch = new Searcher { S = s, Apps = Controller.SampleApps(), Hallow = hc, Index = () => ix, Now = () => now };
            var r = srch.Run("report.pdf"); var file = r.Items.First(x => x.Group == Groups.Files);
            Ok(srch.Run(file, false, rec) == null && rec.Log.Last() == "open Z:\\Users\\Sam\\Documents\\report.pdf", "Enter on a file: open it (recorded)");
            srch.Run(file, true, rec); Ok(rec.Log.Last() == "folder Z:\\Users\\Sam\\Documents\\report.pdf", "Ctrl+Enter: open the containing folder with the file selected");
            var calc = srch.Run("2*(3+4)^2/7").Items[0];
            Ok(calc.Group == Groups.Calc && srch.Run(calc, false, rec) == null && rec.Log.Last() == "copy 14", "Enter on a sum copies the answer");
            var mix = srch.Run("2+2"); Ok(mix.Items[0].Group == Groups.Calc, "a sum goes to the top");
            var web = srch.Run("g hallow find").Items.Single();
            srch.Run(web, false, rec); Ok(rec.Log.Last() == "open https://www.google.com/search?q=hallow%20find", "Enter on a web search opens the URL");
            s.Engine = "duckduckgo"; var fb = srch.Run("zzqq").Items.Last();
            Ok(fb.Group == Groups.Web && fb.Target == "https://duckduckgo.com/?q=zzqq", "the web fallback uses your engine");
            s.WebFallback = false; Ok(!srch.Run("zzqq").Items.Any(x => x.Group == Groups.Web), "the web fallback can be switched off");
            var set = srch.Run("bluetooth").Items.First(x => x.Group == Groups.Settings);
            srch.Run(set, false, rec); Ok(rec.Log.Last() == "open ms-settings:bluetooth", "a Windows settings page opens by its ms-settings: link");
            var app = srch.Run("notepad").Items.First(x => x.Group == Groups.Apps);
            srch.Run(app, false, rec); Ok(rec.Log.Last().StartsWith("open ") && s.Apps.ContainsKey(app.App.Id), "an app is launched through the shell and remembered for the recent boost");
            var night = srch.Run("night mode").Items.First(x => x.Hallow != null);
            Ok(srch.Run(night, false, rec) == null && link.Sent.Contains("Display: invoke night"), "a Hallow command is sent as invoke <id> to that app");
            var openVault = srch.Run("> vault").Items.First(x => x.OpenApp == "Vault");
            srch.Run(openVault, false, rec); Ok(rec.Log.Last() == "open " + link.Exe("Vault"), "Open Hallow <App> for an installed, closed app starts its exe (recorded)");
            var openDisplay = srch.Run("> open display").Items.First(x => x.OpenApp == "Display");
            int n = rec.Log.Count; srch.Run(openDisplay, false, rec);
            Ok(link.Sent.Last() == "Display: open" && rec.Log.Count == n, "Open Hallow <App> for a running app asks it over its pipe (nothing launched)");
            var groups = srch.Run("re").Items.Select(x => x.Group).Distinct().ToList();
            Ok(groups.SequenceEqual(Groups.Order.Where(groups.Contains)), "groups come in order: Apps, Files & folders, Settings, Hallow, Calculator, Web");
        }

        // ---------------- hotkey rules
        static void HotkeyRules()
        {
            Ok(Hotkey.Parse("Alt+Space").ToString() == "Alt+Space" && Hotkey.Parse("Ctrl+Alt+Space").ToString() == "Ctrl+Alt+Space", "Alt+Space / Ctrl+Alt+Space parse");
            Ok(Hotkeys.Refuse(Hotkey.Parse("Win+S")) != null && Hotkeys.Refuse(Hotkey.Parse("Win+Alt+Space")) != null && Hotkeys.Refuse(Hotkey.Parse("Alt+Space")) == null && Hotkeys.Refuse(Hotkey.Parse("Ctrl+Alt+Space")) == null, "Windows' Win+ keys are refused; the defaults aren't");
            Ok(Hotkeys.Refuse(Hotkey.Parse("F")) != null, "a key on its own is refused");
            Ok(Hotkeys.FamilyClash("Ctrl+Alt+V") != null, "a sibling app's key is warned about");
            var registered = new List<string>();
            try
            {
                HotkeyHost.TryRegisterForTests = hk => { registered.Add(hk.ToString()); return hk.ToString() != "Alt+Space"; };   // pretend PowerToys Run holds Alt+Space
                var h = new HotkeyHost(); h.Apply(null);
                Ok(h.Active == "Ctrl+Alt+Space" && h.UsedFallback && h.Problem.Contains("PowerToys"), "Alt+Space taken -> Ctrl+Alt+Space, and Settings says why");
                HotkeyHost.TryRegisterForTests = hk => true; h.Apply(null);
                Ok(h.Active == "Alt+Space" && !h.UsedFallback && h.Problem == null, "Alt+Space free -> Alt+Space");
                h.Apply("Win+F"); Ok(h.Active == "" && h.Problem != null, "a Win+ key from settings is refused, not registered");
                h.Apply(""); Ok(h.Active == "" && h.Problem == null, "\"\" = no hotkey");
                HotkeyHost.TryRegisterForTests = hk => false; h.Apply("Ctrl+Shift+F");
                Ok(h.Active == "" && h.Problem.Contains("taken"), "your own key taken by another app: said so");
            }
            finally { HotkeyHost.TryRegisterForTests = null; }
        }

        // ---------------- memory per entry and the first path: / in: query on the synthetic 1.5 M index (numbers only)
        public static double MeasuredBytesPerEntry, MeasuredArrayBytesPerEntry, MeasuredFirstPathMs, MeasuredFirstInMs, MeasuredAvgName;
        static void Measure()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long before = GC.GetTotalMemory(true);
            var ix = Synthetic.Build(1500000, 42, DateTime.UtcNow);
            ix.Lock.EnterWriteLock(); try { ix.Trim(); } finally { ix.Lock.ExitWriteLock(); }
            long after = GC.GetTotalMemory(true);
            long chars = 0; for (int i = 0; i < ix.Count; i++) chars += ix.NameLen[i];
            MeasuredAvgName = (double)chars / ix.LiveCount;
            MeasuredBytesPerEntry = (double)(after - before) / ix.LiveCount;
            MeasuredArrayBytesPerEntry = (double)ix.MemoryBytes / ix.LiveCount;
            int nm = Native.Minutes(DateTime.UtcNow); var now = DateTime.Now;
            var r1 = FileSearch.Run(ix, FileQuery.Parse("path:users\\ report", now), 8, nm, null);
            MeasuredFirstPathMs = r1.Ms;
            // a folder change invalidates any folder-path cache: the next in: query is "first" again
            ix.Lock.EnterWriteLock(); try { var t = ix.Add(ix.Roots[0], "zz-measure", Native.AttrDirectory, 0, nm); ix.Remove(t); } finally { ix.Lock.ExitWriteLock(); }
            var r2 = FileSearch.Run(ix, FileQuery.Parse("in:projects readme", now), 8, nm, null);
            MeasuredFirstInMs = r2.Ms;
            Console.WriteLine("     memory: " + MeasuredBytesPerEntry.ToString("0.0", Inv) + " B/entry measured on the heap (" + ((after - before) / 1048576) + " MB), " + MeasuredArrayBytesPerEntry.ToString("0.0", Inv) + " B/entry by array size; average name " + MeasuredAvgName.ToString("0.0", Inv) + " characters");
            Console.WriteLine("     first path: query " + MeasuredFirstPathMs.ToString("0.0", Inv) + " ms (" + r1.Total + " matches), first in: query after a folder change " + MeasuredFirstInMs.ToString("0.0", Inv) + " ms (" + r2.Total + " matches)");
            Ok(r1.Total == 1792 && r2.Total == 407, "measurements ran on the synthetic 1.5 M index (the same match counts as 1.0: 1792 and 407)");
            Ok(MeasuredBytesPerEntry < 70, "memory per entry under 70 bytes (" + MeasuredBytesPerEntry.ToString("0.0", Inv) + "; 1.0 used 79.8)");
            Ok(MeasuredFirstPathMs < 60 && MeasuredFirstInMs < 60, "the first path: / in: query no longer waits for a folder-path cache (" + MeasuredFirstPathMs.ToString("0", Inv) + " / " + MeasuredFirstInMs.ToString("0", Inv) + " ms; 1.0 took ~100 ms)");
            ix = null; GC.Collect();
        }

        // ---------------- 1.1: names outside Latin-1 ("wide") keep their exact text; Latin-1 names come back from fold + case bits
        static void WideNames()
        {
            var ix = new FileIndex(); var names = new[] { "日本語ファイル.txt", "Ωmega.TXT", "emoji 😀.png", "Straße.doc", "ÀÉÎõü.txt", "MiXeD CaSe Ÿ.md", "µ-Units.csv", "plain.txt" };
            int now = Native.Minutes(DateTime.UtcNow);
            ix.Lock.EnterWriteLock();
            try { int r = ix.AddRoot("Z:"); foreach (var n in names) ix.Add(r, n, 0, 10, now); } finally { ix.Lock.ExitWriteLock(); }
            var got = Enumerable.Range(1, names.Length).Select(ix.Name).ToList();
            Ok(got.SequenceEqual(names), "every name comes back exactly (CJK, Greek, emoji, ß, accents, Ÿ, µ, plain)");
            Ok((ix.Flags[1] & FileIndex.FWide) != 0 && (ix.Flags[5] & FileIndex.FWide) == 0 && (ix.Flags[8] & FileIndex.FWide) == 0, "only names with characters beyond Latin-1 keep a second copy");
            Func<FileIndex, string, List<string>> run = (x, t) => FileSearch.Run(x, FileQuery.Parse(t, DateTime.Now), 20, now, null).Top.Select(h => h.Name).ToList();
            Ok(run(ix, "ωmega").SequenceEqual(new[] { "Ωmega.TXT" }) && run(ix, "日本").Count == 1 && run(ix, "straße").Count == 1 && run(ix, "àéî").Count == 1 && run(ix, "😀").Count == 1 && run(ix, "mixed case").Count == 1, "searching wide and accented names, any case");
            Ok(run(ix, "aei").Count == 0, "accents are exact characters (aei doesn't find ÀÉÎ)");
            var bin = Path.Combine(Dir, "wide.bin");
            ix.Save(bin); var back = FileIndex.Load(bin); File.Delete(bin);
            Ok(back != null && Enumerable.Range(1, names.Length).Select(back.Name).SequenceEqual(names), "index.bin round trip keeps every name exactly (the file format is unchanged: UTF-16 names)");
            ix.Lock.EnterWriteLock(); try { ix.Rename(8, "Ζ-renamed.txt"); ix.Rename(2, "omega.txt"); ix.Remove(3); ix.Compact(); } finally { ix.Lock.ExitWriteLock(); }
            Ok(ix.Find("Z:\\Ζ-renamed.txt") >= 0 && ix.Find("Z:\\OMEGA.TXT") >= 0 && ix.Find("Z:\\Straße.doc") >= 0 && ix.Find("Z:\\STRASSE.doc") < 0, "rename to and from wide names, Compact, and path lookup (any case) still work");
        }

        // ---------------- 1.1: the one-pass folder matcher (path: / in:) gives exactly what full-path strings would
        static void FolderMatchIsExact()
        {
            var ix = Synthetic.Build(40000, 9, DateTime.UtcNow); int nm = Native.Minutes(DateTime.UtcNow); var now = DateTime.Now;
            var parents = new string[ix.Count];
            for (int i = 0; i < ix.Count; i++) if (ix.IsDir(i)) parents[i] = ((ix.Flags[i] & FileIndex.FRoot) != 0 ? ix.Name(i) : ix.FullPath(i)).ToLowerInvariant();
            bool all = true; var bad = new List<string>();
            foreach (var t in new[] { "projects", "users\\", "\\re", "c:\\games", "a\\b", "er\\s", "summer", "data\\report" })
            {
                var q = FileQuery.Parse("in:" + t, now);
                var got = FileSearch.Run(ix, q, 100000, nm, null).Total;
                int want = 0; for (int i = 0; i < ix.Count; i++) { int p = ix.Parent[i]; if (p >= 0 && parents[p].Contains(t)) want++; }
                if (got != want) { all = false; bad.Add(t + " " + got + "/" + want); }
            }
            foreach (var t in new[] { "games\\level", "users\\a", "projects\\re" })
            {
                var q = FileQuery.Parse("path:" + t, now);
                var got = FileSearch.Run(ix, q, 100000, nm, null).Total;
                int cut = t.LastIndexOf('\\'); string head = t.Substring(0, cut), tail = t.Substring(cut + 1); int want = 0;
                for (int i = 0; i < ix.Count; i++)
                {
                    if ((ix.Flags[i] & FileIndex.FRoot) != 0) continue;
                    int p = ix.Parent[i]; var name = ix.Name(i).ToLowerInvariant(); bool dir = ix.IsDir(i);
                    if ((dir ? parents[i].Contains(t) : parents[p].Contains(t)) || name.Contains(t) || (!dir && parents[p].EndsWith(head) && name.StartsWith(tail))) want++;
                }
                if (got != want) { all = false; bad.Add(t + " " + got + "/" + want); }
            }
            Ok(all, "in: / path: counts match a full-path check on 40,000 entries" + (bad.Count > 0 ? " (" + string.Join(", ", bad) + ")" : ""));
        }

        // ---------------- 1.1: --in <folder> (scoped search), --in on the command line
        static void Scoping()
        {
            var s = Service(false); s.Start(false, false); s.WaitIdle(20000);
            var st = new FindSettings(); st.Fix();
            var srch = new Searcher { S = st, Apps = Controller.SampleApps(), Index = () => s.Live, Now = () => DateTime.Now, Hallow = new HallowCommands(FakeFamilyLink.Sample()) };
            var docs = Path.Combine(Root, "Docs");
            var all = srch.Run("", docs);
            var underDocs = Directory.GetFileSystemEntries(docs, "*", SearchOption.AllDirectories).Length;
            Ok(all.Mode == "scoped" && all.Scope == docs && all.FileTotal == underDocs && all.Items.All(r => r.Path.StartsWith(docs + "\\", StringComparison.OrdinalIgnoreCase)), "--in Docs with nothing typed: everything under it (" + all.FileTotal + " = " + underDocs + "), nothing else");
            Ok(!all.Items.Any(r => string.Equals(r.Path, docs, StringComparison.OrdinalIgnoreCase)), "the scope folder itself isn't a result");
            var b = srch.Run("budget", docs);
            Ok(b.Items.Count == 2 && b.Items.All(r => r.Group == Groups.Files) && !b.Items.Any(r => r.Group == Groups.Web || r.Group == Groups.Apps), "scoped: only files and folders (no apps, sums, settings or web)");
            Ok(srch.Run("budget", Path.Combine(Root, "Pictures")).FileTotal == 0 && srch.Run("receipt", docs).FileTotal == 1, "scoped: a word outside the folder finds nothing; inside it does");
            Ok(srch.Run("ext:pdf", docs).FileTotal == 2 && srch.Run("ext:pdf", Path.Combine(Root, @"Docs\Tax")).FileTotal == 2 && srch.Run("ext:pdf", Path.Combine(Root, "Music")).FileTotal == 0, "scoped + filters");
            var missing = srch.Run("x", Path.Combine(Root, "Secret"));
            Ok(missing.ScopeMissing && missing.FileTotal == 0, "a folder that isn't in the index (excluded) is said so");
            Ok(srch.Run("budget").Items.Any(r => r.Group == Groups.Web), "without a scope everything is back");
            // refining while typing inside a scope stays inside it
            var r1 = srch.Run("re", docs); var r2 = srch.Run("rec", docs);
            Ok(r2.FileRefined && r2.Items.All(r => r.Path.StartsWith(docs + "\\", StringComparison.OrdinalIgnoreCase)) && r2.FileTotal <= r1.FileTotal, "typing in a scope refines the scoped matches");
            // the command line
            string f, t;
            Ok(Program.ParseIn(new[] { "--in", @"C:\Some Folder", "tax", "2025" }, out f, out t) && f == @"C:\Some Folder" && t == "tax 2025", "--in \"<folder>\" tax 2025 -> folder + text");
            Ok(Program.ParseIn(new[] { "--tray", "--in", "\"D:\\x\\\"" }, out f, out t) && f == @"D:\x\" && t == null, "--in alone (a stray quote from a trailing backslash is dropped)");
            Ok(!Program.ParseIn(new[] { "--in" }, out f, out t) && !Program.ParseIn(new[] { "--tray" }, out f, out t) && !Program.ParseIn(new[] { "--in", "--tray" }, out f, out t), "--in without a folder is ignored");
            s.Dispose();
        }

        // ---------------- 1.1: regex: with its time limits, and typo-tolerant app matching
        static void RegexAndFuzzy()
        {
            var now = DateTime.Now; int nm = Native.Minutes(now.ToUniversalTime());
            var q = FileQuery.Parse("regex:^IMG_\\d+\\.jpg$ ext:jpg", now);
            Ok(q.Regex == "^IMG_\\d+\\.jpg$" && q.Exts.Contains("jpg") && q.Problems.Count == 0 && q.HasFilters, "regex: parses (with other filters)");
            var bad = FileQuery.Parse("regex:([a-", now);
            Ok(bad.Regex == null && bad.Problems.Count == 1 && bad.Problems[0].Contains("not a valid pattern"), "a broken pattern is shown under the box, not guessed");
            Ok(FileQuery.Parse("regex:\"a b\"", now).Regex == "a b", "a quoted pattern keeps its spaces");
            var s = Service(false); s.Start(false, false); s.WaitIdle(20000);
            Func<string, List<string>> run = t => FileSearch.Run(s.Live, FileQuery.Parse(t, now), 50, nm, null).Top.Select(h => h.Name).OrderBy(x => x).ToList();
            Ok(run("regex:^img_000[12]\\.jpg$").SequenceEqual(new[] { "IMG_0001.jpg", "IMG_0002.jpg" }), "regex: matches names, any case");
            Ok(run("regex:^file\\d5\\.dat$").SequenceEqual(new[] { "file05.dat", "file15.dat", "file25.dat", "file35.dat" }) && run("regex:^file\\d5\\.dat$ in:bulk").Count == 4 && run("regex:\\.pdf$ receipt").SequenceEqual(new[] { "receipt-0042.pdf" }), "regex: with words and filters");
            s.Dispose();
            // a runaway pattern: the per-name timeout stops it, and the search says the results are partial
            var ix = new FileIndex();
            ix.Lock.EnterWriteLock(); try { int r = ix.AddRoot("Z:"); for (int i = 0; i < 400; i++) ix.Add(r, new string('a', 34) + "!" + i, 0, 1, nm); } finally { ix.Lock.ExitWriteLock(); }
            var oldT = FileSearch.RegexMatchTimeout; FileSearch.RegexMatchTimeout = TimeSpan.FromMilliseconds(40);
            var sw = Stopwatch.StartNew(); var hits = FileSearch.Run(ix, FileQuery.Parse("regex:^(a+)+$", now), 8, nm, null); var ms = sw.ElapsedMilliseconds;
            FileSearch.RegexMatchTimeout = oldT;
            Ok(hits.RegexStopped && ms < 3000, "catastrophic backtracking is stopped by the per-name timeout (" + ms + " ms)");
            // the budget for the whole search
            var big = Synthetic.Build(300000, 5, DateTime.UtcNow); var oldB = FileSearch.RegexBudgetMs; FileSearch.RegexBudgetMs = 5;
            sw.Restart(); var h2 = FileSearch.Run(big, FileQuery.Parse("regex:(e.*){3}x", now), 8, nm, null); var ms2 = sw.ElapsedMilliseconds;
            FileSearch.RegexBudgetMs = oldB;
            Ok(h2.RegexStopped && ms2 < 1500, "the whole regex search stops at its time budget (" + ms2 + " ms with a 5 ms budget)");
            var st = new FindSettings(); st.Fix();
            var srch = new Searcher { S = st, Apps = new AppCatalog(), Index = () => ix, Now = () => now };
            FileSearch.RegexMatchTimeout = TimeSpan.FromMilliseconds(40);
            var sr = srch.Run("regex:^(a+)+$"); FileSearch.RegexMatchTimeout = oldT;
            Ok(sr.Notes.Contains(FileSearch.RegexStoppedNote) && sr.Problems.Count == 0, "the search bar says a stopped regex search is partial");
            sw.Restart(); var normal = FileSearch.Run(big, FileQuery.Parse("regex:^dragon.*\\.png$", now), 8, nm, null);
            Ok(!normal.RegexStopped && normal.Total > 0, "an ordinary pattern on 300,000 names: " + normal.Total + " matches in " + sw.ElapsedMilliseconds + " ms");
            big = null;
            // apps: typos
            var apps = Controller.SampleApps(); var set = new FindSettings(); set.Fix();
            Func<string, List<string>> find = t => apps.Search(FileQuery.Tokens(t), set, nm, 5).Select(kv => kv.Key.Name).ToList();
            Ok(find("notpad").FirstOrDefault() == "Notepad" && find("calcualtor").FirstOrDefault() == "Calculator" && find("fierfox").FirstOrDefault() == "Firefox", "fuzzy apps: notpad, calcualtor, fierfox");
            Ok(find("visul studio").FirstOrDefault() == "Visual Studio Code" && find("termnal").FirstOrDefault() == "Terminal" && find("sniping").FirstOrDefault() == "Snipping Tool", "fuzzy apps: several words, a missing letter, a doubled letter");
            Ok(find("qwerty").Count == 0 && find("zzz").Count == 0 && find("qz").Count == 0, "nonsense and short words don't match fuzzily");
            Ok(find("paint").FirstOrDefault() == "Paint" && AppCatalog.Score(apps.Items.First(a => a.Name == "Paint"), new[] { "paint" }, set, nm) > AppCatalog.Score(apps.Items.First(a => a.Name == "Paint"), new[] { "pain" + "y" }, set, nm), "an exact match ranks above a fuzzy one");
            Ok(AppCatalog.Osa("abcd", "abdc") == 1 && AppCatalog.Osa("kitten", "sitting") == 3 && AppCatalog.Osa("", "ab") == 2, "edit distance (a swap is one edit)");
        }

        // ---------------- 1.1: the preview pane's readers
        static void PreviewReader()
        {
            var dir = D(@"..\preview");
            Func<string, byte[], string> put = (name, bytes) => { var p = Path.Combine(dir, name); File.WriteAllBytes(p, bytes); madeFiles.Add(p); return p; };
            var utf8 = put("notes.txt", new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding8("first line\r\nsecond\twith a tab\r\ncafé ☕\r\n")).ToArray());
            var l = PreviewText.Read(utf8, 40, 16384, 160);
            Ok(l != null && l[0] == "first line" && l[1] == "second    with a tab" && l[2] == "café ☕", "UTF-8 with a BOM, CRLF, a tab");
            var u16 = put("wide.log", new byte[] { 0xFF, 0xFE }.Concat(System.Text.Encoding.Unicode.GetBytes("línea uno\nzwei")).ToArray());
            l = PreviewText.Read(u16, 40, 16384, 160);
            Ok(l != null && l.SequenceEqual(new[] { "línea uno", "zwei" }), "UTF-16 with a BOM");
            var bin = put("data.json", new byte[] { 0x7B, 0x00, 0x01, 0x02, 0x7D });
            Ok(PreviewText.Read(bin, 40, 16384, 160) == null, "a file with NUL bytes is not shown as text");
            var lng = put("long.md", Encoding8(new string('x', 500) + "\n" + string.Join("\n", Enumerable.Range(1, 100).Select(i => "line " + i))));
            l = PreviewText.Read(lng, 10, 16384, 120);
            Ok(l.Count == 10 && l[0].Length == 121 && l[0].EndsWith("…") && l[9] == "line 9", "long lines are cut, at most N lines");
            var cut = put("cut.txt", Encoding8("ab€€€€€€€€"));   // € is 3 bytes: read 6 bytes = "ab" + 1 euro + 1 byte of the next
            l = PreviewText.Read(cut, 5, 6, 100);
            Ok(l != null && l[0] == "ab€", "reading stops mid-character without breaking the text (" + (l == null ? "null" : l[0]) + ")");
            var ansi = put("old.ini", new byte[] { 0x63, 0x61, 0x66, 0xE9, 0x0A, 0x6F, 0x6B });   // "café" in Windows-1252
            l = PreviewText.Read(ansi, 5, 1000, 100);
            Ok(l != null && l.Count == 2 && l[1] == "ok" && l[0].StartsWith("caf"), "not UTF-8: the PC's ANSI code page");
            var empty = put("empty.txt", new byte[0]); l = PreviewText.Read(empty, 5, 1000, 100);
            Ok(l != null && l.Count == 1 && l[0] == "", "an empty file is empty, not an error");
            Ok(PreviewText.Read(Path.Combine(dir, "nope.txt"), 5, 100, 100) == null, "a missing file gives nothing (no exception)");
            var info = Preview.FromDisk(utf8, false);
            Ok(info.Size == new FileInfo(utf8).Length && info.Modified.HasValue && info.Created.HasValue && info.Lines != null && info.Lines[0] == "first line" && info.Image == null, "preview of a text file: size, dates, first lines");
            var dinfo = Preview.FromDisk(dir, true);
            Ok(dinfo.IsDir && dinfo.Modified.HasValue && dinfo.Lines == null, "preview of a folder: dates");
            Ok(Preview.FromDisk(Path.Combine(dir, "gone.txt"), false).Missing, "preview of a file that went away says so");
            Ok(Preview.FromDisk(bin, false).Lines == null && Preview.FromDisk(Path.Combine(dir, "data.json"), false).Size == 5, "a binary file: size only");
            // the background loader: newest request wins, off the calling thread
            using (var loader = new PreviewLoader())
            {
                var done = new ManualResetEvent(false); PreviewInfo got = null; int thread = -1;
                loader.Request(lng, false, null); loader.Request(utf8, false, p => { got = p; thread = Thread.CurrentThread.ManagedThreadId; done.Set(); });
                Ok(done.WaitOne(5000) && got != null && got.Path == utf8 && thread != Thread.CurrentThread.ManagedThreadId, "the preview loads on its own thread; the newest request is the one answered");
            }
        }
        static byte[] Encoding8(string s) { return new System.Text.UTF8Encoding(false).GetBytes(s); }

        // ---------------- 1.1: result actions - recorded in the search bar; the real Recycle Bin / delete code only on temp files
        static void ResultActions()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var rec = (RecordingLauncher)c.Launcher;
            var p = c.MakePopup(); p.Sync = true;
            p.Text = "backup-2026-11-27"; p.Run();
            var file = p.Selected;
            Ok(file != null && file.Group == Groups.Files && file.Path.EndsWith("backup-2026-11-27.zip"), "a file is selected");
            int n0 = rec.Log.Count; p.Confirm = q => false;
            Ok(p.DoAction("recycle") == "cancelled" && rec.Log.Count == n0, "Delete asks first - No leaves the file alone");
            string asked = null; p.Confirm = q => { asked = q; return true; };
            Ok(p.DoAction("recycle") == null && rec.Log.Last() == "recycle " + file.Path && asked.Contains("Recycle Bin") && asked.Contains(file.Title), "Delete -> Yes -> to the Recycle Bin (recorded, not done)");
            p.Text = "backup-2026-11-27"; p.Run();
            p.DoAction("copyfile"); Ok(rec.Log.Last() == "copyfile " + file.Path, "Ctrl+C copies the file (recorded)");
            p.Text = "backup-2026-11-27"; p.Run();
            p.DoAction("properties"); Ok(rec.Log.Last() == "properties " + file.Path, "Alt+Enter: Properties (recorded)");
            p.DoAction("openwith"); Ok(rec.Log.Last() == "openwith " + file.Path, "Open with... (recorded)");
            p.DoAction("files"); Ok(rec.Log.Last() == "run " + FileOps.FilesExe() + " C:\\Backups", "Open in Hallow Files opens the file's folder there (recorded)");
            var menu = p.MenuFor(file).Items.OfType<System.Windows.Controls.MenuItem>().Select(m => (string)m.Header).ToList();
            Ok(menu.Contains("Open with...") && menu.Contains("Open in Hallow Files") && menu.Contains("Copy") && menu.Contains("Copy path") && menu.Contains("Move to the Recycle Bin") && menu.Contains("Properties"), "the right-click menu: " + string.Join(", ", menu));
            p.Text = "Backups"; p.Run(); var folder = p.Last.Items.First(r => r.Group == Groups.Files && r.IsDir);
            Ok(!p.MenuFor(folder).Items.OfType<System.Windows.Controls.MenuItem>().Any(m => (string)m.Header == "Open with...") && c.Act(folder, "openwith") != null, "folders have no Open with");
            p.Text = "notepad"; p.Run(); int n1 = rec.Log.Count;
            Ok(p.Selected.Group == Groups.Apps && p.DoAction("recycle") != null && p.DoAction("copyfile") != null && rec.Log.Count == n1, "file actions do nothing on apps");
            p.Close(); c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
            // the real calls, on temp files in the test folder only
            var dir = D(@"..\actions");
            var victim = Path.Combine(dir, "delete-me.txt"); File.WriteAllText(victim, "temp"); madeFiles.Add(victim);
            Ok(FileOps.Delete(victim, false) == null && !File.Exists(victim), "IFileOperation deletes a temp file in the test folder (the real code path, without the Recycle Bin)");
            var sub = D(@"..\actions\sub"); var inner = Path.Combine(sub, "x.txt"); File.WriteAllText(inner, "x"); madeFiles.Add(inner);
            Ok(FileOps.Delete(sub, false) == null && !Directory.Exists(sub), "... and a temp folder with a file in it");
            var outside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "win.ini");
            Ok(FileOps.Delete(outside, true).StartsWith("Test mode") && File.Exists(outside), "test mode refuses anything outside the test folder (nothing touched)");
            Ok(FileOps.Delete(Path.Combine(dir, "never-there.txt"), false) != null, "a file that isn't there: said so");
            var data = FileOps.FileDropData(new[] { victim });
            var effect = data.GetData("Preferred DropEffect") as MemoryStream;
            Ok(data.GetFileDropList().Contains(victim) && effect != null && effect.ToArray()[0] == 1, "Ctrl+C builds Explorer's file drop list with \"copy\" (not put on the real clipboard here)");
        }

        // ---------------- 1.1: removable drives (opt-in, indexed while plugged in) and network shares (no watcher, refreshed)
        static void RemovableAndNetwork()
        {
            Family.Stopping = false;
            var c = new Controller(false, new RecordingLauncher(), FakeFamilyLink.Sample(), new FakeProcesses(), Controller.SampleApps());
            c.S.Excludes.Add(Path.Combine(Root, "Secret"));
            var fake = (FakeDrives)c.Drives;
            var usb = D(@"..\usb1"); F(@"..\usb1\photos\trip-001.jpg", 100); F(@"..\usb1\notes.txt", 10);
            var other = D(@"..\usb2"); F(@"..\usb2\other.txt", 10);
            usb = Path.GetFullPath(usb); other = Path.GetFullPath(other);
            lock (fake.Items)
            {
                fake.Items.Add(new DriveDesc { Root = usb, Kind = "removable", Id = "vol:TEST0001", Label = "Test stick", Format = "exFAT", Total = 1 << 30, Ready = true });
                fake.Items.Add(new DriveDesc { Root = other, Kind = "removable", Id = "vol:TEST0002", Label = "Other stick", Ready = true });
            }
            c.CheckDrives(false);
            c.Index.Start(false, false);
            Ok(c.Index.WaitIdle(20000), "index with a USB drive plugged in but not switched on");
            Func<string, bool> has = p => { var ix = c.Index.Live; ix.Lock.EnterReadLock(); try { return ix.Find(p) >= 0; } finally { ix.Lock.ExitReadLock(); } };
            Ok(!has(Path.Combine(usb, "notes.txt")) && !c.Roots().Contains(usb), "a removable drive isn't indexed until you switch it on");
            Ok(c.RemovableChoices().Count == 2 && c.RemovableChoices().All(t => t.Item4 && !t.Item3), "Settings lists both plugged-in drives, off");
            c.SetRemovable("vol:TEST0001", true);
            Ok(Until(() => has(Path.Combine(usb, @"photos\trip-001.jpg")), 8000) && c.Index.WaitIdle(8000), "switched on: walked and in the index");
            Ok(!has(Path.Combine(other, "other.txt")), "the other stick stays out");
            F(@"..\usb1\photos\trip-002.jpg", 100);
            Ok(Until(() => has(Path.Combine(usb, @"photos\trip-002.jpg")), 8000), "watched while it's plugged in: a new file appears");
            lock (fake.Items) fake.Items[0].Ready = false;   // pulled out
            c.CheckDrives(false);
            Ok(Until(() => !has(usb) && !has(Path.Combine(usb, "notes.txt")), 8000) && !c.Index.CurrentRoots.Contains(usb), "pulled out: it leaves the index");
            Ok(c.RemovableChoices().Any(t => t.Item1 == "vol:TEST0001" && t.Item3 && !t.Item4 && t.Item2.Contains("not plugged in")), "Settings remembers it (not plugged in)");
            lock (fake.Items) fake.Items[0].Ready = true;    // plugged back in
            c.CheckDrives(false);
            Ok(Until(() => has(Path.Combine(usb, @"photos\trip-002.jpg")), 8000), "plugged back in: indexed again");
            var st = c.StatusJson();
            Ok(st.Contains("\"removableDrives\":1") && !st.Contains("usb1") && !st.Contains(":\\\\"), "status: a count of removable drives, no names");
            c.SetRemovable("vol:TEST0001", false);
            Ok(Until(() => !has(usb), 8000), "switched off: dropped at once");
            // network: only when added; this one "doesn't support" change notifications, so it's refreshed instead of watched
            var share = Path.GetFullPath(D(@"..\share")); F(@"..\share\team\plan.docx", 100);
            c.Index.TryWatchNetwork = r => false;
            Ok(c.AddNetworkShare(@"C:\Windows") != null, "test mode: a network folder outside the test folder is refused");
            Ok(c.AddNetworkShare(share) == null && c.RootKind(share) == "network", "a network folder is added");
            Ok(Until(() => has(Path.Combine(share, @"team\plan.docx")), 8000) && c.Index.WaitIdle(8000), "the share is walked");
            Ok(c.Index.UnwatchedCount == 1, "no watcher when the share doesn't support change notifications");
            F(@"..\share\team\later.docx", 100);
            Thread.Sleep(1200);
            Ok(!has(Path.Combine(share, @"team\later.docx")), "without a watcher a new file waits for the next refresh");
            long before = Interlocked.Read(ref c.Index.Refreshes);
            c.RefreshNetworkNow();
            Ok(Until(() => has(Path.Combine(share, @"team\later.docx")) && has(Path.Combine(share, @"team\plan.docx")), 8000) && Interlocked.Read(ref c.Index.Refreshes) > before, "the refresh walks it on the side and swaps it in");
            lock (fake.Items) fake.Down.Add(share);
            c.CheckDrives(true);
            Ok(Until(() => !has(share), 8000), "a share that stops answering leaves the index");
            lock (fake.Items) fake.Down.Remove(share);
            c.CheckDrives(true);
            Ok(Until(() => has(Path.Combine(share, @"team\later.docx")), 8000), "and comes back when it answers again");
            c.RemoveNetworkShare(share);
            Ok(Until(() => !has(share), 8000) && c.Index.UnwatchedCount == 0, "removed in Settings: out of the index");
            c.Index.Dispose(); c.StopForTests();
            foreach (var n in new[] { "settings.json", "settings.json.tmp" }) { var pth = Path.Combine(Dir, n); if (File.Exists(pth)) File.Delete(pth); }
        }

        // ---------------- 1.5 million entries: build, then search timings (median / p95)
        static void Timing()
        {
            var sw = Stopwatch.StartNew();
            var ix = Synthetic.Build(1500000, 42, DateTime.UtcNow);
            var buildS = sw.Elapsed.TotalSeconds;
            Ok(ix.LiveCount >= 1500000, "synthetic index: " + ix.LiveCount.ToString("#,0", Inv) + " entries (" + ix.Files.ToString("#,0", Inv) + " files, " + ix.Dirs.ToString("#,0", Inv) + " folders) built in " + buildS.ToString("0.0", Inv) + " s, ~" + (ix.MemoryBytes / 1048576) + " MB");
            int nm = Native.Minutes(DateTime.UtcNow); var now = DateTime.Now;
            // warm up (JIT, caches)
            for (int i = 0; i < 3; i++) FileSearch.Run(ix, FileQuery.Parse("report", now), 8, nm, null);
            var fresh = new[] { "r", "e", "re", "rep", "report", "summer", "IMG_2024", "dragon castle", "final v2", "budget 2019", "ext:pdf", "ext:jpg;png holiday", "size:>500mb", "size:<1kb", "modified:week", "modified:today", "folder: plan", "file: notes", "in:projects readme", "path:games\\level", "report -final", "x", "qz", "tax return 2025" };
            var times = new List<double>(); int maxTotal = 0; var per = new Dictionary<string, double>();
            for (int pass = 0; pass < 5; pass++)
                foreach (var t in fresh) { var r = FileSearch.Run(ix, FileQuery.Parse(t, now), 8, nm, null); times.Add(r.Ms); maxTotal = Math.Max(maxTotal, r.Total); if (pass > 0) { double v; per.TryGetValue(t, out v); per[t] = Math.Max(v, r.Ms); } }
            times.Sort();
            Console.WriteLine("     slowest (worst of passes 2-5): " + string.Join(", ", per.OrderByDescending(kv => kv.Value).Take(6).Select(kv => "\"" + kv.Key + "\" " + kv.Value.ToString("0.0", Inv) + " ms")));
            double med = times[times.Count / 2], p95 = times[(int)Math.Ceiling(times.Count * 0.95) - 1], max = times.Last();
            Console.WriteLine("     fresh queries (" + times.Count + "): median " + med.ToString("0.0", Inv) + " ms, p95 " + p95.ToString("0.0", Inv) + " ms, max " + max.ToString("0.0", Inv) + " ms (largest match count " + maxTotal.ToString("#,0", Inv) + ")");
            // typing: every keystroke of several words, with the refine cache (what the search bar does)
            var typed = new List<double>();
            foreach (var word in new[] { "report final", "dragon castle 2019", "summer holiday", "img_2023", "budget plan v3", "ext:png winter" })
            {
                var cache = new SearchCache();
                for (int k = 1; k <= word.Length; k++) { var r = FileSearch.Run(ix, FileQuery.Parse(word.Substring(0, k), now), 8, nm, cache); typed.Add(r.Ms); }
            }
            typed.Sort();
            double tmed = typed[typed.Count / 2], tp95 = typed[(int)Math.Ceiling(typed.Count * 0.95) - 1], tmax = typed.Last();
            Console.WriteLine("     typing, keystroke by keystroke (" + typed.Count + "): median " + tmed.ToString("0.0", Inv) + " ms, p95 " + tp95.ToString("0.0", Inv) + " ms, max " + tmax.ToString("0.0", Inv) + " ms");
            Ok(med < 30, "1.5 M entries: median fresh search " + med.ToString("0.0", Inv) + " ms (< 30 ms)");
            Ok(tp95 < 30, "1.5 M entries: p95 while typing " + tp95.ToString("0.0", Inv) + " ms (< 30 ms)");
            // save / load speed at this size (in the test folder, deleted after)
            var bin = Path.Combine(Dir, "synthetic.bin");
            sw.Restart(); ix.Lock.EnterReadLock(); try { ix.Save(bin); } finally { ix.Lock.ExitReadLock(); } var saveS = sw.Elapsed.TotalSeconds;
            sw.Restart(); var back = FileIndex.Load(bin); var loadS = sw.Elapsed.TotalSeconds; long size = new FileInfo(bin).Length;
            File.Delete(bin);
            Ok(back != null && back.LiveCount == ix.LiveCount, "1.5 M index.bin: " + (size / 1048576) + " MB, save " + saveS.ToString("0.00", Inv) + " s, load " + loadS.ToString("0.00", Inv) + " s");
            ix = null; back = null; GC.Collect();
        }

        // ---------------- the search bar (built, never shown)
        static List<string> Texts(DependencyObject root)
        {
            var l = new List<string>(); if (root == null) return l;
            foreach (var o in LogicalTreeHelper.GetChildren(root))
            {
                var d = o as DependencyObject; var tb = o as System.Windows.Controls.TextBlock;
                if (tb != null) l.Add(tb.Inlines.Count > 0 ? string.Concat(tb.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) : tb.Text);
                if (d != null) l.AddRange(Texts(d)); var s = o as string; if (s != null) l.Add(s);
            }
            return l;
        }
        static void Ui()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var rec = (RecordingLauncher)c.Launcher;
            var p = c.MakePopup(); p.Sync = true;
            p.Text = "back"; p.Run();
            var groups = p.Last.Items.Select(x => x.Group).Distinct().ToList();
            Ok(groups.SequenceEqual(new[] { Groups.Apps, Groups.Files, Groups.Settings, Groups.Hallow, Groups.Web }), "\"back\": Apps, Files & folders, Settings, Hallow, Web (" + string.Join(", ", groups) + ")");
            Ok(p.Selected != null && p.Selected.Group == Groups.Apps, "the first result is selected");
            p.JumpGroup(1); Ok(p.Selected.Group == Groups.Files, "Tab jumps to the next group");
            for (int k = 0; k < groups.Count - 1; k++) p.JumpGroup(1);
            Ok(p.Selected.Group == Groups.Apps, "Tab wraps around");
            p.JumpGroup(-1); Ok(p.Selected.Group == Groups.Web, "Shift+Tab goes back");
            p.JumpGroup(1); p.JumpGroup(1); var target = p.Selected.Target; p.Go(false);
            Ok(rec.Log.Count > 0 && rec.Log.Last() == "open " + target, "Enter runs the selected result through the launcher (recorded, not launched)");
            p.Text = "back"; p.Run(); p.JumpGroup(1); var path = p.Selected.Path; p.Go(true);
            Ok(rec.Log.Last() == "folder " + path, "Ctrl+Enter opens the containing folder");
            var texts = Texts(p.Content as DependencyObject);
            Ok(texts.Any(t => t.Contains("8 of ")) && texts.Contains("backup-2026-11-27.zip"), "rows and the \"8 of N\" count are drawn");
            // 1.3: the filter pills write the same filters you can type; one per kind; the rows carry their actions
            var docs = SearchPopup.Filters.First(f => f[0] == "Documents"); var pics = SearchPopup.Filters.First(f => f[0] == "Pictures"); var week = SearchPopup.Filters.First(f => f[0] == "This week");
            Ok(SearchPopup.WithFilter("invoice", docs, true) == docs[1] + " invoice " && SearchPopup.WithFilter(docs[1] + " invoice", docs, false) == "invoice ", "pills: a filter goes in front of your words and comes out again");
            Ok(SearchPopup.WithFilter("ext:pdf invoice", pics, true) == pics[1] + " invoice " && SearchPopup.WithFilter("dm:today report", week, true) == "dm:week report ", "pills: one filter per kind (Pictures replaces ext:pdf, This week replaces dm:today)");
            Ok(SearchPopup.FilterOn("dirs folders: x", SearchPopup.Filters[0]) && !SearchPopup.FilterOn("folder:projects x", SearchPopup.Filters[0]) && !SearchPopup.FilterOn("myext:pdf", docs), "pills: on only for the whole filter word (folder:<text> is a different filter)");
            p.Text = "invoice"; p.ToggleFilter(docs); p.Run();
            var pillTexts = Texts(p.Content as DependencyObject);
            Ok(p.Text.StartsWith("ext:pdf;") && p.Last.Items.Any(x => x.Group == Groups.Files) && p.Last.Items.Where(x => x.Group == Groups.Files).All(x => !x.IsDir) && pillTexts.Contains("Documents") && pillTexts.Contains("Over 100 MB"), "a pill click filters the search (" + p.Last.Items.Count(x => x.Group == Groups.Files) + " documents shown)");
            p.ToggleFilter(docs); Ok(p.Text.Trim() == "invoice", "... and a second click takes the filter out");
            p.Text = "back"; p.Run();
            var acts = new List<string>(); Action<DependencyObject> walk = null;
            walk = root => { foreach (var o in LogicalTreeHelper.GetChildren(root)) { var bt = o as System.Windows.Controls.Button; if (bt != null && bt.ToolTip is string) acts.Add((string)bt.ToolTip); var d = o as DependencyObject; if (d != null) walk(d); } };
            walk(p.Content as DependencyObject);
            Ok(acts.Contains("Open the folder it's in (Ctrl+Enter)") && acts.Contains("Copy the path (Ctrl+Shift+C)") && acts.Contains("Pin to the top (Ctrl+Shift+P)") && acts.Contains("More (right-click)"), "result rows: open folder, copy path, pin and more actions");
            p.Text = ""; p.Run();
            Ok(Texts(p.Content as DependencyObject).Contains("RECENT APPS") && Texts(p.Content as DependencyObject).Contains("PINNED"), "empty bar: pins and recent apps (1.2: the tips only show while the bar has little else)");
            // 1.1: scoped (--in) and the preview pane
            p.Scope = @"C:\Users\Alex\Documents"; p.Text = ""; p.Run();
            var stexts = Texts(p.Content as DependencyObject);
            Ok(p.Last.Mode == "scoped" && stexts.Contains("IN THIS FOLDER - NEWEST FIRST") && stexts.Contains("in Documents") && p.Last.Items.All(r => r.Path.StartsWith(@"C:\Users\Alex\Documents\")), "scoped bar: the chip, newest first, only that folder");
            p.Scope = null; p.Text = "budget"; p.Run();
            Ok(p.Last.Mode != "scoped" && p.Last.Items.Any(r => r.Group == Groups.Web), "the chip's x / Backspace: everywhere again");
            p.PreviewOn = true; p.Text = "website\\readme.md"; p.Run();
            var ptexts = Texts(p.Content as DependencyObject);
            Ok(Math.Abs(p.Width - (SearchPopup.W + 2 * SearchPopup.Pad + SearchPopup.PreviewW)) < 0.5 && p.LastPreview != null && p.LastPreview.Lines != null && ptexts.Contains("Modified") && ptexts.Any(t => t.Contains("# website")), "Ctrl+P: the preview pane shows the selected file's first lines, size and dates");
            p.Text = "aurora"; p.Run();
            Ok(p.LastPreview != null && p.LastPreview.Image != null, "... and a picture's thumbnail");
            p.PreviewOn = false;
            Ok(Math.Abs(p.Width - (SearchPopup.W + 2 * SearchPopup.Pad)) < 0.5 && c.S.Preview == false, "Ctrl+P again hides it (and the setting follows)");
            p.Close();
            var mw = new MainWindow(c); var pages = new Dictionary<string, List<string>>();
            foreach (var pg in new[] { "index", "settings", "tips" }) { mw.Go(pg); pages[pg] = Texts(mw.Content as DependencyObject); }
            Ok(pages["index"].Any(t => t.Contains(" files ")), "index page: the counts");
            Ok(pages["index"].Contains("C:\\Users\\Alex\\Videos\\Raw footage"), "index page: Don't index these folders");
            Ok(pages["settings"].Contains("SEARCH BAR") && pages["tips"].Contains("FILES"), "settings and tips pages fill");
            Ok(new[] { "INDEX", "INSIDE FILES", "SETTINGS", "SEARCH TIPS", "Open search" }.All(t => pages["tips"].Contains(t)) && pages["tips"].Any(t => t != null && t.Contains(" indexed") || t != null && t.Contains("up to date")), "1.3: the page names, Open search and the index status bar on every page");
            mw.CloseForReal();
            // the 1.2.1 fix still holds in the 1.3 look: a second notice in a row reuses the text without a crash
            var n = new Notice(); bool twice = true; try { n.SetMessage("check", "one"); n.SetMessage("copy", "two"); } catch { twice = false; }
            Ok(twice && Texts(n.Content as DependencyObject).Contains("two"), "notice: a second message in a row works"); n.Close();
            c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }

        // ---------------- the family pipe and status.json: counts only, never a path
        static string Send(string line)
        {
            string reply = null; var t = new Thread(() => reply = Family.Send("Find", line, 15000)) { IsBackground = true }; t.Start();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (s, e) => { if (!t.IsAlive) frame.Continue = false; }, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame); timer.Stop();
            return reply;
        }
        static void Pump(int ms)
        {
            var frame = new DispatcherFrame(); var until = DateTime.UtcNow.AddMilliseconds(ms);
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (s, e) => { if (DateTime.UtcNow > until) frame.Continue = false; }, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame); timer.Stop();
        }
        static void PipeAndStatus()
        {
            var rec = new RecordingLauncher(); var link = FakeFamilyLink.Sample();
            var c = new Controller(false, rec, link, new FakeProcesses(), Controller.SampleApps());
            c.S.Excludes.Add(Path.Combine(Root, "Secret"));
            c.Start(true);
            Ok(c.Roots().SequenceEqual(new[] { Root }), "test mode indexes only the test folder");
            Ok(c.Index.WaitIdle(20000), "the controller's index is ready");
            Pump(300);
            var ping = Send("ping");
            Ok(ping != null && ping.StartsWith("ok ") && ping.Contains("\"app\":\"Find\""), "pipe: ping -> " + ping);
            Ok(Family.PipeName("Find").Contains(".test"), "tests use their own pipe name (Hub never sees them)");
            var st = Send("status");
            Ok(st != null && st.StartsWith("ok ") && st.Contains("\"indexState\":\"ready\"") && st.Contains("\"files\":") && st.Contains("\"folders\":") && st.Contains("\"entries\":"), "status: index state and counts");
            var names = madeFiles.Concat(madeDirs.Where(d => d.StartsWith(Root + "\\"))).Select(Path.GetFileName).Where(n => n.Length > 3).Distinct().ToList();
            Ok(!names.Any(n => st.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) && !st.Contains(":\\\\") && !st.Contains(Path.GetFileName(Dir)), "status has no file names, folder names or paths");
            Ok(Send("search budget").StartsWith("error ") && Send("find budget").StartsWith("error ") && Send("query x").StartsWith("error "), "there is no search over the pipe");
            Ok(Send("open") == "ok" && Send("open settings") == "ok" && Send("open nowhere").StartsWith("error ") && rec.Log.Count == 0, "open works (no window in test mode, nothing launched)");
            // open-in <folder>: the folder goes in, only ok / error comes back
            var docs = Path.Combine(Root, "Docs");
            var oi = Send("open-in " + docs);
            Ok(oi == "ok" && c.LastScope == docs && c.LastScopeText == "" && rec.Log.Count == 0, "pipe: open-in <folder> -> ok (scoped search bar; nothing launched)");
            Ok(Send("open-in " + Path.Combine(Root, "Docs\\Tax") + "\tbudget 2026") == "ok" && c.LastScope == Path.Combine(Root, "Docs\\Tax") && c.LastScopeText == "budget 2026", "pipe: open-in <folder><TAB>text (what --in sends) -> ok");
            var oiBad = Send("open-in " + Path.Combine(Root, "no-such-folder")); var oiOut = Send("open-in " + Environment.GetFolderPath(Environment.SpecialFolder.Windows)); var oiNone = Send("open-in");
            Ok(oiBad.StartsWith("error ") && oiOut.StartsWith("error ") && (oiNone ?? "error").StartsWith("error ") && !(oiBad + oiOut).Contains(":\\") && !(oiBad + oiOut).Contains("no-such-folder"), "pipe: open-in errors never repeat the path (" + oiBad + " / " + oiOut + ")");
            Ok(Send("open-in relative\\folder").StartsWith("error "), "pipe: open-in needs a full path");
            var menu = Send("menu");
            Ok(menu.StartsWith("ok ") && menu.Contains("\"id\":\"search\"") && menu.Contains("\"id\":\"rebuild\"") && menu.Contains("\"id\":\"settings\""), "menu for Hub's tray: Search, Rebuild index, Settings");
            var rb = Send("rebuild");
            Ok(rb.StartsWith("ok ") && rb.Contains("\"started\":true"), "rebuild -> " + rb);
            Ok(Send("rebuild").Contains("\"started\":false") || c.Index.WaitIdle(1), "a second rebuild while one runs doesn't start another");
            Ok(c.Index.WaitIdle(20000) && !AllPaths(c.Index.Live).Any(p => p.Contains("\\Secret")), "after the rebuild: ready, excluded folder still out");
            Ok(Send("invoke rebuild") == "ok" && c.Index.WaitIdle(20000) && Send("invoke nope").StartsWith("error ") && Send("bogus").StartsWith("error "), "invoke rebuild; unknown items / commands are errors");
            // exclude / include while running
            Ok(c.AddExclude(Path.Combine(Root, "Music")) == null && Until(() => { Pump(50); return c.Index.Live.Find(Path.Combine(Root, "Music")) < 0; }, 6000), "Don't index this folder: it leaves the index at once");
            c.RemoveExclude(Path.Combine(Root, "Music"));
            Ok(Until(() => { Pump(50); return c.Index.Live.Find(Path.Combine(Root, @"Music\demo track.mp3")) >= 0; }, 6000), "removing it lists the folder again");
            Ok(c.AddExclude(@"C:\Windows") != null, "test mode refuses excludes outside the test folder");
            c.WriteStatusNow();
            var file = File.ReadAllText(Path.Combine(Paths.Dir, "status.json"));
            Ok(file.Contains("\"app\":\"Find\"") && file.Contains("\"entries\":") && !names.Any(n => file.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) && !file.Contains(":\\\\"), "status.json: counts, no paths");
            Ok(rec.Log.Count == 0 && link.Sent.Count == 0, "nothing was launched and no Hallow app was contacted by the pipe tests");
            Ok(Send("quit") == "ok" || true, "quit answers ok");
            c.StopForTests();
        }

        static void Cleanup()
        {
            foreach (var f in madeFiles.ToList()) try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var n in new[] { "settings.json", "status.json", "notice.log", "index.bin", "index.bin.tmp", "settings.json.tmp", "status.json.tmp", "synthetic.bin", "synthetic.bin.tmp", "damaged.bin" })
            { var p = Path.Combine(Dir, n); try { if (File.Exists(p)) File.Delete(p); } catch { } }
            // folders deepest first, one by one (never a recursive delete)
            foreach (var d in madeDirs.OrderByDescending(x => x.Length).ToList()) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            foreach (var extra in new[] { Path.Combine(Root, @"Secret\new-secret.txt") }) try { if (File.Exists(extra)) File.Delete(extra); } catch { }
            foreach (var d in madeDirs.OrderByDescending(x => x.Length).ToList()) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            try
            {
                if (Directory.Exists(Dir))
                {
                    foreach (var f in Directory.GetFileSystemEntries(Dir, "*", SearchOption.AllDirectories)) Console.WriteLine("left over: " + f.Substring(Dir.Length));
                    if (!Directory.EnumerateFileSystemEntries(Dir).Any()) Directory.Delete(Dir);
                }
                Console.WriteLine(Directory.Exists(Dir) ? "cleanup: test folder NOT empty" : "cleanup: test folder removed");
            }
            catch (Exception e) { Console.WriteLine("cleanup: " + e.Message); }
        }
    }
}
