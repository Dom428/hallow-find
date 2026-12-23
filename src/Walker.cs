// Hallow Find - building the index without admin rights and without a driver: Hallow Find runs as you, so it can't read the NTFS
// master file table or the USN change journal directly (Everything's trick needs admin or its service). Instead every folder is
// listed with FindFirstFileEx(FindExInfoBasic, FIND_FIRST_EX_LARGE_FETCH) - no short names, big buffers - by a few worker threads
// in Windows' background mode (THREAD_MODE_BACKGROUND_BEGIN: lowest CPU *and* I/O priority, so games and copies win). Folders you
// can't read are skipped quietly; links and junctions are listed but never followed (no loops, no duplicates).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace HallowFind
{
    // the folders that are never walked: system clutter on every drive, other people's profiles, Hallow Find's own index folder and
    // "Don't index these folders"
    public class Excludes
    {
        public static readonly string[] DriveDefaults = {
            "$Recycle.Bin", "System Volume Information", @"Windows\WinSxS", @"Windows\Installer", @"Windows\servicing", @"Windows\SoftwareDistribution",
            @"Windows\assembly", @"Windows\Prefetch", @"Windows\CSC", @"Windows\System32\DriverStore\FileRepository", @"Windows\LiveKernelReports",
            "$WinREAgent", "$WINDOWS.~BT", "$Windows.~WS", "$SysReset", "Config.Msi", "Recovery", "MSOCache", "hiberfil.sys", "pagefile.sys", "swapfile.sys" };
        readonly HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Builtin = new List<string>(), User = new List<string>();
        public int Count { get { return set.Count; } }

        public void Add(string path, bool user)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var p = path.Trim().TrimEnd('\\');
            if (set.Add(p)) (user ? User : Builtin).Add(p);
        }
        public bool Has(string path) { return set.Contains(path.TrimEnd('\\')); }
        // the path or one of its parent folders is excluded (for change events)
        public bool Covers(string path)
        {
            var p = path.TrimEnd('\\');
            while (p.Length > 2)
            {
                if (set.Contains(p)) return true;
                int k = p.LastIndexOf('\\'); if (k <= 0) break;
                p = p.Substring(0, k);
            }
            return false;
        }

        // roots: "C:" style drive roots (or test folders); profilesRoot = C:\Users, me = this user's profile folder
        public static Excludes Build(IEnumerable<string> roots, IEnumerable<string> user, string indexDir, string profilesRoot, string me)
        {
            var e = new Excludes();
            foreach (var r in roots)
            {
                if (r.Length == 2 && r[1] == ':') foreach (var d in DriveDefaults) e.Add(r + "\\" + d, false);
            }
            // other people's profiles (most aren't readable anyway): everything in C:\Users except you and Public
            try
            {
                if (!string.IsNullOrEmpty(profilesRoot) && Directory.Exists(profilesRoot))
                    foreach (var d in Directory.GetDirectories(profilesRoot))
                    {
                        var n = Path.GetFileName(d);
                        if (string.Equals(d.TrimEnd('\\'), (me ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || string.Equals(n, "Public", StringComparison.OrdinalIgnoreCase)) continue;
                        e.Add(d, false);
                    }
            }
            catch { }
            if (!string.IsNullOrEmpty(indexDir)) e.Add(indexDir, false);
            if (user != null) foreach (var u in user) e.Add(u, true);
            return e;
        }
    }

    public class Walker
    {
        public volatile bool Cancel;
        public Func<bool> Paused = () => false;
        public Excludes Ex = new Excludes();
        public bool SkipHidden;
        public int Threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
        public long Scanned, Folders, Denied;

        public struct Kid { public string Name; public uint Attr; public long Size; public int Min; }
        struct Item { public int Id; public string Path; }

        // lists everything under the folder entry `id` (which must have no children yet) into the index
        public void Walk(FileIndex ix, int id, string path)
        {
            var stack = new Stack<Item>(); stack.Push(new Item { Id = id, Path = path.TrimEnd('\\') });
            var gate = new object(); int active = 0;
            ThreadStart work = () =>
            {
                Native.BackgroundMode(true);
                var kids = new List<Kid>(); var newDirs = new List<Item>();
                try
                {
                    for (; ; )
                    {
                        Item it;
                        lock (gate)
                        {
                            while (stack.Count == 0 || Cancel)
                            {
                                if (active == 0 || Cancel) { Monitor.PulseAll(gate); return; }
                                Monitor.Wait(gate);
                            }
                            it = stack.Pop(); active++;
                        }
                        try
                        {
                            while (Paused() && !Cancel) Thread.Sleep(500);
                            kids.Clear(); newDirs.Clear();
                            List(it.Path, kids);
                            Interlocked.Increment(ref Folders);
                            if (kids.Count > 0 && !Cancel)
                            {
                                ix.Lock.EnterWriteLock();
                                try
                                {
                                    if (ix.IsLive(it.Id))
                                        foreach (var k in kids)
                                        {
                                            bool dir = (k.Attr & Native.AttrDirectory) != 0;
                                            string full = it.Path + "\\" + k.Name;
                                            if (Ex.Count > 0 && Ex.Has(full)) continue;
                                            int nid = ix.Add(it.Id, k.Name, k.Attr, k.Size, k.Min);
                                            if (dir && (k.Attr & Native.AttrReparse) == 0) newDirs.Add(new Item { Id = nid, Path = full });
                                        }
                                }
                                finally { ix.Lock.ExitWriteLock(); }
                                Interlocked.Add(ref Scanned, kids.Count);
                            }
                        }
                        finally
                        {
                            lock (gate) { foreach (var d in newDirs) stack.Push(d); active--; Monitor.PulseAll(gate); }
                        }
                    }
                }
                finally { Native.BackgroundMode(false); }
            };
            if (Threads <= 1) { work(); return; }
            var threads = new List<Thread>();
            for (int t = 0; t < Threads; t++) { var th = new Thread(work) { IsBackground = true, Name = "index walk", Priority = ThreadPriority.BelowNormal }; th.Start(); threads.Add(th); }
            foreach (var th in threads) th.Join();
        }

        void List(string dir, List<Kid> into) { if (!ListDir(dir, SkipHidden, into)) Interlocked.Increment(ref Denied); }
        // one folder's entries (false = it couldn't be read). 1.6: also how the catch-up at start lists a folder that changed.
        public static bool ListDir(string dir, bool skipHidden, List<Kid> into)
        {
            Native.WIN32_FIND_DATA d;
            var h = Native.FindFirstFileEx(Native.Long(dir) + "\\*", Native.FindExInfoBasic, out d, Native.FindExSearchNameMatch, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return false;
            try
            {
                do
                {
                    var n = d.cFileName;
                    if (n == null || n.Length == 0 || n == "." || n == "..") continue;
                    if (skipHidden && (d.dwFileAttributes & (Native.AttrHidden | Native.AttrSystem)) != 0) continue;
                    bool isDir = (d.dwFileAttributes & Native.AttrDirectory) != 0;
                    into.Add(new Kid { Name = n, Attr = d.dwFileAttributes, Size = isDir ? 0 : ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow, Min = Native.Minutes(d.ftLastWriteLow, d.ftLastWriteHigh) });
                } while (Native.FindNextFile(h, out d));
            }
            finally { Native.FindClose(h); }
            return true;
        }
    }
}
