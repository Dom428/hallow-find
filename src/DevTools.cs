// Hallow Find - developer measurement: "HallowFind.exe --time-walk C: <temp folder>" walks one drive exactly like the real index
// (same excludes, same background-mode workers), saves the result to <temp folder>\walk-timing.bin to time saving and loading,
// times some searches on it, writes walk-timing.txt next to it - numbers only, never a file name - and deletes the .bin again.
// Nothing outside the temp folder is written; no settings, tray, hotkey or pipe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowFind
{
    public static class DevTools
    {
        public static int TimeWalk(string root, string tempDir)
        {
            var inv = CultureInfo.InvariantCulture; var rep = new StringBuilder();
            root = root.Trim().TrimEnd('\\');
            Directory.CreateDirectory(tempDir);
            var me = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var ex = Excludes.Build(new[] { root }, null, Paths.IndexDir, Path.GetDirectoryName(me.TrimEnd('\\')), me);
            var w = new Walker { Ex = ex };
            long before = GC.GetTotalMemory(true);
            var ix = new FileIndex(1 << 20, 1 << 24);
            var sw = Stopwatch.StartNew();
            int id; ix.Lock.EnterWriteLock(); try { id = ix.AddRoot(root); } finally { ix.Lock.ExitWriteLock(); }
            w.Walk(ix, id, root);
            var walkS = sw.Elapsed.TotalSeconds;
            ix.Lock.EnterWriteLock(); try { ix.Trim(); } finally { ix.Lock.ExitWriteLock(); }
            long after = GC.GetTotalMemory(true);
            rep.AppendLine("Root: " + root + "   workers: " + w.Threads + "   background mode: yes");
            rep.AppendLine("Walk: " + walkS.ToString("0.0", inv) + " s   entries: " + ix.LiveCount.ToString("#,0", inv) + "   files: " + ix.Files.ToString("#,0", inv) + "   folders: " + ix.Dirs.ToString("#,0", inv) + "   unreadable folders skipped: " + w.Denied.ToString("#,0", inv) + "   excluded paths: " + ex.Count);
            rep.AppendLine("Memory after the walk (trimmed): index arrays " + (ix.MemoryBytes / 1048576) + " MB; managed heap grew " + ((after - before) / 1048576) + " MB");
            var bin = Path.Combine(tempDir, "walk-timing.bin");
            sw.Restart(); ix.Save(bin); var saveS = sw.Elapsed.TotalSeconds; long size = new FileInfo(bin).Length;
            sw.Restart(); var back = FileIndex.Load(bin); var loadS = sw.Elapsed.TotalSeconds;
            rep.AppendLine("index.bin: " + (size / 1048576.0).ToString("0.0", inv) + " MB   save " + saveS.ToString("0.00", inv) + " s   load " + loadS.ToString("0.00", inv) + " s   round trip ok: " + (back != null && back.LiveCount == ix.LiveCount));
            File.Delete(bin);
            rep.AppendLine("Deleted the temp copy: " + !File.Exists(bin));
            // searches on the real data - timings and counts only
            var now = Native.Minutes(DateTime.UtcNow);
            var qs = new[] { "a", "re", "rep", "repo", "report", "win", "dll", "2024", "setup exe", "ext:dll", "ext:png;jpg", "size:>100mb", "modified:week", "in:windows sys", "path:program files\\common", "-x zz", "e" };
            var times = new List<double>();
            for (int pass = 0; pass < 3; pass++)
                foreach (var t in qs) { var q = FileQuery.Parse(t, DateTime.Now); var r = FileSearch.Run(back ?? ix, q, 8, now, null); if (pass > 0) times.Add(r.Ms); }
            times.Sort();
            rep.AppendLine("Search on this index (" + times.Count + " fresh queries, no refine): median " + times[times.Count / 2].ToString("0.0", inv) + " ms   p95 " + times[(int)Math.Min(times.Count - 1, Math.Ceiling(times.Count * 0.95) - 1)].ToString("0.0", inv) + " ms   max " + times.Last().ToString("0.0", inv) + " ms");
            File.WriteAllText(Path.Combine(tempDir, "walk-timing.txt"), rep.ToString());
            return 0;
        }
    }
}
