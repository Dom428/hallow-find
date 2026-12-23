// Hallow Find - keeping the index: load index.bin at start (search works at once), walk the drives in the background (the first
// time, after "Rebuild index", and - unless switched off - once after each start to catch what changed while Hallow Find was
// closed), and keep it current with FileSystemWatcher. Each drive gets one watcher per top-level folder plus one for the drive's
// own files, so when Windows' change buffer overflows (a big copy or unzip) only that top-level folder is listed again.
// Every change event is handled by looking at the path again (exists? folder? size? time?), so events can be merged, repeated or
// replayed safely. While a walk is running, events are kept and replayed on the new index before it replaces the old one.
// One writer at a time: the walk while it builds a new index, otherwise the change thread.
// 1.6: the catch-up after a start reads each folder's last-write time (NTFS changes it when an entry is added, removed or renamed)
// and lists again only the folders that changed; a full walk still runs every N days, on a failed index check, when most folders
// changed, and for drives that don't keep folder times (FAT / exFAT, network).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace HallowFind
{
    public class IndexService : IDisposable
    {
        public volatile FileIndex Live;
        public volatile string State = "starting";      // starting | loading | building | refreshing | ready | off
        public volatile bool GamePaused;
        public Func<List<string>> RootsProvider = () => new List<string>();
        public Func<Excludes> ExcludesProvider = () => new Excludes();
        public Func<bool> SkipHidden = () => false;
        public string IndexFile;                         // null = never saved (tests)
        public string IgnoreDir, IgnoreDir2;             // change events for files directly in these folders are ignored (index.bin, status.json)
        public event Action Changed;                     // state / counts changed (may come from any thread)
        public DateTime? LastRebuild; public double LastRebuildSeconds;
        public int WalkerThreads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
        public Func<string, string> RootKind = r => r.StartsWith(@"\\") ? "network" : "fixed";   // fixed | removable | network
        public Func<string, bool> TryWatchNetwork = null;  // tests: pretend a share does / doesn't support change notifications
        readonly HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);       // what should be indexed now
        readonly HashSet<string> unwatched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // network roots without a watcher
        public List<string> CurrentRoots { get { lock (q) return roots.ToList(); } }
        public int UnwatchedCount { get { lock (q) return unwatched.Count; } }

        Walker walker; FileIndex target; volatile bool walking, stopping;
        int expected;                                    // the old index's size while refreshing (for a progress estimate)
        string walkingRoot;
        readonly object q = new object();
        List<Ev> pending = new List<Ev>(); readonly List<Ev> replay = new List<Ev>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Dictionary<string, FileSystemWatcher> byPath = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
        Thread changes;
        FileIndex savedIx; int savedVersion = -1;
        public long EventsHandled, Overflows;

        enum K { Path, Rename, Overflow, Exclude, Include, AddRoot, RemoveRoot, Refresh, CatchUp }
        class Ev { public K Kind; public string A, B; }

        public bool Walking { get { return walking || catching; } }   // 1.6: the catch-up at start counts as indexing (pause for games, progress, no Rebuild meanwhile)
        public long Scanned { get { if (catching) return Interlocked.Read(ref catchChecked); var w = walker; return w == null ? 0 : Interlocked.Read(ref w.Scanned); } }
        public string WalkingRoot { get { return walkingRoot; } }
        // 0-100 while refreshing (the old index size is the estimate), -1 when unknown
        public int Progress { get { if (catching) return catchTotal <= 0 ? -1 : (int)Math.Min(99, Interlocked.Read(ref catchChecked) * 100 / catchTotal); if (!walking || expected <= 0) return -1; return (int)Math.Min(99, Scanned * 100 / expected); } }
        public int WatcherCount { get { if (SnapWatchers >= 0) return SnapWatchers; lock (watchers) return watchers.Count; } }
        // --snap: made-up states (no thread, no disk)
        public int SnapWatchers = -1;
        public void SnapReady(FileIndex ix) { walking = false; walker = null; Live = ix; State = "ready"; LastRebuild = ix.BuiltUtc; LastRebuildSeconds = ix.BuildSeconds; }
        public void SnapWalking(bool building, long scanned, int expectedCount, string root) { walking = true; expected = expectedCount; walkingRoot = root; walker = new Walker(); walker.Scanned = scanned; State = building ? "building" : "refreshing"; }

        // ================================================================ start / stop
        public void Start(bool refreshAtStart, bool async)
        {
            changes = new Thread(ChangeLoop) { IsBackground = true, Name = "index changes" }; changes.Start();
            Action go = () =>
            {
                State = "loading"; Fire();
                var sw = Stopwatch.StartNew();
                FileIndex loaded = IndexFile == null ? null : FileIndex.Load(IndexFile);
                var want = RootsProvider();
                lock (q) { roots.Clear(); foreach (var r in want) roots.Add(r); }
                StartWatchers(want);
                if (loaded != null)
                {
                    Live = loaded; savedIx = loaded; savedVersion = loaded.Version;
                    LastRebuild = loaded.BuiltUtc; LastRebuildSeconds = loaded.BuildSeconds;
                    State = "ready"; Fire();
                    // 1.6: catching up - only the folders whose last-write time changed since index.bin are listed again; a full walk
                    // when "quick catch-up" is off, once every FullWalkDays days, or when the index doesn't hang together
                    string why = refreshAtStart ? FullWalkReason(loaded, DateTime.UtcNow, QuickCatchUp(), FullWalkDays()) : null;
                    if (refreshAtStart && why != null) { CatchUpNote = why; StartWalk(false); }
                    else
                    {
                        // drives that came or went while closed (a USB stick, a share, a drive switched off): just those, not a full walk
                        var had = loaded.RootPaths();
                        int savedMin = Native.Minutes(DateTime.UtcNow);
                        try { if (IndexFile != null && File.Exists(IndexFile)) savedMin = Native.Minutes(File.GetLastWriteTimeUtc(IndexFile)); } catch { }
                        lock (q)
                        {
                            foreach (var r in had) if (!want.Contains(r, StringComparer.OrdinalIgnoreCase)) pending.Add(new Ev { Kind = K.RemoveRoot, A = r });
                            foreach (var r in want) if (!had.Contains(r, StringComparer.OrdinalIgnoreCase)) pending.Add(new Ev { Kind = K.AddRoot, A = r, B = "nowatch" });
                            if (refreshAtStart) { catching = true; State = "refreshing"; pending.Add(new Ev { Kind = K.CatchUp, A = savedMin.ToString(System.Globalization.CultureInfo.InvariantCulture) }); }
                        }
                        if (refreshAtStart) Fire();   // (State is set inside the lock, before the change thread can see the catch-up - it may finish first)
                        wake.Set();
                    }
                }
                else StartWalk(false);
            };
            if (async) new Thread(() => go()) { IsBackground = true, Name = "index load" }.Start(); else go();
        }

        // a full re-walk; the current index keeps answering searches until the new one is done
        public bool Rebuild() { return StartWalk(false); }

        bool StartWalk(bool sync)
        {
            lock (q)
            {
                if (walking || stopping) return false;
                walking = true; replay.Clear();
            }
            var roots = RootsProvider();
            List<string> fresh;
            lock (q)
            {
                fresh = roots.Where(r => !this.roots.Contains(r)).ToList();   // (a drive that came while nobody was looking)
                this.roots.Clear(); foreach (var r in roots) this.roots.Add(r);
            }
            foreach (var r in fresh) WatchRoot(r);
            var w = new Walker { Ex = ExcludesProvider(), SkipHidden = SkipHidden(), Threads = WalkerThreads };
            w.Paused = () => GamePaused && !stopping;
            var t = new FileIndex(Math.Max(4096, Live == null ? 0 : Live.Count + 4096), Math.Max(65536, Live == null ? 0 : Live.PoolLen + 65536));
            expected = Live == null ? 0 : Live.LiveCount;
            walker = w; target = t;
            if (Live == null) Live = t;   // the first build: search sees results while it runs
            State = Live == t ? "building" : "refreshing"; Fire();
            ThreadStart run = () =>
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    foreach (var r in roots)
                    {
                        if (w.Cancel || stopping) break;
                        walkingRoot = r; Fire();
                        int id; t.Lock.EnterWriteLock(); try { id = t.AddRoot(r); } finally { t.Lock.ExitWriteLock(); }
                        w.Walk(t, id, r);
                    }
                }
                catch { }
                walkingRoot = null;
                if (w.Cancel || stopping) { lock (q) { walking = false; } State = Live == t ? "ready" : State; Fire(); return; }
                t.BuiltUtc = DateTime.UtcNow; t.BuildSeconds = sw.Elapsed.TotalSeconds;
                t.Lock.EnterWriteLock(); try { t.Trim(); } finally { t.Lock.ExitWriteLock(); }
                lock (q)
                {
                    Live = t; walking = false;
                    var all = new List<Ev>(replay); all.AddRange(pending); pending = all; replay.Clear();   // replay what happened during the walk, then the rest
                }
                LastRebuild = t.BuiltUtc; LastRebuildSeconds = t.BuildSeconds; State = "ready";
                wake.Set(); Fire();
                SaveNow();
            };
            if (sync) run(); else new Thread(run) { IsBackground = true, Name = "index walk" }.Start();
            return true;
        }

        // tests: wait until the walk and the queued changes are done
        public bool WaitIdle(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until)
            {
                bool idle; lock (q) idle = !walking && pending.Count == 0 && !busy;
                if (idle && State == "ready") return true;
                Thread.Sleep(20);
            }
            return false;
        }

        public void SaveNow()
        {
            var ix = Live; if (ix == null || IndexFile == null || walking && ix == target) return;
            if (ix == savedIx && ix.Version == savedVersion) return;
            ix.Lock.EnterReadLock();
            try { int v = ix.Version; ix.Save(IndexFile); savedIx = ix; savedVersion = v; }
            catch { }
            finally { ix.Lock.ExitReadLock(); }
        }
        public bool Dirty { get { var ix = Live; return ix != null && (ix != savedIx || ix.Version != savedVersion); } }

        public void Dispose()
        {
            stopping = true;
            var w = walker; if (w != null) w.Cancel = true;
            lock (watchers) { foreach (var fw in watchers) try { fw.EnableRaisingEvents = false; fw.Dispose(); } catch { } watchers.Clear(); byPath.Clear(); }
            wake.Set();
            if (changes != null) changes.Join(3000);
        }

        void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }

        // ================================================================ watchers
        void StartWatchers(List<string> roots) { foreach (var r in roots) WatchRoot(r); }
        static string RootDir(string r) { return r.Length == 2 && r[1] == ':' ? r + "\\" : r; }
        // local drives: one watcher for the drive's own files plus one per top-level folder. Network shares: one watcher for the
        // whole share if the server supports change notifications; if not, the share is only walked again now and then.
        void WatchRoot(string r)
        {
            var root = RootDir(r);
            if (RootKind(r) == "network")
            {
                bool ok = TryWatchNetwork != null ? TryWatchNetwork(r) && Watch(root, true) : Watch(root, true);
                lock (q) { if (ok) unwatched.Remove(r); else unwatched.Add(r); }
                return;
            }
            Watch(root, false);
            try { foreach (var d in Directory.GetDirectories(root)) TopLevel(d); } catch { }
        }
        void UnwatchRoot(string r)
        {
            var root = RootDir(r).TrimEnd('\\');
            lock (watchers)
                foreach (var p in byPath.Keys.ToList())
                {
                    var k = p.TrimEnd('\\');
                    if (string.Equals(k, root, StringComparison.OrdinalIgnoreCase) || k.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) Unwatch(p);
                }
            lock (q) unwatched.Remove(r);
        }
        void TopLevel(string dir)
        {
            try
            {
                var ex = ExcludesProvider(); if (ex.Has(dir)) return;
                var attrs = File.GetAttributes(dir);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return;
                Watch(dir, true);
            }
            catch { }
        }
        // v1.3: the watched folder + the event's relative name, joined without any path-length check (long paths are fine here)
        internal static string WatchPath(string folder, string name)
        {
            if (string.IsNullOrEmpty(name)) return folder;
            return folder.EndsWith("\\") ? folder + name : folder + "\\" + name;
        }
        bool Watch(string path, bool sub)
        {
            if (stopping) return false;
            lock (watchers) if (byPath.ContainsKey(path)) return true;
            try
            {
                var fw = new FileSystemWatcher(path) { IncludeSubdirectories = sub, InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes };
                var top = path;
                // v1.3: paths are joined by hand - RenamedEventArgs.OldFullPath runs the old 260-character path check and threw
                // PathTooLongException on the watcher's thread (which closed the app) when something with a long path was renamed.
                // Each handler also swallows anything else, so one odd event can never take the app down.
                fw.Created += (s, e) => { try { var p = WatchPath(top, e.Name); Enqueue(K.Path, p, null); if (!sub) TopLevelMaybe(p); } catch { } };
                fw.Changed += (s, e) => { try { Enqueue(K.Path, WatchPath(top, e.Name), null); } catch { } };
                fw.Deleted += (s, e) => { try { var p = WatchPath(top, e.Name); Enqueue(K.Path, p, null); if (!sub) Unwatch(p); } catch { } };
                fw.Renamed += (s, e) => { try { var o = WatchPath(top, e.OldName); var n = WatchPath(top, e.Name); Enqueue(K.Rename, o, n); if (!sub) { Unwatch(o); TopLevelMaybe(n); } } catch { } };
                fw.Error += (s, e) =>
                {
                    if (e.GetException() is InternalBufferOverflowException) { Interlocked.Increment(ref Overflows); Enqueue(K.Overflow, top, sub ? null : "shallow"); return; }
                    Unwatch(top); Enqueue(K.Path, top, null);   // the folder went away (or the drive did, or the share stopped answering)
                    var rn = top.TrimEnd('\\'); if (sub && RootKind(rn) == "network") lock (q) if (roots.Contains(rn)) unwatched.Add(rn);
                };
                fw.EnableRaisingEvents = true;
                lock (watchers) { watchers.Add(fw); byPath[path] = fw; }
                return true;
            }
            catch { return false; }
        }
        // a new top-level folder: watch it, then list it once more (whatever was made inside before its watcher started)
        void TopLevelMaybe(string p) { try { if (Directory.Exists(p)) { TopLevel(p); Enqueue(K.Overflow, p, null); } } catch { } }
        void Unwatch(string p)
        {
            lock (watchers)
            {
                FileSystemWatcher fw; if (!byPath.TryGetValue(p, out fw)) return;
                byPath.Remove(p); watchers.Remove(fw);
                try { fw.EnableRaisingEvents = false; fw.Dispose(); } catch { }
            }
        }

        // ---- drives coming and going (a USB stick plugged in or pulled out, a share added or removed, a drive switched on or off)
        // Compares what should be indexed (RootsProvider) with what is, and queues just the difference. Any thread.
        public void SyncRoots()
        {
            var want = RootsProvider();
            lock (q)
            {
                if (stopping) return;
                foreach (var r in want) if (!roots.Contains(r)) pending.Add(new Ev { Kind = K.AddRoot, A = r });
                foreach (var r in roots.ToList()) if (!want.Contains(r, StringComparer.OrdinalIgnoreCase)) pending.Add(new Ev { Kind = K.RemoveRoot, A = r });
                roots.Clear(); foreach (var r in want) roots.Add(r);
            }
            wake.Set();
        }
        // walk one root again on the side and swap it in when done (network shares, now and then)
        public void RefreshRoot(string root) { lock (q) pending.Add(new Ev { Kind = K.Refresh, A = root.TrimEnd('\\') }); wake.Set(); }

        // look at one path again soon (after the search bar moved it to the Recycle Bin)
        public void Touch(string path) { Enqueue(K.Path, path.TrimEnd('\\'), null); }
        // tests: what Windows does when a watcher's buffer overflows
        public void SimulateOverflow(string dir) { Enqueue(K.Overflow, dir.TrimEnd('\\'), null); }
        void Enqueue(K kind, string a, string b)
        {
            if (stopping || a == null) return;
            if (Ignored(a) && (b == null || Ignored(b))) return;
            lock (q) pending.Add(new Ev { Kind = kind, A = a, B = b });
            wake.Set();
        }
        bool Ignored(string p)
        {
            int k = p.LastIndexOf('\\'); if (k <= 0) return false;
            var dir = p.Substring(0, k);
            return (IgnoreDir != null && string.Equals(dir, IgnoreDir, StringComparison.OrdinalIgnoreCase)) || (IgnoreDir2 != null && string.Equals(dir, IgnoreDir2, StringComparison.OrdinalIgnoreCase));
        }
        // "Don't index these folders" changed: drop the folder now, or list it again
        public void Exclude(string path) { lock (q) pending.Add(new Ev { Kind = K.Exclude, A = path.TrimEnd('\\') }); wake.Set(); }
        public void Include(string path) { lock (q) pending.Add(new Ev { Kind = K.Include, A = path.TrimEnd('\\') }); wake.Set(); }

        // ================================================================ the change thread
        volatile bool busy;
        void ChangeLoop()
        {
            while (!stopping)
            {
                if (wake.WaitOne(400)) Thread.Sleep(150);   // let a burst of events arrive, then handle them together
                if (stopping) return;
                List<Ev> batch; FileIndex live; bool record;
                lock (q)
                {
                    if (pending.Count == 0) continue;
                    batch = pending; pending = new List<Ev>(); busy = true;
                    record = walking; live = Live;
                    if (record) replay.AddRange(batch);
                }
                try
                {
                    // while the first build runs, the live index IS the one being built: just keep the events for later
                    if (!(record && live == target)) Apply(live, batch);
                }
                catch { }
                finally { busy = false; }
                Fire();
            }
        }

        void Apply(FileIndex ix, List<Ev> batch)
        {
            if (ix == null) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ex = ExcludesProvider();
            foreach (var e in batch)
            {
                if (stopping) return;
                Interlocked.Increment(ref EventsHandled);
                try
                {
                    switch (e.Kind)
                    {
                        case K.Rename: Rename(ix, e.A, e.B, ex); seen.Remove(e.A); seen.Remove(e.B); break;
                        case K.Overflow:
                            if (RootKind(e.A.TrimEnd('\\')) == "network" && IsRootPath(ix, e.A)) RefreshNow(ix, e.A.TrimEnd('\\'));   // a whole share: walk it on the side
                            else if (e.B == "shallow") Shallow(ix, e.A, ex); else Rescan(ix, e.A, ex);
                            seen.Clear(); break;
                        case K.Exclude: ix.Lock.EnterWriteLock(); try { var id = ix.Find(e.A); if (id >= 0 && (ix.Flags[id] & FileIndex.FRoot) == 0) ix.Remove(id); } finally { ix.Lock.ExitWriteLock(); } break;
                        case K.Include: Sync(ix, e.A, ex, 0); break;
                        case K.AddRoot: AddRootNow(ix, e.A, e.B != "nowatch"); seen.Clear(); break;
                        case K.RemoveRoot: RemoveRootNow(ix, e.A); seen.Clear(); break;
                        case K.Refresh: RefreshNow(ix, e.A); seen.Clear(); break;
                        case K.CatchUp: { int sm; if (!int.TryParse(e.A, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out sm)) sm = Native.Minutes(DateTime.UtcNow); CatchUpNow(ix, sm); seen.Clear(); } break;
                        default: if (seen.Add(e.A)) Sync(ix, e.A, ex, 0); break;
                    }
                }
                catch { }
            }
            if (ix.Deleted > Math.Max(20000, ix.Count / 4)) { ix.Lock.EnterWriteLock(); try { ix.Compact(); } finally { ix.Lock.ExitWriteLock(); } }
        }

        static bool IsRootPath(FileIndex ix, string p) { ix.Lock.EnterReadLock(); try { return ix.RootNamed(p) >= 0; } finally { ix.Lock.ExitReadLock(); } }
        void AddRootNow(FileIndex ix, string root, bool watch)
        {
            lock (q) if (!roots.Contains(root)) return;   // gone again before its turn came
            int id;
            ix.Lock.EnterWriteLock();
            try { if (ix.RootNamed(root) >= 0) return; id = ix.AddRoot(root); }
            finally { ix.Lock.ExitWriteLock(); }
            if (watch) WatchRoot(root);
            var w = new Walker { Ex = ExcludesProvider(), SkipHidden = SkipHidden(), Threads = Math.Min(2, WalkerThreads), Paused = () => GamePaused && !stopping };
            walkingRoot = root; Fire();
            try { w.Walk(ix, id, RootDir(root).TrimEnd('\\')); } finally { walkingRoot = null; }
        }
        void RemoveRootNow(FileIndex ix, string root)
        {
            UnwatchRoot(root);
            ix.Lock.EnterWriteLock();
            try { int id = ix.RootNamed(root); if (id >= 0) ix.Remove(id); }
            finally { ix.Lock.ExitWriteLock(); }
        }
        // walk the root into a separate index, then swap its contents in at once (search never sees it half-listed)
        void RefreshNow(FileIndex ix, string root)
        {
            int id; ix.Lock.EnterReadLock(); try { id = ix.RootNamed(root); } finally { ix.Lock.ExitReadLock(); }
            if (id < 0) return;
            var side = new FileIndex(); int sid;
            side.Lock.EnterWriteLock(); try { sid = side.AddRoot(root); } finally { side.Lock.ExitWriteLock(); }
            new Walker { Ex = ExcludesProvider(), SkipHidden = SkipHidden(), Threads = Math.Min(4, WalkerThreads + 1), Paused = () => GamePaused && !stopping }.Walk(side, sid, RootDir(root).TrimEnd('\\'));
            if (stopping) return;
            ix.Lock.EnterWriteLock();
            try { id = ix.RootNamed(root); if (id >= 0) ix.Graft(id, side, sid); }
            finally { ix.Lock.ExitWriteLock(); }
            Interlocked.Increment(ref Refreshes);
        }
        public long Refreshes;

        // ================================================================ 1.6: catching up at start without a full walk
        // NTFS (and ReFS) set a folder's last-write time whenever an entry in it is created, deleted or renamed. So after index.bin is
        // loaded, every indexed folder's time is read once (GetFileAttributesEx - no listing) and compared with the time the index
        // has for it; only folders that differ - or that changed around the time index.bin was saved (minutes are all index.bin
        // keeps) - are listed again, and folders that are new in them walked. What this can't see: a file whose contents (size or
        // time) changed without anything being added, removed or renamed next to it - so a full walk still runs every FullWalkDays
        // days, and whenever the index doesn't hang together. FAT / exFAT drives (sticks, SD cards) don't keep folder times this way
        // and network shares can't be trusted to: those are walked on the side and swapped in, as before.
        public Func<bool> QuickCatchUp = () => true;
        public Func<int> FullWalkDays = () => 7;
        public Func<string, bool> FolderTimesReliable = FolderTimesReliableOn;
        public int CatchUpMaxChanged = 5000, CatchUpMaxPercent = 30;   // more changed folders than both: a full walk instead
        volatile bool catching; long catchChecked; long catchTotal;
        public DateTime? LastCatchUp; public double LastCatchUpSeconds; public int CatchUpFolders, CatchUpChanged, CatchUpWalked;
        public volatile string CatchUpNote;              // why the last start did a full walk instead (null = it caught up, or hasn't yet)
        public bool CatchingUp { get { return catching; } }
        // tests (and a later "catch up now"): compare folder times again, as if index.bin had been written at savedUtc
        public void QueueCatchUp(DateTime savedUtc) { lock (q) { if (stopping) return; catching = true; pending.Add(new Ev { Kind = K.CatchUp, A = Native.Minutes(savedUtc).ToString(System.Globalization.CultureInfo.InvariantCulture) }); } wake.Set(); }

        // null = catching up is fine; else why this start walks everything
        public static string FullWalkReason(FileIndex ix, DateTime nowUtc, bool quick, int days)
        {
            if (!quick) return "quick catch-up is off";
            if (ix == null) return "there's no index yet";
            var built = ix.BuiltUtc;
            if (built.Year < 2000 || built > nowUtc.AddDays(1)) return "index.bin has no date for its last full walk";
            if ((nowUtc - built).TotalDays >= Math.Max(1, days)) return "the regular full walk (every " + Math.Max(1, days) + " days)";
            string bad; ix.Lock.EnterReadLock(); try { bad = ix.Check(); } finally { ix.Lock.ExitReadLock(); }
            if (bad != null) return "the index didn't hang together (" + bad + ")";
            return null;
        }
        public static bool FolderTimesReliableOn(string root)
        {
            try
            {
                if (root.StartsWith(@"\\")) return false;
                var d = new DriveInfo(Path.GetPathRoot(RootDir(root)));
                if (d.DriveType == DriveType.Network) return false;
                var f = d.DriveFormat;
                return string.Equals(f, "NTFS", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "ReFS", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // runs on the change thread (the only writer then). savedMin: when index.bin was written (minutes since 1970, UTC).
        void CatchUpNow(FileIndex ix, int savedMin)
        {
            var sw = Stopwatch.StartNew(); catching = true; Interlocked.Exchange(ref catchChecked, 0);
            State = "refreshing"; Fire();
            bool full = false; int changedCount = 0, walkedCount = 0, folderCount = 0;
            try
            {
                var ex = ExcludesProvider(); bool skipHidden = SkipHidden();
                // 1. every folder with its path (parents come first, so a path is its parent's path + its name)
                var ids = new List<int>(); var paths = new List<string>(); var times = new List<int>(); var slow = new List<string>();
                ix.Lock.EnterReadLock();
                try
                {
                    var path = new string[ix.Count];
                    for (int i = 0; i < ix.Count; i++)
                    {
                        byte f = ix.Flags[i];
                        if ((f & FileIndex.FDeleted) != 0 || (f & FileIndex.FDir) == 0) continue;
                        int p = ix.Parent[i];
                        if (p < 0)
                        {
                            var rn = ix.Name(i); bool want; lock (q) want = roots.Contains(rn);
                            if (!want) continue;
                            if (!FolderTimesReliable(rn)) { slow.Add(rn); continue; }
                            path[i] = RootDir(rn).TrimEnd('\\');
                        }
                        else { if (path[p] == null) continue; path[i] = path[p] + "\\" + ix.Name(i); }
                        if ((f & FileIndex.FReparse) != 0) continue;   // links aren't followed: nothing under them to check
                        ids.Add(i); paths.Add(path[i]); times.Add(ix.MTime[i]);
                    }
                }
                finally { ix.Lock.ExitReadLock(); }
                folderCount = ids.Count; Interlocked.Exchange(ref catchTotal, folderCount);
                // 2. each folder's time, a few background-mode threads at once
                var state = new byte[ids.Count];   // 0 same, 1 changed, 2 gone / not a folder any more
                var attrs = new uint[ids.Count]; var mins = new int[ids.Count];
                int next = -1;
                ThreadStart look = () =>
                {
                    Native.BackgroundMode(true);
                    try
                    {
                        for (; ; )
                        {
                            int k = Interlocked.Increment(ref next); if (k >= ids.Count || stopping) return;
                            while (GamePaused && !stopping) Thread.Sleep(500);
                            uint a; long size; int min; var pth = paths[k];
                            bool ok = Native.Stat(pth.Length == 2 ? pth + "\\" : pth, out a, out size, out min);
                            if (!ok || (a & Native.AttrDirectory) == 0) state[k] = 2;
                            else if (min != times[k] || min >= savedMin - 1) { state[k] = 1; attrs[k] = a; mins[k] = min; }
                            Interlocked.Increment(ref catchChecked);
                        }
                    }
                    finally { Native.BackgroundMode(false); }
                };
                int nt = Math.Max(1, Math.Min(4, WalkerThreads)); var threads = new List<Thread>();
                for (int t = 0; t < nt; t++) { var th = new Thread(look) { IsBackground = true, Name = "catch-up", Priority = ThreadPriority.BelowNormal }; th.Start(); threads.Add(th); }
                foreach (var th in threads) th.Join();
                if (stopping) return;
                for (int k = 0; k < state.Length; k++) if (state[k] != 0) changedCount++;
                // 3. so much changed that a walk is simpler (and the index is fresh again for a week)
                if (changedCount > Math.Max(CatchUpMaxChanged, (long)folderCount * CatchUpMaxPercent / 100)) { CatchUpNote = "most folders had changed (" + changedCount.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) + ")"; full = true; return; }
                // 4. list the changed folders again (parents first); a folder that's gone is taken out with everything in it
                for (int k = 0; k < state.Length && !stopping; k++)
                {
                    if (state[k] == 0) continue;
                    if (state[k] == 2) { Sync(ix, paths[k], ex, 0); continue; }
                    walkedCount += ReList(ix, ids[k], paths[k], attrs[k], mins[k], ex, skipHidden);
                }
                foreach (var r in slow) { if (stopping) break; RefreshNow(ix, r); }
                CatchUpNote = null;
            }
            finally
            {
                catching = false;
                if (!stopping && !full)
                {
                    LastCatchUp = DateTime.UtcNow; LastCatchUpSeconds = sw.Elapsed.TotalSeconds;
                    CatchUpFolders = folderCount; CatchUpChanged = changedCount; CatchUpWalked = walkedCount;
                }
                if (!full) { State = "ready"; Fire(); }
                else if (!stopping) StartWalk(false);   // (here, not after: the "most folders" check returns from inside the try)
            }
            if (full) return;
            if (!stopping) SaveNow();
        }
        // makes one folder's entries agree with a fresh listing of it; new folders in it are walked. Returns how many were walked.
        int ReList(FileIndex ix, int id, string path, uint attrs, int minutes, Excludes ex, bool skipHidden)
        {
            var kids = new List<Walker.Kid>();
            if (!Walker.ListDir(path, skipHidden, kids)) return 0;   // can't be read now: left as it was ("C:" lists as C:\*)
            var walk = new List<KeyValuePair<int, string>>();
            ix.Lock.EnterWriteLock();
            try
            {
                if (!ix.IsLive(id) || !ix.IsDir(id)) return 0;
                var have = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int c = ix.FirstChild[id]; c >= 0; c = ix.NextSibling[c]) if (ix.IsLive(c)) have[ix.Name(c)] = c;
                foreach (var k in kids)
                {
                    string full = path + "\\" + k.Name;
                    bool dir = (k.Attr & Native.AttrDirectory) != 0, link = (k.Attr & Native.AttrReparse) != 0;
                    int cid; bool had = have.TryGetValue(k.Name, out cid);
                    if (had) have.Remove(k.Name);
                    if (ex.Count > 0 && ex.Has(full)) { if (had) ix.Remove(cid); continue; }
                    if (had)
                    {
                        if (ix.IsDir(cid) == dir && ((ix.Flags[cid] & FileIndex.FReparse) != 0) == link)
                        {
                            if (!string.Equals(ix.Name(cid), k.Name, StringComparison.Ordinal)) ix.Rename(cid, k.Name);   // only the case changed
                            ix.Update(cid, k.Attr, k.Size, k.Min);
                            continue;
                        }
                        ix.Remove(cid);   // a file became a folder (or a link), or the other way round
                    }
                    int nid = ix.Add(id, k.Name, k.Attr, k.Size, k.Min);
                    if (dir && !link) walk.Add(new KeyValuePair<int, string>(nid, full));
                }
                foreach (var kv in have) ix.Remove(kv.Value);
                ix.Update(id, attrs, 0, minutes);
            }
            finally { ix.Lock.ExitWriteLock(); }
            foreach (var w in walk)
            {
                if (stopping) break;
                new Walker { Ex = ex, SkipHidden = skipHidden, Threads = 1, Paused = () => GamePaused && !stopping }.Walk(ix, w.Key, w.Value);
            }
            return walk.Count;
        }

        static string ParentOf(string p) { int k = p.TrimEnd('\\').LastIndexOf('\\'); return k <= 0 ? null : p.Substring(0, k); }
        static string NameOf(string p) { var t = p.TrimEnd('\\'); int k = t.LastIndexOf('\\'); return k < 0 ? t : t.Substring(k + 1); }

        // makes the index agree with the disk for one path (adds / updates / removes; a new folder is listed fully)
        public void Sync(FileIndex ix, string path, Excludes ex, int depth)
        {
            path = path.TrimEnd('\\');
            if (depth > 64 || ex.Covers(path)) return;
            string rest; ix.Lock.EnterReadLock(); int root; try { root = ix.RootOf(path, out rest); } finally { ix.Lock.ExitReadLock(); }
            if (root < 0) return;
            uint a; long size; int min;
            bool exists = Native.Stat(path, out a, out size, out min);
            if (exists && SkipHidden() && (a & (Native.AttrHidden | Native.AttrSystem)) != 0 && rest.Length > 0) exists = false;
            bool isDir = exists && (a & Native.AttrDirectory) != 0, walk = false; int newId = -1;
            ix.Lock.EnterWriteLock();
            try
            {
                int id = ix.Find(path);
                if (!exists) { if (id >= 0 && (ix.Flags[id] & FileIndex.FRoot) == 0) ix.Remove(id); return; }
                if (id >= 0)
                {
                    if (ix.IsDir(id) == isDir) { ix.Update(id, a, size, min); return; }
                    if ((ix.Flags[id] & FileIndex.FRoot) != 0) return;
                    ix.Remove(id);
                }
                var parent = ParentOf(path); if (parent == null) return;
                int pid = ix.Find(parent);
                if (pid < 0)
                {
                    ix.Lock.ExitWriteLock();
                    try { Sync(ix, parent, ex, depth + 1); } finally { ix.Lock.EnterWriteLock(); }
                    if (ix.Find(path) >= 0) return;   // the parent's walk found it
                    pid = ix.Find(parent); if (pid < 0) return;
                }
                newId = ix.Add(pid, NameOf(path), a, size, min);
                walk = isDir && (a & Native.AttrReparse) == 0;
            }
            finally { ix.Lock.ExitWriteLock(); }
            if (walk) new Walker { Ex = ex, SkipHidden = SkipHidden(), Threads = 1, Paused = () => GamePaused && !stopping }.Walk(ix, newId, path);
        }

        void Rename(FileIndex ix, string from, string to, Excludes ex)
        {
            bool done = false;
            if (string.Equals(ParentOf(from), ParentOf(to), StringComparison.OrdinalIgnoreCase) && !ex.Covers(to))
            {
                ix.Lock.EnterWriteLock();
                try
                {
                    int id = ix.Find(from), nid = ix.Find(to);
                    if (id >= 0 && nid < 0 && (ix.Flags[id] & FileIndex.FRoot) == 0) { ix.Rename(id, NameOf(to)); done = true; }   // a renamed folder keeps everything in it
                }
                finally { ix.Lock.ExitWriteLock(); }
            }
            if (!done) Sync(ix, from, ex, 0);
            Sync(ix, to, ex, 0);
        }

        // Windows' change buffer overflowed for this watcher: list its folder again
        void Rescan(FileIndex ix, string dir, Excludes ex)
        {
            dir = dir.TrimEnd('\\'); int id;
            ix.Lock.EnterWriteLock();
            try { id = ix.Find(dir); if (id >= 0) ix.RemoveChildren(id); }
            finally { ix.Lock.ExitWriteLock(); }
            if (id < 0) { Sync(ix, dir, ex, 0); return; }
            if (!Directory.Exists(dir)) { Sync(ix, dir, ex, 0); return; }
            new Walker { Ex = ex, SkipHidden = SkipHidden(), Threads = 1, Paused = () => GamePaused && !stopping }.Walk(ix, id, dir);
        }
        // the drive's own watcher (files right in C:\) overflowed: check just those entries, not the whole drive
        void Shallow(FileIndex ix, string dir, Excludes ex)
        {
            dir = dir.TrimEnd('\\'); var names = new List<string>();
            ix.Lock.EnterReadLock();
            try { int id = ix.Find(dir); if (id >= 0) for (int c = ix.FirstChild[id]; c >= 0; c = ix.NextSibling[c]) if (ix.IsLive(c)) names.Add(ix.Name(c)); }
            finally { ix.Lock.ExitReadLock(); }
            try { foreach (var p in Directory.GetFileSystemEntries(dir.Length == 2 ? dir + "\\" : dir)) names.Add(NameOf(p)); } catch { }
            foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase)) Sync(ix, dir + "\\" + n, ex, 0);
        }
    }
}
