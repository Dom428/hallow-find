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
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace HallowFind
{
    public static class Program
    {
        public const string Version = "1.0";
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
            if (!created) { showEvent.Set(); return 0; }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; LoadTheme(app);
            app.DispatcherUnhandledException += (s, e) => { Crash.Write(e.Exception, "window"); e.Handled = true; Environment.Exit(1); };
            var c = new Controller(false);
            c.Start(args.Contains("--tray") || Paths.TestMode);
            new Thread(() => { while (showEvent.WaitOne()) app.Dispatcher.BeginInvoke(new Action(() => c.ShowSearch())); }) { IsBackground = true }.Start();
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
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
            Index.RootsProvider = Roots; Index.ExcludesProvider = BuildExcludes; Index.SkipHidden = () => S.SkipHidden;
            Index.IndexFile = snap ? null : Paths.IndexFile; Index.IgnoreDir = Paths.IndexDir; Index.IgnoreDir2 = Paths.Dir;
        }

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
        public List<string> Roots()
        {
            if (Paths.TestMode)
            {
                var l = S.TestRoots.Where(Paths.UnderTestDir).Select(p => Path.GetFullPath(p).TrimEnd('\\')).ToList();
                if (l.Count == 0) { try { Directory.CreateDirectory(Paths.TestRoot); } catch { } l.Add(Paths.TestRoot); }
                return l;
            }
            if (SnapMode) return new List<string> { "C:" };
            var r = new List<string>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        var root = d.Name.TrimEnd('\\');
                        if (root.Length != 2 || S.SkipDrives.Contains(root, StringComparer.OrdinalIgnoreCase)) continue;
                        r.Add(root);
                    }
                    catch { }
                }
            }
            catch { }
            return r;
        }
        public List<KeyValuePair<string, string>> DriveChoices()
        {
            var l = new List<KeyValuePair<string, string>>();
            if (Paths.TestMode) { foreach (var r in Roots()) l.Add(new KeyValuePair<string, string>(r, "Test folder")); return l; }
            if (SnapMode) { l.Add(new KeyValuePair<string, string>("C:", "C:   Windows   (NTFS, 931 GB)")); l.Add(new KeyValuePair<string, string>("D:", "D:   Games   (NTFS, 1.8 TB)")); return l; }
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        var root = d.Name.TrimEnd('\\'); var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local disk" : d.VolumeLabel;
                        l.Add(new KeyValuePair<string, string>(root, root + "   " + label + "   (" + d.DriveFormat + ", " + Searcher.Size(d.TotalSize) + ")"));
                    }
                    catch { }
                }
            }
            catch { }
            return l;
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
            S.Save(); Rebuild();
        }
        public bool Rebuild() { var ok = Index.Rebuild(); WriteStatus(false); return ok; }

        // ================================================================ start
        public void Start(bool hidden)
        {
            if (Paths.TestMode) Notice.Log = msg => { try { File.AppendAllText(Path.Combine(Paths.Dir, "notice.log"), DateTime.Now.ToString("HH:mm:ss") + " " + msg + Environment.NewLine); } catch { } };
            Index.Changed += () => ui.BeginInvoke(new Action(() => { ViewsSoon(); WriteStatus(false); }));
            Index.Start(S.RefreshAtStart, true);
            if (!fake) Apps.LoadAsync(() => ui.BeginInvoke(new Action(() => WriteStatus(false))));
            if (!Paths.TestMode) SetupTray();
            hotkeys = new HotkeyHost(); hotkeys.Pressed += () => ui.BeginInvoke(new Action(ShowSearch)); ApplyHotkey();
            Family.Serve("Find", Command);
            var games = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; games.Tick += (s, e) => CheckGame(); games.Start();
            var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; look.Tick += (s, e) => ApplyLook(false); look.Start();
            var save = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) }; save.Tick += (s, e) => { if (Index.Dirty) new Thread(Index.SaveNow) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start(); }; save.Start();
            var apps = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) }; apps.Tick += (s, e) => { if (!fake) Apps.LoadAsync(null); }; apps.Start();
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
            if (S.PauseForGames && Index.Walking)
            {
                Games.Poll();
                want = Games.Current != null || (!fake && GameWatcher.FullscreenOn);
            }
            if (want != Index.GamePaused) { Index.GamePaused = want; ViewsSoon(); WriteStatus(false); }
        }

        // ================================================================ status words
        public string[] StatusLine() { return StatusLine(false); }
        public string[] StatusLine(bool brief)
        {
            var ix = Index.Live; var st = Index.State;
            if (st == "starting" || st == "loading") return new[] { "spinner", "Loading the index..." };
            string root = Index.WalkingRoot; string where = root == null ? "your drives" : (root.Length == 2 ? root : "the test folder");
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
            if (ix != null) sb.Append("About " + (ix.MemoryBytes / (1024 * 1024)) + " MB of memory");
            long size = 0; try { if (Index.IndexFile != null && File.Exists(Index.IndexFile)) size = new FileInfo(Index.IndexFile).Length; } catch { }
            if (size > 0) sb.Append("; index.bin " + Searcher.Size(size));
            sb.Append(".  Watching " + Index.WatcherCount + " folders for changes.");
            return sb.ToString();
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
            p.Search = Searcher.Run;
            p.Pick = (r, folder) => Searcher.Run(r, folder, Launcher);
            p.CopyPath = r => r.Path == null ? "Nothing to copy." : Launcher.CopyText(r.Path);
            p.Status = () => StatusLine(true);
            p.Failed = msg => Flash("triangle-exclamation", msg, 4);
            if (!fake) p.IconFor = IconFor;
            p.Opened = () =>
            {
                if ((DateTime.UtcNow - Hallow.Fetched).TotalSeconds > 8) Hallow.Refresh(() => ui.BeginInvoke(new Action(() => { if (popup != null && popup.Showing && popup.Text.Trim().Length > 0) popup.Run(); })));
                if (!fake && (DateTime.UtcNow - Apps.Loaded).TotalMinutes > 10) Apps.LoadAsync(null);
            };
            return p;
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
            return new List<object> { it("search", "Search..."), new Dictionary<string, object> { { "id", "-" } }, rb, it("settings", "Settings") };
        }
        public string Invoke(string id)
        {
            switch (id)
            {
                case "search": ShowSearch(); return null;
                case "rebuild": return Rebuild() ? null : "already indexing";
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
                { "drives", Roots().Count }, { "progress", Index.Progress }, { "scanned", Index.Walking ? Index.Scanned : 0 }, { "pausedForGame", Index.GamePaused },
                { "lastRebuild", Index.LastRebuild.HasValue && Index.LastRebuild.Value.Year > 2000 ? Family.Time(Index.LastRebuild.Value.ToLocalTime()) : null }, { "lastRebuildSeconds", Math.Round(Index.LastRebuildSeconds, 1) },
                { "watchers", Index.WatcherCount }, { "changesHandled", Interlocked.Read(ref Index.EventsHandled) }, { "excludedFolders", S.Excludes.Count },
                { "apps", Apps.Items.Count }, { "hotkey", HotkeyActive }, { "hotkeyFallback", HotkeyFallback }, { "webEngine", S.Engine },
                { "trayHosted", hostedByHub }, { "look", Look.IsLight ? "light" : "dark" }, { "lastCrash", Crash.Last().HasValue ? Family.Time(Crash.Last().Value) : null } });
        }
        public void WriteStatus(bool force)
        {
            if (SnapMode) return;
            var ix = Index.Live;
            var key = Index.State + (ix == null ? 0 : ix.LiveCount / 1000) + Index.Walking + Index.GamePaused + Index.Progress / 5 + Index.WatcherCount + HotkeyActive + HotkeyFallback + S.Engine + hostedByHub + Look.IsLight + exiting + Apps.Items.Count + S.Excludes.Count + Index.LastRebuild;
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
                    else { pending = r; UpdateText = "Hallow Find v" + r.Version.ToString(2) + " is available."; if (!manual) Balloon("Hallow Find", UpdateText + " Open Settings to update."); }
                    if (main != null) main.Refresh();
                }));
            }) { IsBackground = true }.Start();
        }
        public bool HasUpdate { get { return pending != null; } }
        public void InstallUpdate(Window owner)
        {
            if (pending == null) return;
            if (MessageBox.Show(owner, "Install Hallow Find v" + pending.Version.ToString(2) + " now?\n\nIt downloads from GitHub, checks the file, and reopens by itself. Your settings and index are kept.", "Update Hallow Find", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try { Index.SaveNow(); } catch { }
            var r = pending; UpdateText = "Updating...";
            new Thread(() => { var err = Updater.Install(r); ui.BeginInvoke(new Action(() => { UpdateText = err ?? "Installing - Hallow Find reopens by itself."; if (main != null) main.Refresh(); })); }) { IsBackground = true }.Start();
        }

        public void Quit()
        {
            if (exiting) return; exiting = true;
            try { WriteStatusNow(); } catch { }
            Family.Stopping = true;
            if (hotkeys != null) hotkeys.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) try { w.Close(); } catch { }
            Index.Dispose();
            try { Index.SaveNow(); } catch { }
            Application.Current.Shutdown();
        }
        // tests: stop the background bits without touching the WPF application
        public void StopForTests() { exiting = true; Family.Stopping = true; if (hotkeys != null) hotkeys.Dispose(); Index.Dispose(); }
    }
}
