// Hallow Find - instant search for Windows 11: files on every drive as you type, apps, sums and units, the web, Windows settings
// and Hallow commands, from one search bar (Alt+Space). Part of the Hallow family: single instance in the tray (or in Hallow
// Hub's one Hallow icon), the family pipe, status.json, theme.json light / dark + accent, crash reports on this PC, updates from
// GitHub that ask first. Runs as you - no admin, no driver, no service; the index never leaves this PC.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("Hallow Find")]
[assembly: AssemblyProduct("Hallow Find")]
[assembly: AssemblyCompany("Hallow")]
[assembly: AssemblyDescription("Instant search: files on every drive, apps, sums, the web, settings")]
[assembly: AssemblyVersion("1.7.0.0")]
[assembly: AssemblyFileVersion("1.7.0.0")]

namespace HallowFind
{
    public static class Program
    {
        public const string Version = "1.7";
        [STAThread]
        public static int Main(string[] args)
        {
            int ci = Array.IndexOf(args, "--cmd");
            if (ci >= 0) return Family.RunCmd(ci + 1 < args.Length ? string.Join(" ", args.Skip(ci + 1)) : "");
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }   // per-monitor v2: real pixels everywhere
            int ti = Array.IndexOf(args, "--time-walk");
            if (ti >= 0 && ti + 2 < args.Length) return DevTools.TimeWalk(args[ti + 1], args[ti + 2]);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Crash.Write(e.ExceptionObject as Exception, "app"); Environment.Exit(1); };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Crash.Write(e.Exception, "background task"); e.SetObserved(); };
            int si = Array.IndexOf(args, "--snap");
            if (si >= 0 && si + 1 < args.Length)
            {
                Snap.On = true; FindSettings.Frozen = true;
                var sa = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Snaps.All(sa, args[si + 1]); return 0;
            }
            var startS = FindSettings.Load();
            Accent.Hex = Accent.Pick(startS.UseHallowAccent);
            Look.IsLight = Look.Resolve(startS.Look, Accent.FilePath);
            var leaf = Paths.TestMode ? ".Test" + (Paths.TestDir.ToLowerInvariant().GetHashCode() & 0x7FFFFFFF) : "";
            bool created;
            var mutex = new Mutex(true, @"Local\HallowFind" + leaf, out created);
            var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HallowFindShow" + leaf);
            string inFolder, inText; bool scoped = ParseIn(args, out inFolder, out inText);
            if (!created)
            {
                // already running: hand the folder over the pipe (the reply is only ok / error)
                if (scoped && Family.Send("Find", "open-in " + inFolder + (string.IsNullOrEmpty(inText) ? "" : "\t" + inText), 5000) != null) return 0;
                showEvent.Set(); return 0;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; LoadTheme(app);
            app.DispatcherUnhandledException += (s, e) => { Crash.Write(e.Exception, "window"); e.Handled = true; Environment.Exit(1); };
            var c = new Controller(false);
            c.Start(args.Contains("--tray") || Paths.TestMode || scoped);
            if (scoped) app.Dispatcher.BeginInvoke(new Action(() => c.OpenIn(inFolder, inText)), DispatcherPriority.ApplicationIdle);
            new Thread(() => { while (showEvent.WaitOne()) app.Dispatcher.BeginInvoke(new Action(() => c.ShowSearch())); }) { IsBackground = true }.Start();
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }
        // HallowFind.exe --in "<folder>" [text ...]: the folder, and anything after it (other than --switches) as the search text
        public static bool ParseIn(string[] args, out string folder, out string text)
        {
            folder = text = null;
            int i = Array.FindIndex(args, a => string.Equals(a, "--in", StringComparison.OrdinalIgnoreCase));
            if (i < 0 || i + 1 >= args.Length || args[i + 1].StartsWith("--")) return false;
            folder = args[i + 1].Trim().Trim('"');
            var rest = args.Skip(i + 2).Where(a => !a.StartsWith("--")).ToList();
            text = rest.Count == 0 ? null : string.Join(" ", rest);
            return folder.Length > 0;
        }
        public static void LoadTheme(Application app)
        {
            string xaml; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowFind.Theme.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            xaml = xaml.Replace(";assembly=HallowFind\"", ";assembly=" + Assembly.GetExecutingAssembly().GetName().Name + "\"");   // the tests' exe has its own name
            using (var m = new MemoryStream(Encoding.UTF8.GetBytes(Accent.Themed(xaml))))
            {
                var d = (ResourceDictionary)XamlReader.Load(m);
                app.Resources.MergedDictionaries.Clear(); app.Resources.MergedDictionaries.Add(d);
            }
        }
        static ImageSource icon;
        public static ImageSource AppIcon()
        {
            if (icon != null) return icon;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowFind.hallow.ico"))
            {
                if (s == null) return null;
                var d = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                icon = d.Frames.OrderByDescending(f => f.PixelWidth).First(); icon.Freeze(); return icon;
            }
        }
    }

    public class Controller
    {
        public readonly FindSettings S;
        public readonly bool SnapMode;
        public readonly IndexService Index = new IndexService();
        public readonly Searcher Searcher = new Searcher();
        public readonly AppCatalog Apps;
        public readonly HallowCommands Hallow;
        public readonly ILauncher Launcher;
        public readonly GameWatcher Games;
        readonly bool fake;
        HotkeyHost hotkeys; WF.NotifyIcon tray; WF.ContextMenuStrip trayMenu;
        readonly Notice notice = new Notice();
        SearchPopup popup; MainWindow main;
        bool exiting, hostedByHub, checkingHost; string lastStatus;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        public Func<DateTime> Now = () => DateTime.Now;
        DispatcherTimer statusSoon, viewSoon;

        public Controller(bool snap) : this(snap, null, null, null, null) { }
        // tests hand in their own launcher / family link / processes / apps; test mode and --snap use recording / made-up ones
        public Controller(bool snap, ILauncher launcher, IFamilyLink link, IProcessSource procs, AppCatalog apps)
        {
            SnapMode = snap;
            S = snap ? new FindSettings() : FindSettings.Load(); S.Fix();
            fake = snap || Paths.TestMode;
            Launcher = launcher ?? (fake ? (ILauncher)new RecordingLauncher() : new RealLauncher());
            Hallow = new HallowCommands(link ?? (fake ? (IFamilyLink)FakeFamilyLink.Sample() : new RealFamilyLink()));
            Apps = apps ?? (fake ? SampleApps() : new AppCatalog());
            Games = new GameWatcher(procs ?? (fake ? (IProcessSource)new FakeProcesses() : new RealProcesses()));
            if (!fake) Games.FindRoots();
            Searcher.S = S; Searcher.Apps = Apps; Searcher.Hallow = Hallow; Searcher.Index = () => Index.Live; Searcher.Now = () => Now();
            Drives = snap ? FakeDrives.Sample() : Paths.TestMode ? new FakeDrives() : (IDriveSource)new RealDrives();
            try { driveList = Drives.List(); } catch { }
            Index.RootsProvider = Roots; Index.ExcludesProvider = BuildExcludes; Index.SkipHidden = () => S.SkipHidden; Index.RootKind = RootKind;
            Index.QuickCatchUp = () => S.QuickCatchUp; Index.FullWalkDays = () => S.FullWalkDays;   // 1.6
            Index.IndexFile = snap ? null : Paths.IndexFile; Index.IgnoreDir = Paths.IndexDir; Index.IgnoreDir2 = Paths.Dir;
            // 1.2: recent files / frequent folders / pins, and search inside files
            History = new History(snap ? null : History.DefaultFile); if (!snap) History.Load();
            Searcher.History = History; Searcher.Content = Content; Searcher.RecentRoots = RecentRoots;
            Content.File = snap ? null : Path.Combine(Paths.IndexDir, "content.bin");
            Content.Folders = () => S.ContentOn ? S.ContentFolders.Where(f => !Paths.TestMode || Paths.UnderTestDir(f)).ToList() : new List<string>();
            Content.MaxBytes = () => S.ContentMaxKb * 1024L;
            Content.Paused = () => contentGamePaused;
            Content.Excluded = p => S.Excludes.Any(x => p.StartsWith(x.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || string.Equals(p.TrimEnd('\\'), x.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            Content.Changed = () => { if (!SnapMode) ui.BeginInvoke(new Action(() => { WriteStatus(false); if (main != null && main.IsVisible) main.RefreshValues(); })); };
        }
        public readonly History History;
        public readonly ContentIndexer Content = new ContentIndexer();
        volatile bool contentGamePaused;
        // "Recent files" is topped up with the newest files here (from the index; test mode: folders of those names in the test folder)
        public List<string> RecentRoots()
        {
            if (Paths.TestMode) return new[] { "Desktop", "Documents", "Downloads" }.Select(n => Path.Combine(Paths.TestRoot, n)).ToList();
            var me = Me();
            return new[] { Path.Combine(me, "Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(me, "Downloads") }.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        // ---- 1.2 settings actions
        public void SetContentOn(bool on)
        {
            S.ContentOn = on; S.Save();
            if (on) Content.Refresh(); else Content.Clear();   // off deletes content.bin
            WriteStatus(false);
        }
        public string AddContentFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "No folder.";
            path = path.Trim().TrimEnd('\\');
            if (Paths.TestMode && !Paths.UnderTestDir(path)) return "Test mode: only folders inside the test folder.";
            if (path.Length <= 3) return "Pick a folder, not a whole drive - search inside files reads every text file in it.";
            if (!Directory.Exists(path)) return "That folder isn't there.";
            if (!S.ContentFolders.Contains(path, StringComparer.OrdinalIgnoreCase)) { S.ContentFolders.Add(path); S.Save(); }
            if (S.ContentOn) Content.Refresh();
            WriteStatus(false); return null;
        }
        public void RemoveContentFolder(string path)
        {
            S.ContentFolders.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)); S.Save();
            if (S.ContentOn) Content.Refresh();
            WriteStatus(false);
        }
        public void SetContentMax(int kb) { S.ContentMaxKb = kb; S.Fix(); S.Save(); if (S.ContentOn) Content.Refresh(); }
        public string ContentStatus()
        {
            if (!S.ContentOn) return "Off.";
            if (S.ContentFolders.Count == 0) return "On - add a folder below.";
            var ix = Content.Live; var st = Content.State;
            if (st == "paused") return "Paused while a game or full-screen app runs - " + N(Content.Scanned) + " files looked at so far.";
            if (Content.Running && ix == null) return "Reading your text files for the first time - " + N(Content.Scanned) + " looked at so far (search works when it's done).";
            if (ix == null) return "Not built yet.";
            return N(ix.TextFiles) + " text files, " + N(ix.WordCount) + " different words" + (Content.Running ? " - checking for changes (" + N(Content.Scanned) + " looked at)" : " - updated " + ix.BuiltUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)) + ".";
        }
        public string TogglePin(Result r)
        {
            var on = History.Toggle(r, Native.Minutes(Now().ToUniversalTime()));
            if (on == null) return History.Pins.Count >= History.MaxPins ? "You have " + History.MaxPins + " pins already - unpin one first." : "That can't be pinned.";
            WriteStatus(false);
            return on.Value ? "Pinned to the top" : "Unpinned";
        }

        // ---- 1.4: saved searches (named, pinned, deleted after asking) and recent searches (local history.json, never over the pipe)
        public string SaveSearch(string name, string query, string scope)
        {
            var err = History.SaveSearch(name, query, scope, Native.Minutes(Now().ToUniversalTime()));
            if (err == null) { WriteStatus(false); ViewsSoon(); RefreshMainSoon(); }
            return err;
        }
        public string DeleteSaved(string name)
        {
            if (!History.DeleteSaved(name)) return null;
            WriteStatus(false); RefreshMainSoon(); return "Deleted \"" + name + "\"";
        }
        public string PinSaved(string name)
        {
            var on = History.TogglePinSaved(name); if (on == null) return null;
            RefreshMainSoon(); return on.Value ? "Pinned to the top of saved searches" : "Unpinned";
        }
        public void NoteSearch(string text, string scope)
        {
            if (!S.RememberSearches) return;
            History.NoteSearch(text, scope, Native.Minutes(Now().ToUniversalTime())); History.Save();
        }
        // the settings window's Saved searches page: runs one in the search bar
        public void RunSaved(SavedSearch s)
        {
            if (s == null) return;
            History.UsedSaved(s.Name, Native.Minutes(Now().ToUniversalTime()));
            if (!ShowsWindows || exiting) return;
            if (popup == null) popup = MakePopup();
            if (!popup.Showing) popup.ShowCentered();
            popup.RunSearch(Searcher_SavedResult(s));
        }
        static Result Searcher_SavedResult(SavedSearch s) { var r = Searcher.SavedResult(s, null); r.SavedName = null; return r; }   // already counted as used
        void RefreshMainSoon() { if (main != null && main.IsVisible && main.Page == "saved") ui.BeginInvoke(new Action(() => { if (main != null) main.Refresh(); })); }

        // made-up apps for test mode and --snap (never the real Start menu)
        public static AppCatalog SampleApps()
        {
            var a = new AppCatalog();
            Func<string, string, string, AppEntry> app = (name, kind, fa) => new AppEntry { Name = name, Kind = kind, Fa = fa, Id = "app:" + name.ToLowerInvariant(),
                Launch = kind == "Store app" ? "shell:AppsFolder\\Sample." + name.Replace(" ", "") + "_8wekyb3d8bbwe!App" : @"C:\Program Files\Sample\" + name.Replace(" ", "") + ".exe",
                Folder = kind == "Store app" ? null : @"C:\Program Files\Sample\" + name.Replace(" ", "") + ".exe" };
            a.Items = new List<AppEntry> {
                app("Notepad", "App", "rocket"), app("Calculator", "Store app", "windows"), app("Photos", "Store app", "windows"), app("Visual Studio Code", "App", "rocket"),
                app("Backup Helper", "App", "rocket"), app("Paint", "Store app", "windows"), app("Terminal", "Store app", "windows"), app("Sound Recorder", "Store app", "windows"),
                app("Steam", "App", "rocket"), app("Firefox", "App", "rocket"), app("File Explorer", "App", "rocket"), app("Snipping Tool", "Store app", "windows") };
            a.Loaded = DateTime.UtcNow;
            return a;
        }

        // ================================================================ what gets indexed
        // fixed drives (unless switched off) + removable drives you switched on, while plugged in + network shares you added, while
        // they answer. Test mode: only folders inside the test folder (the fake drive list's "drives" are test folders too).
        public readonly IDriveSource Drives;
        volatile List<DriveDesc> driveList = new List<DriveDesc>();
        readonly HashSet<string> netUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Roots()
        {
            var r = new List<string>();
            if (SnapMode) { r.Add("C:"); return r; }
            if (Paths.TestMode)
            {
                r.AddRange(S.TestRoots.Where(Paths.UnderTestDir).Select(p => Path.GetFullPath(p).TrimEnd('\\')));
                if (r.Count == 0) { try { Directory.CreateDirectory(Paths.TestRoot); } catch { } r.Add(Paths.TestRoot); }
            }
            foreach (var d in driveList)
            {
                if (!d.Ready || (Paths.TestMode && !Paths.UnderTestDir(d.Root))) continue;
                if (d.Kind == "fixed" && !Paths.TestMode && !S.SkipDrives.Contains(d.Root, StringComparer.OrdinalIgnoreCase)) r.Add(d.Root);
                else if (d.Kind == "removable" && S.Removable.Any(k => string.Equals(k.Id, d.Id, StringComparison.OrdinalIgnoreCase))) r.Add(d.Root);
            }
            lock (netUp)
                foreach (var n in S.NetworkShares)
                    if (netUp.Contains(n) && (!Paths.TestMode || Paths.UnderTestDir(n)) && !r.Contains(n, StringComparer.OrdinalIgnoreCase)) r.Add(n);
            return r;
        }
        public string RootKind(string root)
        {
            if (root.StartsWith(@"\\") || S.NetworkShares.Contains(root, StringComparer.OrdinalIgnoreCase)) return "network";
            var d = driveList.FirstOrDefault(x => string.Equals(x.Root, root, StringComparison.OrdinalIgnoreCase));
            return d != null && d.Kind == "removable" ? "removable" : "fixed";
        }
        public List<KeyValuePair<string, string>> DriveChoices()
        {
            var l = new List<KeyValuePair<string, string>>();
            if (Paths.TestMode) { foreach (var r in Roots().Where(x => RootKind(x) == "fixed")) l.Add(new KeyValuePair<string, string>(r, "Test folder")); return l; }
            foreach (var d in driveList) if (d.Kind == "fixed" && d.Ready) l.Add(new KeyValuePair<string, string>(d.Root, d.Describe()));
            return l;
        }
        // removable drives for Settings: the ones plugged in now, then the ones you switched on that aren't (id, text, on, present)
        public List<Tuple<string, string, bool, bool>> RemovableChoices()
        {
            var l = new List<Tuple<string, string, bool, bool>>();
            foreach (var d in driveList.Where(x => x.Kind == "removable" && x.Ready))
                l.Add(Tuple.Create(d.Id, d.Describe(), S.Removable.Any(k => string.Equals(k.Id, d.Id, StringComparison.OrdinalIgnoreCase)), true));
            foreach (var k in S.Removable)
                if (!l.Any(t => string.Equals(t.Item1, k.Id, StringComparison.OrdinalIgnoreCase))) l.Add(Tuple.Create(k.Id, (string.IsNullOrWhiteSpace(k.Label) ? "USB drive" : k.Label) + "   (not plugged in)", true, false));
            return l;
        }
        public void SetRemovable(string id, bool on)
        {
            S.Removable.RemoveAll(k => string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase));
            if (on)
            {
                var d = driveList.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                S.Removable.Add(new KnownDrive { Id = id, Label = d == null ? null : (string.IsNullOrWhiteSpace(d.Label) ? "USB drive" : d.Label) });
            }
            S.Save(); Index.SyncRoots(); WriteStatus(false);
        }
        // a network share: \\server\share or a mapped network letter (Z:). Test mode: a folder inside the test folder stands in.
        public string AddNetworkShare(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "Type a network folder such as \\\\server\\share.";
            path = path.Trim().TrimEnd('\\');
            if (Paths.TestMode) { if (!Paths.UnderTestDir(path)) return "Test mode: only folders inside the test folder."; }
            else
            {
                bool unc = path.StartsWith(@"\\") && path.Substring(2).Contains('\\');
                bool mapped = path.Length == 2 && path[1] == ':' && driveList.Any(d => d.Kind == "network" && string.Equals(d.Root, path, StringComparison.OrdinalIgnoreCase));
                if (!unc && !mapped) return "That isn't a network folder - use \\\\server\\share or a mapped network drive letter.";
            }
            if (!S.NetworkShares.Contains(path, StringComparer.OrdinalIgnoreCase)) { S.NetworkShares.Add(path); S.Save(); }
            CheckDrives(true);
            return null;
        }
        public void RemoveNetworkShare(string path)
        {
            S.NetworkShares.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)); S.Save();
            lock (netUp) netUp.Remove(path);
            Index.SyncRoots(); WriteStatus(false);
        }
        // looks at the drives again and indexes / drops what changed. checkNet: also ask each network share whether it answers
        // (slow when a server is down - background threads only, except in tests)
        public void CheckDrives(bool checkNet)
        {
            try { driveList = Drives.List(); } catch { }
            if (checkNet)
                foreach (var n in S.NetworkShares.ToList())
                {
                    bool up = Drives.Reachable(n);
                    lock (netUp) { if (up) netUp.Add(n); else netUp.Remove(n); }
                }
            Index.SyncRoots();
        }
        public void RefreshNetworkNow() { foreach (var r in Index.CurrentRoots) if (RootKind(r) == "network") Index.RefreshRoot(r); }
        System.Threading.Timer drivePoll; int polling; DateTime lastNetCheck = DateTime.MinValue, lastNetRefresh = DateTime.UtcNow;
        void StartDrivePoll()
        {
            drivePoll = new System.Threading.Timer(_ =>
            {
                if (exiting || Interlocked.Exchange(ref polling, 1) == 1) return;
                try
                {
                    bool net = (DateTime.UtcNow - lastNetCheck).TotalSeconds > 60 && S.NetworkShares.Count > 0;
                    if (net) lastNetCheck = DateTime.UtcNow;
                    var before = string.Join("|", Index.CurrentRoots.OrderBy(x => x));
                    CheckDrives(net);
                    if ((DateTime.UtcNow - lastNetRefresh).TotalMinutes >= S.NetworkRefreshMinutes) { lastNetRefresh = DateTime.UtcNow; RefreshNetworkNow(); }
                    if (before != string.Join("|", Index.CurrentRoots.OrderBy(x => x))) ui.BeginInvoke(new Action(() => { ViewsSoon(); WriteStatus(false); if (main != null && main.IsVisible) main.Refresh(); }));
                }
                catch { }
                finally { Interlocked.Exchange(ref polling, 0); }
            }, null, 4000, 4000);
        }
        public string ProfilesRootText { get { return SnapMode || Paths.TestMode ? @"C:\Users" : ProfilesRoot(); } }
        static string Me() { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
        static string ProfilesRoot() { try { return Path.GetDirectoryName(Me().TrimEnd('\\')); } catch { return null; } }
        public Excludes BuildExcludes()
        {
            var user = S.Excludes.Where(p => !Paths.TestMode || Paths.UnderTestDir(p));
            return Excludes.Build(Roots(), user, Paths.TestMode ? null : Paths.IndexDir, ProfilesRoot(), Me());   // test mode: the index sits next to the test files
        }
        public string AddExclude(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "No folder.";
            path = path.Trim().TrimEnd('\\');
            if (Paths.TestMode && !Paths.UnderTestDir(path)) return "Test mode: only folders inside the test folder.";
            if (path.Length <= 2) return "A whole drive is left out under Drives, not here.";
            if (!S.Excludes.Contains(path, StringComparer.OrdinalIgnoreCase)) { S.Excludes.Add(path); S.Save(); }
            Index.Exclude(path); WriteStatus(false);
            return null;
        }
        public void RemoveExclude(string path)
        {
            S.Excludes.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)); S.Save();
            Index.Include(path); WriteStatus(false);
        }
        public void SetDrive(string root, bool on)
        {
            S.SkipDrives.RemoveAll(d => string.Equals(d, root, StringComparison.OrdinalIgnoreCase));
            if (!on) S.SkipDrives.Add(root);
            S.Save(); Index.SyncRoots(); WriteStatus(false);   // just that drive is walked or dropped
        }
        public bool Rebuild() { var ok = Index.Rebuild(); WriteStatus(false); return ok; }

        // ================================================================ start
        public void Start(bool hidden)
        {
            if (Paths.TestMode) Notice.Log = msg => { try { File.AppendAllText(Path.Combine(Paths.Dir, "notice.log"), DateTime.Now.ToString("HH:mm:ss") + " " + msg + Environment.NewLine); } catch { } };
            Index.Changed += () => ui.BeginInvoke(new Action(() => { ViewsSoon(); WriteStatus(false); }));
            Index.Start(S.RefreshAtStart, true);
            if (!fake) Apps.LoadAsync(() => ui.BeginInvoke(new Action(() => WriteStatus(false))));
            if (!Paths.TestMode) { SetupTray(); StartDrivePoll(); }
            hotkeys = new HotkeyHost(); hotkeys.Pressed += () => ui.BeginInvoke(new Action(ShowSearch)); ApplyHotkey();
            Family.Serve("Find", Command);
            var games = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; games.Tick += (s, e) => CheckGame(); games.Start();
            var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; look.Tick += (s, e) => ApplyLook(false); look.Start();
            var save = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) }; save.Tick += (s, e) => { if (Index.Dirty) new Thread(Index.SaveNow) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start(); }; save.Start();
            var apps = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) }; apps.Tick += (s, e) => { if (!fake) Apps.LoadAsync(null); if (S.ContentOn) Content.Refresh(); }; apps.Start();
            // 1.2: the inside-files index - the saved one at once, then a check for changes a little after the start (not in the rush)
            new Thread(() => { Content.LoadSaved(); ui.BeginInvoke(new Action(() => { WriteStatus(false); if (S.ContentOn && !Paths.TestMode) { var t0 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) }; t0.Tick += (s, e) => { t0.Stop(); if (!exiting) Content.Refresh(); }; t0.Start(); } })); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
            if (!Paths.TestMode) { var host = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; host.Tick += (s, e) => CheckTrayHost(); host.Start(); CheckTrayHost(); }
            WriteStatus(true);
            DateTime lastCheck;
            if (!Paths.TestMode && (!DateTime.TryParse(S.LastUpdateCheck, out lastCheck) || (DateTime.Now - lastCheck).TotalHours > 20)) CheckForUpdate(false);
            if (ShowsWindows) ui.BeginInvoke(new Action(() => { if (popup == null && !exiting) popup = MakePopup(); }), DispatcherPriority.ApplicationIdle);   // ready before the first key press
            if (!hidden) ShowSearch();
            else if (!Paths.TestMode && !S.TrayHintShown) { S.TrayHintShown = true; S.Save(); Balloon("Hallow Find", "Running - press " + (string.IsNullOrEmpty(HotkeyActive) ? "the tray icon" : HotkeyActive) + " to search. The first index of your drives runs in the background."); }
            ShowCrashNotice();
        }

        // pause the walk while a game (or anything full screen) runs
        public void CheckGame()
        {
            bool want = false;
            if (S.PauseForGames && (Index.Walking || Content.Running))
            {
                Games.Poll();
                want = Games.Current != null || (!fake && GameWatcher.FullscreenOn);
            }
            contentGamePaused = want && Content.Running;   // 1.2: search inside files waits too
            want = want && Index.Walking;
            if (want != Index.GamePaused) { Index.GamePaused = want; ViewsSoon(); WriteStatus(false); }
        }

        // ================================================================ status words
        public string[] StatusLine() { return StatusLine(false); }
        public string[] StatusLine(bool brief)
        {
            var ix = Index.Live; var st = Index.State;
            if (st == "starting" || st == "loading") return new[] { "spinner", "Loading the index..." };
            string root = Index.WalkingRoot; string where = root == null ? "your drives" : root.Length == 2 ? root : root.StartsWith(@"\\") || RootKind(root) == "network" ? "a network folder" : "the test folder";
            if (Index.Walking && Index.GamePaused) return new[] { "pause", brief ? "Indexing paused (game) - " + N(Index.Scanned) + " so far" : "Indexing paused while a game runs - " + N(Index.Scanned) + " found so far" };
            if (st == "building") return new[] { "spinner", brief ? "Indexing " + where + " - " + N(Index.Scanned) + " so far" : "Indexing " + where + " - " + N(Index.Scanned) + " found so far (search works meanwhile)" };
            if (st == "refreshing")
            {
                var p = Index.Progress; var pct = p >= 0 ? " (" + p + "%)" : "";
                return new[] { "spinner", brief ? N(ix == null ? 0 : ix.LiveCount) + " indexed - checking " + where + pct : N(ix == null ? 0 : ix.LiveCount) + " indexed - checking " + where + " for changes made while closed" + pct };
            }
            if (ix == null) return new[] { "hard-drive", "No index yet" };
            return new[] { "hard-drive", brief ? N(ix.LiveCount) + " indexed" : N(ix.LiveCount) + " files and folders - up to date, watching for changes" };
        }
        static string N(long n) { return n.ToString("#,0", CultureInfo.InvariantCulture); }
        public string IndexDetails()
        {
            var ix = Index.Live; var sb = new StringBuilder();
            if (Index.LastRebuild.HasValue && Index.LastRebuild.Value.Year > 2000)
                sb.Append("Last full walk " + Index.LastRebuild.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " (took " + Secs(Index.LastRebuildSeconds) + ").  ");
            sb.Append(CatchUpText());
            if (ix != null) sb.Append("About " + (ix.MemoryBytes / (1024 * 1024)) + " MB of memory");
            long size = 0; try { if (Index.IndexFile != null && File.Exists(Index.IndexFile)) size = new FileInfo(Index.IndexFile).Length; } catch { }
            if (size > 0) sb.Append("; index.bin " + Searcher.Size(size));
            sb.Append(".  Watching " + Index.WatcherCount + " folders for changes.");
            return sb.ToString();
        }
        // 1.6: how this start caught up ("" before it has)
        public string CatchUpText()
        {
            if (Index.CatchingUp) return "";
            if (Index.LastCatchUp.HasValue)
                return "Caught up at start in " + (Index.LastCatchUpSeconds < 10 ? Index.LastCatchUpSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s" : Secs(Index.LastCatchUpSeconds)) + ": " +
                    (Index.CatchUpChanged == 0 ? "no folder had changed" : N(Index.CatchUpChanged) + (Index.CatchUpChanged == 1 ? " folder" : " folders") + " had changed") + " (of " + N(Index.CatchUpFolders) + ").  ";
            if (Index.CatchUpNote != null) return "This start walked everything: " + Index.CatchUpNote + ".  ";
            return "";
        }
        static string Secs(double s) { return s < 90 ? Math.Round(s) + " s" : (int)(s / 60) + " min " + (int)(s % 60) + " s"; }

        // ================================================================ hotkey
        public string HotkeyActive { get { return hotkeys == null ? (Paths.TestMode ? "" : Hotkeys.Default) : hotkeys.Active; } }
        public string HotkeyProblem { get { return hotkeys == null ? null : hotkeys.Problem; } }
        public bool HotkeyFallback { get { return hotkeys != null && hotkeys.UsedFallback; } }
        public void ApplyHotkey() { if (hotkeys == null) return; hotkeys.Apply(S.Hotkey); WriteStatus(false); }
        public void SuspendHotkey() { if (hotkeys != null) hotkeys.Clear(); }
        public void SetHotkey(string key) { S.Hotkey = key; S.Save(); ApplyHotkey(); }

        // ================================================================ windows
        public bool ShowsWindows { get { return !Paths.TestMode || Environment.GetEnvironmentVariable("HALLOW_FIND_TEST_SHOW") == "1"; } }
        public SearchPopup MakePopup()
        {
            var p = new SearchPopup();
            p.Search = Searcher.Run; p.Hidden = Searcher.Texts.Clear;
            p.Pick = (r, folder) => Searcher.Run(r, folder, Launcher);
            p.CopyPath = r => r.Path == null ? "Nothing to copy." : Launcher.CopyText(r.Path);
            p.Act = Act;
            p.RenameTo = RenameResult; p.RenameCheck = RenameProblem; p.ActMany = ActMany;   // 1.6
            p.FilesInstalled = () => SnapMode || FileOps.FilesInstalled();
            p.FolderItems = FolderItems;
            p.Status = () => StatusLine(true);
            p.Failed = msg => Flash("triangle-exclamation", msg, 4);
            p.Done = msg => Flash("check", msg, 2);
            if (SnapMode) p.Previews.Source = Snaps.FakePreview;
            p.SetPreviewQuietly(S.Preview);
            p.PreviewChanged = on => { S.Preview = on; S.Save(); };
            p.TogglePin = TogglePin; p.IsPinned = r => History.IsPinned(r);
            // 1.4: saved and recent searches
            p.SaveSearch = SaveSearch; p.DeleteSaved = DeleteSaved; p.PinSaved = PinSaved;
            p.UsedSaved = name => History.UsedSaved(name, Native.Minutes(Now().ToUniversalTime()));
            p.NoteSearch = NoteSearch; p.ForgetSearch = (text, sc) => History.ForgetSearch(text, sc);
            if (!fake) p.IconFor = IconFor;
            p.Opened = () =>
            {
                if ((DateTime.UtcNow - Hallow.Fetched).TotalSeconds > 8) Hallow.Refresh(() => ui.BeginInvoke(new Action(() => { if (popup != null && popup.Showing && popup.Text.Trim().Length > 0) popup.Run(); })));
                if (!fake && (DateTime.UtcNow - Apps.Loaded).TotalMinutes > 10) Apps.LoadAsync(null);
            };
            return p;
        }
        // the preview setting changed in Settings
        public void ApplyPreview() { if (popup != null) { popup.SetPreviewQuietly(S.Preview); popup.Rebuild(); } }
        // what a file or folder result's actions do (the search bar already asked before "recycle")
        public string Act(Result r, string action)
        {
            if (!Groups.IsFile(r)) return "Nothing to do with that.";
            switch (action)
            {
                case "copyfile": return Launcher.CopyFile(r.Path);
                case "copypath": return Launcher.CopyText(r.Path);
                case "properties": return Launcher.Properties(r.Path);
                case "openwith": return r.IsDir ? "Open with works on files." : Launcher.OpenWith(r.Path);
                case "recycle":
                    {
                        var err = Launcher.Recycle(r.Path);
                        if (err == null) Index.Touch(r.Path);   // out of the index now, not when the watcher gets to it
                        return err;
                    }
                case "terminal":   // 1.6: a terminal in the folder (a file: the folder it's in)
                    {
                        var folder = r.IsDir ? r.Path : Path.GetDirectoryName(r.Path);
                        return string.IsNullOrEmpty(folder) ? "No folder to open a terminal in." : Launcher.Terminal(folder.Length > 3 ? folder.TrimEnd('\\') : folder);
                    }
                case "files":
                    {
                        if (!SnapMode && !FileOps.FilesInstalled()) return "Hallow Files isn't installed.";
                        var folder = r.IsDir ? r.Path : Path.GetDirectoryName(r.Path);
                        if (folder.Length > 3) folder = folder.TrimEnd('\\'); else if (folder.Length == 2) folder += "\\";
                        return Launcher.Run(FileOps.FilesExe(), folder.Contains(' ') ? "\"" + folder + "\"" : folder);   // (a quoted "C:\" would swallow its quote)
                    }
            }
            return "Unknown action.";
        }
        // 1.6: F2 - the search bar's rename strip. The name is checked first (the index says what's in the folder; the disk has the last word)
        public string RenameProblem(Result r, string newName)
        {
            if (!Groups.IsFile(r)) return "Only files and folders can be renamed.";
            Func<string, bool> exists = p => File.Exists(p) || Directory.Exists(p);
            if (SnapMode) exists = p => { var ix = Index.Live; if (ix == null) return false; ix.Lock.EnterReadLock(); try { return ix.Find(p) >= 0; } finally { ix.Lock.ExitReadLock(); } };   // --snap: the made-up index, never the disk
            return FileOps.RenameProblem(r.Path, newName, exists);
        }
        public string RenameResult(Result r, string newName)
        {
            var why = RenameProblem(r, newName); if (why != null) return why;
            var err = Launcher.Rename(r.Path, newName);
            if (err == null) { Index.Touch(r.Path); Index.Touch(Path.Combine(Path.GetDirectoryName(r.Path.TrimEnd('\\')), newName)); }   // in the index now, not when the watcher gets to it
            return err;
        }
        // 1.6: several results at once (Ctrl / Shift + click, Shift + arrows): open | folders | copyfiles | copypaths | recycle
        public string ActMany(List<Result> rs, string action)
        {
            var files = (rs ?? new List<Result>()).Where(Groups.IsFile).ToList();
            if (files.Count == 0) return "Nothing to do with that.";
            var paths = files.Select(x => x.Path).ToList();
            switch (action)
            {
                case "open":
                    {
                        string first = null;
                        foreach (var x in files) { var e = Searcher.Run(x, false, Launcher); if (e != null && first == null) first = e; }
                        return first;
                    }
                case "folders":
                    {
                        string first = null;
                        foreach (var x in files.GroupBy(x => Path.GetDirectoryName(x.Path.TrimEnd('\\')) ?? x.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
                        { var e = Searcher.Run(x, true, Launcher); if (e != null && first == null) first = e; }
                        return first;
                    }
                case "copyfiles": return Launcher.CopyFiles(paths);
                case "copypaths": return Launcher.CopyText(string.Join("\r\n", paths));
                case "recycle":
                    {
                        var err = Launcher.RecycleMany(paths);
                        foreach (var p in paths) Index.Touch(p);
                        return err;
                    }
            }
            return "Unknown action.";
        }
        // the preview pane: how many entries the index has right inside a folder
        public int FolderItems(string path)
        {
            var ix = Index.Live; if (ix == null) return -1;
            ix.Lock.EnterReadLock();
            try { int id = ix.Find(path), n = 0; if (id < 0) return -1; for (int c = ix.FirstChild[id]; c >= 0; c = ix.NextSibling[c]) if (ix.IsLive(c)) n++; return n; }
            finally { ix.Lock.ExitReadLock(); }
        }
        // "--in <folder>" / the pipe's "open-in <folder>": the search bar, scoped to that folder. null = ok, else why not (never
        // repeats the path back).
        public string LastScope, LastScopeText;
        public string OpenIn(string folder, string text)
        {
            if (string.IsNullOrWhiteSpace(folder)) return "no folder";
            string full;
            try { full = Path.GetFullPath(folder.Trim().Trim('"')); } catch { return "not a folder"; }
            if (!Path.IsPathRooted(folder.Trim().Trim('"')) || !Directory.Exists(full)) return "not a folder";
            if (Paths.TestMode && !Paths.UnderTestDir(full) && !string.Equals(full.TrimEnd('\\'), Paths.TestRoot, StringComparison.OrdinalIgnoreCase)) return "test mode: only folders inside the test folder";
            full = full.TrimEnd('\\');
            LastScope = full; LastScopeText = text ?? "";
            if (ShowsWindows && !exiting)
            {
                if (popup == null) popup = MakePopup();
                popup.ShowScoped(full, text);
            }
            return null;
        }
        static ImageSource IconFor(Result r)
        {
            try
            {
                if (r.App != null) return Shell.ItemIcon(r.App.IconKey);
                if (r.Group == Groups.Files) return Shell.TypeIcon(r.Ext, r.IsDir);
            }
            catch { }
            return null;
        }
        public void ShowSearch()
        {
            if (!ShowsWindows || exiting) return;
            if (popup == null) popup = MakePopup();
            if (popup.Showing) { popup.HideNow(); return; }
            if ((DateTime.UtcNow - popup.HiddenAt).TotalMilliseconds < 300) return;   // the tray click that just closed it (focus left it)
            popup.ShowCentered();
        }
        public void OpenMain(string page)
        {
            if (!ShowsWindows || exiting) return;
            if (main == null) { main = new MainWindow(this); main.Closed += (s, e) => main = null; }
            if (page != null) main.Go(page); else main.Refresh();
            main.Show(); if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal; main.Activate();
        }
        public void OpenFolder(string path)
        {
            try { Directory.CreateDirectory(path); } catch { }
            var err = Launcher.Open(path); if (err != null) Flash("triangle-exclamation", err, 3);
        }
        void ViewsSoon()
        {
            if (viewSoon == null) { viewSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; viewSoon.Tick += (s, e) => { viewSoon.Stop(); if (main != null && main.IsVisible) main.RefreshValues(); if (popup != null && popup.Showing) popup.UpdateStatus(); }; }
            if (!viewSoon.IsEnabled) viewSoon.Start();
        }
        void ShowCrashNotice()
        {
            if (Paths.TestMode) return;
            var f = Crash.Files().FirstOrDefault(); if (f == null || f.Name == S.LastCrashShown) return;
            S.LastCrashShown = f.Name; S.Save();
            if (f.LastWriteTime < DateTime.Now.AddDays(-30)) return;
            Balloon("Hallow Find closed unexpectedly last time", "A crash report was saved on this PC (Settings > About > Crash reports). Nothing was sent anywhere.");
        }
        public void Flash(string icon, string msg, double seconds) { if (!SnapMode) notice.Flash(icon, msg, seconds); }

        string lookKey;
        public void ApplyLook(bool force)
        {
            try
            {
                var hex = Accent.Pick(S.UseHallowAccent); var light = Look.Resolve(S.Look, Accent.FilePath); var key = hex + light;
                if (!force && (key == lookKey || (lookKey == null && hex == Accent.Hex && light == Look.IsLight))) { lookKey = key; return; }
                lookKey = key; Accent.Hex = hex; Look.IsLight = light; Program.LoadTheme(Application.Current);
                Look.TitleBars();
                if (main != null) main.Rebuild();
                if (popup != null) { var was = popup.Showing; popup.HideNow(); popup.Close(); popup = null; if (was) ShowSearch(); }
                WriteStatus(false);
            }
            catch { }
        }

        // ================================================================ tray / Hallow Hub's one icon
        void SetupTray()
        {
            trayMenu = new WF.ContextMenuStrip();
            trayMenu.Opening += (s, e) => FillTrayMenu();
            tray = new WF.NotifyIcon { Text = "Hallow Find", ContextMenuStrip = trayMenu, Visible = true };
            try { tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) ui.BeginInvoke(new Action(ShowSearch)); };
            FillTrayMenu();
        }
        void FillTrayMenu()
        {
            trayMenu.Items.Clear();
            Func<string, Action, WF.ToolStripMenuItem> add = (text, a) => { var it = new WF.ToolStripMenuItem(text); it.Click += (s, e) => ui.BeginInvoke(a, DispatcherPriority.Background); trayMenu.Items.Add(it); return it; };
            var open = add("Search..." + (string.IsNullOrEmpty(HotkeyActive) ? "" : "\t" + HotkeyActive), ShowSearch); open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            var rb = add(Index.Walking ? "Indexing..." : "Rebuild index", () => Rebuild()); rb.Enabled = !Index.Walking;
            add("Settings", () => OpenMain(null));
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            add("Quit", Quit);
        }
        void CheckTrayHost()
        {
            if (tray == null || checkingHost) return;
            if (!S.UseHallowIcon) { SetHosted(false); return; }
            checkingHost = true;
            new Thread(() =>
            {
                var r = Family.Send("Hub", "tray-host", 1500);
                bool on = r != null && r.StartsWith("ok ") && System.Text.RegularExpressions.Regex.IsMatch(r, "\"on\"\\s*:\\s*true");
                ui.BeginInvoke(new Action(() => { checkingHost = false; SetHosted(on && S.UseHallowIcon); }));
            }) { IsBackground = true }.Start();
        }
        void SetHosted(bool on) { var was = hostedByHub; hostedByHub = on; if (tray != null && !exiting) tray.Visible = !on; if (was != on) WriteStatus(false); }
        void Balloon(string title, string text)
        {
            if (Paths.TestMode) { if (Notice.Log != null) Notice.Log(title + " | " + text); return; }
            if (tray == null) return;
            if (!hostedByHub) { tray.ShowBalloonTip(5000, title, text, WF.ToolTipIcon.None); return; }
            new Thread(() =>
            {
                var r = Family.Send("Hub", "notify Find\t" + title + "\t" + text, 3000);
                if (r == null || !(r == "ok" || r.StartsWith("ok "))) ui.BeginInvoke(new Action(() => { tray.Visible = true; tray.ShowBalloonTip(5000, title, text, WF.ToolTipIcon.None); }));
            }) { IsBackground = true }.Start();
        }

        // ================================================================ the family pipe
        bool OnUi(Action a) { var op = ui.BeginInvoke(a); return op.Wait(TimeSpan.FromSeconds(10)) == DispatcherOperationStatus.Completed; }
        static string Ok(Dictionary<string, object> d) { return "ok " + Family.Json(d); }
        public string Command(string line)
        {
            var parts = (line ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "error no command";
            var cmd = parts[0].ToLowerInvariant(); var arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
            if (cmd == "ping") return Ok(new Dictionary<string, object> { { "app", "Find" }, { "version", Program.Version }, { "look", Look.IsLight ? "light" : "dark" } });
            if (cmd == "status") { string json = null; return OnUi(() => json = StatusJson()) && json != null ? "ok " + json : "error busy"; }
            if (cmd == "open-in")
            {
                // "open-in <folder>": the search bar scoped to that folder (Hallow Files' "Open in Hallow Find"). The command line's
                // --in may add its text after a tab. The reply is only ok / an error - never a path or a result.
                var rest = line.Trim().Substring(7).Trim(' ');
                int tab = rest.IndexOf('\t');
                var folder = (tab >= 0 ? rest.Substring(0, tab) : rest).Trim(); var text = tab >= 0 ? rest.Substring(tab + 1) : null;
                string err = null;
                if (!OnUi(() => err = OpenIn(folder, text))) return "error busy";
                return err == null ? "ok" : "error " + err;
            }
            if (cmd == "open")
            {
                if (arg == "" || arg == "search") return OnUi(() => { if (popup == null || !popup.Showing) ShowSearch(); }) ? "ok" : "error busy";
                if (arg == "settings" || arg == "index" || arg == "tips") return OnUi(() => OpenMain(arg)) ? "ok" : "error busy";
                return "error use open [settings|index|tips]";
            }
            if (cmd == "rebuild") { bool started = false; if (!OnUi(() => started = Rebuild())) return "error busy"; return Ok(new Dictionary<string, object> { { "started", started }, { "indexState", Index.State } }); }
            if (cmd == "search" || cmd == "find" || cmd == "query") return "error not available over the pipe - file names and searches stay inside Hallow Find";
            if (cmd == "menu") { List<object> items = null; return OnUi(() => items = MenuItems()) ? Ok(new Dictionary<string, object> { { "app", "Find" }, { "items", items } }) : "error busy"; }
            if (cmd == "invoke") { string err = null; var id = parts.Length > 1 ? parts[1] : ""; if (!OnUi(() => err = Invoke(id))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "quit") { new Timer(_ => ui.BeginInvoke(new Action(Quit)), null, 300, Timeout.Infinite); return "ok"; }
            return "error unknown command";
        }
        public List<object> MenuItems()
        {
            Func<string, string, Dictionary<string, object>> it = (id, label) => new Dictionary<string, object> { { "id", id }, { "label", label } };
            var rb = it("rebuild", Index.Walking ? "Indexing..." : "Rebuild index"); if (Index.Walking) rb["enabled"] = false;
            var l = new List<object> { it("search", "Search..."), new Dictionary<string, object> { { "id", "-" } }, rb };
            if (S.ContentOn) { var cr = it("content-refresh", Content.Running ? "Reading text files..." : "Update search inside files"); if (Content.Running) cr["enabled"] = false; l.Add(cr); }
            l.Add(it("settings", "Settings"));
            return l;
        }
        public string Invoke(string id)
        {
            switch (id)
            {
                case "search": ShowSearch(); return null;
                case "rebuild": return Rebuild() ? null : "already indexing";
                case "content-refresh": if (!S.ContentOn) return "search inside files is off"; Content.Refresh(); WriteStatus(false); return null;
                case "settings": OpenMain(null); return null;
            }
            return "unknown item";
        }

        // ---- status.json: counts and states only - never a file name, folder, path, drive name or search text
        public string StatusJson()
        {
            var ix = Index.Live;
            return Family.Json(new Dictionary<string, object> {
                { "app", "Find" }, { "version", Program.Version }, { "updated", Family.Time(DateTime.Now) }, { "running", !exiting },
                { "indexState", Index.Walking && Index.GamePaused ? "paused" : Index.State }, { "entries", ix == null ? 0 : ix.LiveCount }, { "files", ix == null ? 0 : ix.Files }, { "folders", ix == null ? 0 : ix.Dirs },
                { "drives", Roots().Count }, { "removableDrives", Roots().Count(r => RootKind(r) == "removable") }, { "networkShares", S.NetworkShares.Count }, { "networkUnwatched", Index.UnwatchedCount }, { "progress", Index.Progress }, { "scanned", Index.Walking ? Index.Scanned : 0 }, { "pausedForGame", Index.GamePaused },
                { "lastRebuild", Index.LastRebuild.HasValue && Index.LastRebuild.Value.Year > 2000 ? Family.Time(Index.LastRebuild.Value.ToLocalTime()) : null }, { "lastRebuildSeconds", Math.Round(Index.LastRebuildSeconds, 1) },
                { "watchers", Index.WatcherCount }, { "changesHandled", Interlocked.Read(ref Index.EventsHandled) }, { "excludedFolders", S.Excludes.Count },
                { "contentOn", S.ContentOn }, { "contentState", S.ContentOn ? Content.State : "off" }, { "contentFolders", S.ContentFolders.Count }, { "contentFiles", Content.Live == null ? 0 : Content.Live.TextFiles },
                { "pins", History.Pins.Count }, { "rememberOpened", S.RememberOpened },
                { "savedSearches", History.Saved.Count }, { "rememberSearches", S.RememberSearches },   // 1.4: counts only - never a search's text
                { "apps", Apps.Items.Count }, { "hotkey", HotkeyActive }, { "hotkeyFallback", HotkeyFallback }, { "webEngine", S.Engine },
                { "trayHosted", hostedByHub }, { "look", Look.IsLight ? "light" : "dark" }, { "lastCrash", Crash.Last().HasValue ? Family.Time(Crash.Last().Value) : null } });
        }
        public void WriteStatus(bool force)
        {
            if (SnapMode) return;
            var ix = Index.Live;
            var key = Index.State + (ix == null ? 0 : ix.LiveCount / 1000) + Index.Walking + Index.GamePaused + Index.Progress / 5 + Index.WatcherCount + HotkeyActive + HotkeyFallback + S.Engine + hostedByHub + Look.IsLight + exiting + Apps.Items.Count + S.Excludes.Count + Index.LastRebuild + S.ContentOn + Content.State + S.ContentFolders.Count + (Content.Live == null ? 0 : Content.Live.TextFiles) + History.Pins.Count + S.RememberOpened + History.Saved.Count + S.RememberSearches;
            if (!force && key == lastStatus) return; lastStatus = key;
            if (statusSoon == null) { statusSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) }; statusSoon.Tick += (s, e) => { statusSoon.Stop(); var json = StatusJson(); new Thread(() => Family.WriteStatus(json)) { IsBackground = true }.Start(); }; }
            statusSoon.Stop(); statusSoon.Start();
        }
        public void WriteStatusNow() { Family.WriteStatus(StatusJson()); }

        // ================================================================ updates
        GhRelease pending;
        public string UpdateText;
        public void CheckForUpdate(bool manual)
        {
            if (Paths.TestMode || SnapMode) return;
            if (manual) UpdateText = "Checking GitHub for a newer Hallow Find...";
            new Thread(() =>
            {
                var r = Updater.Latest();
                ui.BeginInvoke(new Action(() =>
                {
                    S.LastUpdateCheck = DateTime.Now.ToString("s"); S.Save();
                    if (r == null) { if (manual) UpdateText = "Couldn't reach GitHub - try again later."; }
                    else if (!Updater.IsNewer(r)) { if (manual) UpdateText = "You have the newest version (v" + Program.Version + ")."; }
                    else { pending = r; UpdateText = "Hallow Find v" + Updater.Pretty(r.Version) + " is available."; if (!manual) Balloon("Hallow Find", UpdateText + " Open Settings to update."); }
                    if (main != null) main.Refresh();
                }));
            }) { IsBackground = true }.Start();
        }
        public bool HasUpdate { get { return pending != null; } }
        public void InstallUpdate(Window owner)
        {
            if (pending == null) return;
            if (MessageBox.Show(owner, "Install Hallow Find v" + Updater.Pretty(pending.Version) + " now?\n\nIt downloads from GitHub, checks the file, and reopens by itself. Your settings and index are kept.", "Update Hallow Find", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try { Index.SaveNow(); } catch { }
            var r = pending; UpdateText = "Updating...";
            new Thread(() => { var err = Updater.Install(r); ui.BeginInvoke(new Action(() => { UpdateText = err ?? "Installing - Hallow Find reopens by itself."; if (main != null) main.Refresh(); })); }) { IsBackground = true }.Start();
        }

        public void Quit()
        {
            if (exiting) return; exiting = true;
            if (drivePoll != null) drivePoll.Dispose();
            try { WriteStatusNow(); } catch { }
            Family.Stopping = true;
            if (hotkeys != null) hotkeys.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) try { w.Close(); } catch { }
            Content.Stop(); Content.Wait(3000);
            Index.Dispose();
            try { Index.SaveNow(); } catch { }
            Application.Current.Shutdown();
        }
        // tests: stop the background bits without touching the WPF application
        public void StopForTests() { exiting = true; if (drivePoll != null) drivePoll.Dispose(); Family.Stopping = true; if (hotkeys != null) hotkeys.Dispose(); Content.Stop(); Content.Wait(5000); Index.Dispose(); }
    }
}
