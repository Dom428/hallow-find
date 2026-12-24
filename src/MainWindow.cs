// Hallow Find - the settings window: Index (what's indexed, progress, Rebuild, drives, "Don't index these folders", options,
// privacy), Settings (hotkey, web search, look, about) and Search tips.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HallowFind
{
    public class MainWindow : Window
    {
        readonly Controller c;
        public string Page = "index";
        static readonly string[] Pages = { "index", "content", "saved", "settings", "tips" };
        static readonly string[] PageNames = { "Index", "Inside files", "Saved searches", "Settings", "Search tips" };
        public Func<string, bool> Confirm;   // 1.4: tests answer the "delete?" questions (null = a message box)
        TextBlock contentLine;
        ContentControl body; StackPanel nav;
        TextBlock stateLine, countLine, memLine; Border progressFill, progressTrack; TextBox keyBox; TextBlock keyNote;
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bool closingForReal;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public MainWindow(Controller controller)
        {
            c = controller;
            Title = "Hallow Find"; Width = 900; Height = 760; MinWidth = 760; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Ui.Prepare(this);
            Content = Build();
            Closing += (s, e) => { if (!closingForReal && !Snap.On) { e.Cancel = true; Hide(); } };
            tick.Tick += (s, e) => { if (IsVisible) RefreshValues(); };
            IsVisibleChanged += (s, e) => { if (IsVisible) tick.Start(); else tick.Stop(); };
        }
        public void Rebuild() { Background = Ui.Res("Bg"); Foreground = Ui.Res("Text"); Content = Build(); Refresh(); }
        public void CloseForReal() { closingForReal = true; tick.Stop(); Close(); }
        public void Go(string page) { if (Pages.Contains(page)) Page = page; Refresh(); }

        // 1.3 (the Hallow Hub 2.28 look): text tabs on top with the accent underline, the one main action (Open search) on the
        // right, the page under them on the background colour, and a slim status bar for the index at the bottom
        FrameworkElement Build()
        {
            var g = new DockPanel();
            var bar = new Border { BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(18, 0, 16, 0) };
            var top = new DockPanel { Height = 56 };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0), ToolTip = "Hallow Find " + Program.Version };
            try { var ico = Program.AppIcon(); if (ico != null) brand.Children.Add(new Image { Source = ico, Width = 22, Height = 22, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }); } catch { }
            brand.Children.Add(new TextBlock { Text = "HALLOW", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Accent.Brush, VerticalAlignment = VerticalAlignment.Center });
            brand.Children.Add(new TextBlock { Text = " FIND", FontSize = 15, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(brand, Dock.Left); top.Children.Add(brand);
            var open = new Button { Content = "Open search", Style = Ui.St("Accent"), Padding = new Thickness(14, 7, 16, 7), VerticalAlignment = VerticalAlignment.Center, ToolTip = "The search bar (" + (string.IsNullOrEmpty(c.HotkeyActive) ? "no hotkey" : c.HotkeyActive) + ")" };
            open.Click += (s, e) => c.ShowSearch();
            DockPanel.SetDock(open, Dock.Right); top.Children.Add(open);
            nav = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < Pages.Length; i++)
            {
                var id = Pages[i];
                var b = new SwitchToggle { Content = PageNames[i].ToUpperInvariant(), Style = Ui.St("Tab"), Tag = id, ToolTip = PageNames[i] };
                b.Click += (s, e) => { Page = id; Refresh(); };
                nav.Children.Add(b);
            }
            top.Children.Add(nav);
            bar.Child = top; DockPanel.SetDock(bar, Dock.Top); g.Children.Add(bar);
            // the slim status bar: what the index is doing (and how far), the counts on the right
            var foot = new Border { Background = Ui.Res("Panel"), Padding = new Thickness(18, 0, 18, 0), Height = 30 };
            var fd = new DockPanel();
            footCount = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(footCount, Dock.Right); fd.Children.Add(footCount);
            footIcon = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; DockPanel.SetDock(footIcon, Dock.Left); fd.Children.Add(footIcon);
            footTrack = new Border { Width = 90, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Res("Line"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            footFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            footTrack.Child = footFill; DockPanel.SetDock(footTrack, Dock.Left); fd.Children.Add(footTrack);
            footText = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 16, 0) };
            fd.Children.Add(footText);
            foot.Child = fd; DockPanel.SetDock(foot, Dock.Bottom); g.Children.Add(foot);
            body = new ContentControl { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            g.Children.Add(sv);
            return g;
        }
        TextBlock footText, footCount; Border footIcon, footTrack, footFill;
        void RefreshFoot()
        {
            if (footText == null) return;
            var s = c.StatusLine(); footText.Text = s[1];
            footIcon.Child = Icons.Make(Icons.Has(s[0]) ? s[0] : "hard-drive", 11, s[0] == "pause" ? Pal.B("#FFB060") : Ui.Res("Muted"));
            bool walking = c.Index.Walking; var p = c.Index.Progress;
            footTrack.Visibility = walking ? Visibility.Visible : Visibility.Collapsed;
            footFill.Width = p >= 0 ? footTrack.Width * p / 100.0 : footTrack.Width * 0.25;
            footCount.Text = string.IsNullOrEmpty(c.HotkeyActive) ? "" : c.HotkeyActive + " opens the search bar";
        }

        public void Refresh()
        {
            if (body == null) return;
            if (IsVisible && Keyboard.FocusedElement is TextBox) { RefreshValues(); return; }
            foreach (var b in nav.Children.OfType<ToggleButton>()) b.IsChecked = (string)b.Tag == Page;
            stateLine = countLine = memLine = contentLine = null; progressFill = progressTrack = null; keyBox = null; keyNote = null;
            var sp = new StackPanel { Margin = new Thickness(24, 22, 24, 24) };
            switch (Page)
            {
                case "settings": SettingsPage(sp); break;
                case "content": ContentPage(sp); break;
                case "saved": SavedPage(sp); break;
                case "tips": TipsPage(sp); break;
                default: IndexPage(sp); break;
            }
            body.Content = sp;
            RefreshValues();
        }

        static TextBlock H1(string text, string sub, StackPanel into)
        {
            into.Children.Add(new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var s = Ui.Small(sub ?? ""); s.Margin = new Thickness(0, 0, 0, 18); s.FontSize = 12.5; if (sub == null) s.Margin = new Thickness(0, 0, 0, 10); into.Children.Add(s); return s;
        }
        static Border Note(string text, string icon, bool warn)
        {
            // 1.3: a quiet note - a muted icon and text, no box
            var b = new Border { Padding = new Thickness(2, 6, 2, 4), Margin = new Thickness(0, 8, 0, 0) };
            var d = new DockPanel();
            var ic = Icons.Make(icon, 13, warn ? Pal.B("#FFB060") : Ui.Res("Muted")); ic.Margin = new Thickness(0, 1, 10, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
            d.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = warn ? Pal.B("#FFB060") : Ui.Res("Muted") });
            b.Child = d; return b;
        }
        static string N(long n) { return n.ToString("#,0", Inv); }
        // 1.3: a list row - icon and text; the row lights up under the mouse and its Remove button shows then (and with the keyboard)
        static Border ListRow(string icon, string text, string removeTip, Action remove)
        {
            var row = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 1, 2, 1), Margin = new Thickness(-8, 0, -8, 0), Background = Brushes.Transparent, MinHeight = 34, Tag = "row" };
            var line = new DockPanel();
            var rm = Ui.GhostIcon("trash-can", removeTip, remove); rm.Focusable = true; rm.Opacity = 0; rm.Tag = "Remove"; DockPanel.SetDock(rm, Dock.Right); line.Children.Add(rm);
            var ic = Icons.Make(icon, 13, Ui.Res("Muted")); ic.Margin = new Thickness(0, 0, 10, 0); ic.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(ic, Dock.Left); line.Children.Add(ic);
            line.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text });
            row.Child = line;
            Action show = () => { bool on = row.IsMouseOver || row.IsKeyboardFocusWithin; row.Background = on ? Ui.Res("PanelHi") : Brushes.Transparent; rm.Opacity = on ? 1 : 0; };
            row.MouseEnter += (s, e) => show(); row.MouseLeave += (s, e) => show();
            row.IsKeyboardFocusWithinChanged += (s, e) => show();
            return row;
        }

        // ================================================================ index
        void IndexPage(StackPanel sp)
        {
            H1("Index", "Every file and folder name on your drives, so search answers while you type. It stays on this PC.", sp);
            var st = new StackPanel(); st.Children.Add(Ui.Label("STATUS"));
            var big = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            countLine = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
            big.Children.Add(countLine); st.Children.Add(big);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            stateLine = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
            row.Children.Add(stateLine); st.Children.Add(row);
            progressTrack = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Pal.B("#3A3248"), Margin = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch };
            progressFill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            progressTrack.Child = progressFill; st.Children.Add(progressTrack);
            memLine = Ui.Small(""); st.Children.Add(memLine);
            var btns = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var rb = Ui.Btn("Rebuild index", "Walks every drive again from scratch (search keeps working meanwhile)", () => { c.Rebuild(); RefreshValues(); }); rb.Margin = new Thickness(0, 0, 8, 0); btns.Children.Add(rb);
            btns.Children.Add(Ui.Ghost("Open the index folder", "Where index.bin is kept (local only)", () => c.OpenFolder(Paths.IndexDir)));
            st.Children.Add(btns);
            sp.Children.Add(Ui.Card(st));

            var dr = new StackPanel(); dr.Children.Add(Ui.Label(Paths.TestMode ? "FOLDERS (TEST MODE)" : "DRIVES"));
            foreach (var d in c.DriveChoices())
            {
                var root = d.Key;
                dr.Children.Add(Ui.Switch(d.Value, !c.S.SkipDrives.Contains(root, StringComparer.OrdinalIgnoreCase), on => { c.SetDrive(root, on); }));
            }
            dr.Children.Add(Ui.Small(Paths.TestMode ? "Test mode indexes only folders inside the test folder." : "Turning a drive on or off walks (or drops) just that drive."));
            // removable drives: opt in per drive (remembered by its volume serial number, so it works whatever letter it gets)
            dr.Children.Add(new TextBlock { Text = "USB drives and memory cards", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
            var rem = c.RemovableChoices();
            if (rem.Count == 0) dr.Children.Add(Ui.Small("None plugged in. Plug one in and it shows up here - it's only indexed if you switch it on."));
            foreach (var t in rem)
            {
                var id = t.Item1;
                dr.Children.Add(Ui.Switch(t.Item2 + (t.Item4 ? "   - index while it's plugged in" : ""), t.Item3, on => { c.SetRemovable(id, on); Refresh(); }));
            }
            dr.Children.Add(Ui.Small("A drive you switch on is indexed whenever it's plugged in (and watched for changes) and leaves the index when it's pulled out."));
            // network shares: only the ones you add; walked again now and then, watched only if the server supports it
            dr.Children.Add(new TextBlock { Text = "Network folders", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
            if (c.S.NetworkShares.Count == 0) dr.Children.Add(Ui.Small("None. Network folders are never indexed unless you add them here."));
            foreach (var n in c.S.NetworkShares.ToList())
            {
                var share = n;
                dr.Children.Add(ListRow("network-wired", share, "Stop indexing this network folder", () => { c.RemoveNetworkShare(share); Refresh(); }));
            }
            var addRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var shareBox = new TextBox { Style = Ui.St("Field"), ToolTip = "\\\\server\\share or a mapped network drive letter (Z:)" };
            var addShare = Ui.Btn("Add", "Index this network folder", () => { var err = c.AddNetworkShare(shareBox.Text); if (err != null) MessageBox.Show(this, err, "Hallow Find"); else Refresh(); });
            addShare.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(addShare, Dock.Right); addRow.Children.Add(addShare); addRow.Children.Add(shareBox);
            dr.Children.Add(addRow);
            dr.Children.Add(Ui.Small("Walked again every " + c.S.NetworkRefreshMinutes + " minutes in the background (the old list keeps answering until the new one is ready); changes show up at once only when the server supports change notifications. A folder that doesn't answer is skipped until it does."));
            sp.Children.Add(Ui.Card(dr));

            var ex = new StackPanel(); ex.Children.Add(Ui.Label("DON'T INDEX THESE FOLDERS"));
            if (c.S.Excludes.Count == 0) ex.Children.Add(Ui.Small("None yet. Folders you add here disappear from the index at once and are never walked."));
            foreach (var p in c.S.Excludes.ToList())
            {
                var path = p;
                ex.Children.Add(ListRow("folder", path, "Index this folder again", () => { c.RemoveExclude(path); Refresh(); }));
            }
            var add = Ui.Ghost("Add a folder...", "Pick a folder to leave out", () => { var p = PickFolder(); if (p != null) { var err = c.AddExclude(p); if (err != null) MessageBox.Show(this, err, "Hallow Find"); Refresh(); } });
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(-10, 6, 0, 0); ex.Children.Add(add);
            ex.Children.Add(Note("Always left out: the Recycle Bin, System Volume Information, Windows' component store and update caches (WinSxS, Installer, servicing, SoftwareDistribution, DriverStore ...), Windows setup and recovery folders, page / hibernation files, other people's profiles in " + c.ProfilesRootText + ", Hallow Find's own index folder, and anything Windows won't let you read.", "circle-info", false));
            sp.Children.Add(Ui.Card(ex));

            var op = new StackPanel(); op.Children.Add(Ui.Label("OPTIONS"));
            op.Children.Add(Ui.Switch("Pause indexing while a game or full-screen app runs", c.S.PauseForGames, v => { c.S.PauseForGames = v; c.S.Save(); }));
            op.Children.Add(Ui.Switch("Catch up after each start (finds changes made while Hallow Find was closed)", c.S.RefreshAtStart, v => { c.S.RefreshAtStart = v; c.S.Save(); }));
            op.Children.Add(Ui.Switch("Quick catch-up: list only the folders that changed (a full walk still runs every " + c.S.FullWalkDays + " days)", c.S.QuickCatchUp, v => { c.S.QuickCatchUp = v; c.S.Save(); }));
            op.Children.Add(Ui.Switch("Leave hidden and system files out (applies at the next rebuild)", c.S.SkipHidden, v => { c.S.SkipHidden = v; c.S.Save(); }));
            op.Children.Add(Ui.Small("The walk runs in Windows' background mode (lowest CPU and disk priority), so games, copies and downloads go first."));
            sp.Children.Add(Ui.Card(op));

            sp.Children.Add(Note("Privacy: the index is only on this PC (" + Path.Combine("%LOCALAPPDATA%", "HallowFind", "index.bin") + ") - never synced, uploaded or sent. Other Hallow apps only see counts (how many files, whether it's indexing); no file name, path or search ever goes over the Hallow pipe.", "shield-halved", false));
        }
        string PickFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Hallow Find won't index this folder (or anything in it)", ShowNewFolderButton = false })
                return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? d.SelectedPath : null;
        }

        public void RefreshValues()
        {
            var ix = c.Index.Live;
            if (countLine != null) countLine.Text = ix == null ? "No index yet" : N(ix.Files) + " files   ·   " + N(ix.Dirs) + " folders";
            if (stateLine != null) { var s = c.StatusLine(); stateLine.Text = s[1]; stateLine.Foreground = s[0] == "pause" ? Pal.B("#FFB060") : Ui.Res("Text"); }
            if (progressTrack != null)
            {
                var p = c.Index.Progress; bool on = c.Index.Walking;
                progressTrack.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                double w = Math.Max(0, (progressTrack.ActualWidth > 0 ? progressTrack.ActualWidth : 560));
                progressFill.Width = p >= 0 ? w * p / 100.0 : w * 0.25;
                progressFill.HorizontalAlignment = HorizontalAlignment.Left;
            }
            if (memLine != null) memLine.Text = c.IndexDetails();
            if (contentLine != null) contentLine.Text = c.ContentStatus();
            if (keyNote != null) FillKey();
            RefreshFoot();
        }

        // ================================================================ 1.2: search inside files
        void ContentPage(StackPanel sp)
        {
            H1("Inside files", "Find a file by the words in it: type content: and the words in the search bar. Only in the folders you pick - plain-text and code files, and Word, Excel, PowerPoint, PDF, rich text and e-book files. \"Words in quotes\" are found next to each other, -word leaves files out, and filters like ext:pdf or dm:month work too.", sp);
            var s = c.S;
            var on = new StackPanel(); on.Children.Add(Ui.Label("SEARCH INSIDE FILES"));
            on.Children.Add(Ui.Switch("Search inside the text files in the folders below (content: in the search bar)", s.ContentOn, v => { c.SetContentOn(v); Refresh(); }));
            contentLine = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }; on.Children.Add(contentLine);
            var btns = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var upd = Ui.Btn("Update now", "Look for new and changed files now (it also does by itself every 30 minutes)", () => { c.Content.Refresh(); RefreshValues(); }); upd.Margin = new Thickness(0, 0, 8, 0); upd.IsEnabled = s.ContentOn; btns.Children.Add(upd);
            on.Children.Add(btns);
            sp.Children.Add(Ui.Card(on));

            var fl = new StackPanel(); fl.Children.Add(Ui.Label("FOLDERS"));
            if (s.ContentFolders.Count == 0) fl.Children.Add(Ui.Small("None yet. Add the folders whose text files you want to search - a projects folder, your notes, Documents."));
            foreach (var p in s.ContentFolders.ToList())
            {
                var path = p;
                fl.Children.Add(ListRow("folder", path, "Stop reading this folder (its words leave the index at the next update)", () => { c.RemoveContentFolder(path); Refresh(); }));
            }
            var add = Ui.Ghost("Add a folder...", "Pick a folder whose text files are searched", () =>
            {
                string pick; using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Search inside the text files in this folder", ShowNewFolderButton = false }) pick = d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? d.SelectedPath : null;
                if (pick != null) { var err = c.AddContentFolder(pick); if (err != null) MessageBox.Show(this, err, "Hallow Find"); Refresh(); }
            });
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(-10, 6, 0, 0); fl.Children.Add(add);
            var cap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            cap.Children.Add(new TextBlock { Text = "Largest file", VerticalAlignment = VerticalAlignment.Center, Width = 110 });
            var caps = new[] { 256, 1024, 4096 };
            var cb = new ComboBox { Style = Ui.St("Combo"), Width = 160, ItemsSource = new[] { "256 KB", "1 MB", "4 MB" }, SelectedIndex = Math.Max(0, Array.IndexOf(caps, s.ContentMaxKb)) };
            cb.SelectionChanged += (o, e) => c.SetContentMax(caps[Math.Max(0, cb.SelectedIndex)]);
            cap.Children.Add(cb); fl.Children.Add(cap);
            fl.Children.Add(Ui.Small("Read: " + string.Join(" ", PreviewText.Exts.Where(x => x != ".env").OrderBy(x => x)) + ". Never .env files; never node_modules, .git, bin, obj and the like; bigger files are left out."));
            // 1.4: documents
            fl.Children.Add(Ui.Small("Documents: .docx .xlsx .pptx, .odt .ods .odp, the older .doc .xls .ppt (their text, sheets' cells, slides and notes), .rtf, .epub and .pdf (the text of ordinary PDFs - not scanned pages or password-protected files), up to " + DocText.SizeFactor + " times the size above since they're compressed. Read by Hallow Find itself: no macros run, nothing is opened in Office."));
            sp.Children.Add(Ui.Card(fl));
            sp.Children.Add(Note("Built on this PC in Windows' background mode (lowest CPU and disk priority), and it waits while a game or a full-screen app runs; only files that changed are read again. The word index is kept in %LOCALAPPDATA%\\HallowFind\\content.bin, encrypted for your Windows account (DPAPI) - never synced or sent, never over the Hallow pipe. Turning this off deletes it.", "shield-halved", false));
        }

        // ================================================================ 1.4: saved searches
        TextBox savedName, savedQuery; TextBlock savedNote;
        bool Ask(string q) { return Confirm != null ? Confirm(q) : MessageBox.Show(this, q, "Hallow Find", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes; }
        public string AddSaved(string name, string query)
        {
            var err = c.SaveSearch(name, query, null);
            if (err == null) { Refresh(); return null; }
            if (savedNote != null) { savedNote.Text = err; savedNote.Foreground = Pal.B("#FFB060"); }
            return err;
        }
        public bool DeleteSaved(string name)
        {
            if (!Ask("Delete the saved search \"" + name + "\"?\n\nIt's deleted for good - this can't be undone (the files it finds aren't touched).")) return false;
            c.DeleteSaved(name); Refresh(); return true;
        }
        public bool ClearRecentSearches()
        {
            if (!Ask("Forget all your recent searches?\n\nThey're deleted for good - this can't be undone. Saved searches stay.")) return false;
            c.History.ClearSearches(); Refresh(); return true;
        }
        void SavedPage(StackPanel sp)
        {
            H1("Saved searches", "Give a search a name - its words, filters and folder - and run it again in one click. Kept on this PC; pin the ones you use most.", sp);
            var saved = c.History.Saved;
            var ls = new StackPanel(); ls.Children.Add(Ui.Label("SAVED SEARCHES" + (saved.Count > 0 ? "  ·  " + saved.Count : "")));
            if (saved.Count == 0) ls.Children.Add(Ui.Small("None yet. In the search bar, type a search and press Ctrl+S (or the bookmark at the end of the box) - or add one below."));
            foreach (var s in saved) ls.Children.Add(SavedRow(s));
            if (saved.Count > 0) ls.Children.Add(Ui.Small("They show when the search bar is empty (pinned ones first) and when you type their name. Enter runs one."));
            sp.Children.Add(Ui.Card(ls));

            var add = new StackPanel(); add.Children.Add(Ui.Label("ADD ONE"));
            Func<string, string, TextBox> field = (label, tip) =>
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 110 }; DockPanel.SetDock(l, Dock.Left); row.Children.Add(l);
                var tb = new TextBox { Style = Ui.St("Field"), ToolTip = tip }; row.Children.Add(tb);
                add.Children.Add(row); return tb;
            };
            savedName = field("Name", "What to call it - e.g. This month's invoices"); savedName.MaxLength = History.MaxName;
            savedQuery = field("Search", "Exactly what you'd type in the search bar - e.g. ext:pdf invoice dm:month");
            var btns = new DockPanel { Margin = new Thickness(110, 2, 0, 0) };
            var save = Ui.Btn("Save", "Save this search", () => AddSaved(savedName.Text, savedQuery.Text)); save.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(save, Dock.Left); btns.Children.Add(save);
            savedNote = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Text = "Filters work too: ext:, size:, dm:, in:, folder:, content: ..." };
            btns.Children.Add(savedNote);
            add.Children.Add(btns);
            sp.Children.Add(Ui.Card(add));

            var rc = new StackPanel(); rc.Children.Add(Ui.Label("RECENT SEARCHES"));
            if (!c.S.RememberSearches) rc.Children.Add(Ui.Small("Off - switch \"Remember my searches\" on in Settings."));
            else
            {
                var recent = c.History.RecentSearches(History.MaxSearches);
                if (recent.Count == 0) rc.Children.Add(Ui.Small("None yet. A search goes here when you open one of its results."));
                foreach (var x in recent)
                {
                    var item = x;
                    var row = ListRow("clock-rotate-left", item.Text + (item.Scope == null ? "" : "   (in " + Path.GetFileName(item.Scope) + ")"), "Forget this search", () => { c.History.ForgetSearch(item.Text, item.Scope); Refresh(); });
                    var dock = row.Child as DockPanel;
                    if (dock != null)
                    {
                        var keep = Ui.GhostIcon("bookmark", "Save it - fills in the fields above", () => { if (savedQuery != null) { savedQuery.Text = item.Text; savedName.Text = item.Text.Length > History.MaxName ? item.Text.Substring(0, History.MaxName) : item.Text; savedName.Focus(); savedName.SelectAll(); } });
                        keep.Opacity = 0; keep.Tag = "Remove"; DockPanel.SetDock(keep, Dock.Right); dock.Children.Insert(1, keep);
                        Action show = () => keep.Opacity = row.IsMouseOver || row.IsKeyboardFocusWithin ? 1 : 0;
                        row.MouseEnter += (s, e) => show(); row.MouseLeave += (s, e) => show(); row.IsKeyboardFocusWithinChanged += (s, e) => show();
                    }
                    rc.Children.Add(row);
                }
                var clr = Ui.Ghost("Clear recent searches", "Forget them all (asks first)", () => ClearRecentSearches()); clr.HorizontalAlignment = HorizontalAlignment.Left; clr.Margin = new Thickness(-10, 6, 0, 0); clr.IsEnabled = recent.Count > 0;
                rc.Children.Add(clr);
            }
            sp.Children.Add(Ui.Card(rc));
            sp.Children.Add(Note("Saved and recent searches are kept only on this PC, next to the index (%LOCALAPPDATA%\\HallowFind\\history.json) - never synced, never over the Hallow pipe (other Hallow apps only see how many you've saved).", "shield-halved", false));
        }
        // a saved search: its name, the search under it; Run, Pin and Delete show under the mouse (and with the keyboard)
        Border SavedRow(SavedSearch s)
        {
            var row = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 2, 5), Margin = new Thickness(-8, 0, -8, 0), Background = Brushes.Transparent, MinHeight = 44, Tag = "row" };
            var line = new DockPanel();
            var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
            var run = Ui.GhostIcon("magnifying-glass", "Run it in the search bar", () => c.RunSaved(s));
            var pin = Ui.GhostIcon("thumbtack", s.Pinned ? "Unpin" : "Pin to the top", () => { c.PinSaved(s.Name); Refresh(); });
            var del = Ui.GhostIcon("trash-can", "Delete this saved search (asks first)", () => DeleteSaved(s.Name));
            acts.Children.Add(run); acts.Children.Add(pin); acts.Children.Add(del);
            DockPanel.SetDock(acts, Dock.Right); line.Children.Add(acts);
            var ic = Icons.Make(s.Pinned ? "thumbtack" : "bookmark", 13, s.Pinned ? Accent.Brush : Ui.Res("Muted")); ic.Margin = new Thickness(0, 0, 12, 0); ic.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(ic, Dock.Left); line.Children.Add(ic);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = s.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            int cnt = c.Searcher.SavedCount(s);   // 1.6
            var sub = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = s.Query };
            if (cnt >= 0) sub.Inlines.Add(new System.Windows.Documents.Run(Searcher.CountText(cnt) + "  ·  "));   // in the normal font; the search itself in the code font
            sub.Inlines.Add(new System.Windows.Documents.Run(s.Query + (s.Scope == null ? "" : "   ·   in " + s.Scope)) { FontFamily = new FontFamily("Cascadia Mono, Consolas") });
            texts.Children.Add(sub);
            line.Children.Add(texts);
            row.Child = line;
            Action show = () => { bool on = row.IsMouseOver || row.IsKeyboardFocusWithin; row.Background = on ? Ui.Res("PanelHi") : Brushes.Transparent; acts.Opacity = on ? 1 : 0; };
            row.MouseEnter += (o, e) => show(); row.MouseLeave += (o, e) => show(); row.IsKeyboardFocusWithinChanged += (o, e) => show();
            row.MouseLeftButtonUp += (o, e) => { if (e.ClickCount == 1 && !(e.OriginalSource is DependencyObject && FindButton((DependencyObject)e.OriginalSource, row))) c.RunSaved(s); };
            return row;
        }
        static bool FindButton(DependencyObject d, DependencyObject stop) { while (d != null && d != stop) { if (d is ButtonBase) return true; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); } return false; }
        // --snap: a row's actions as they look under the mouse
        public void SnapHoverFirstSaved()
        {
            var sp = body == null ? null : body.Content as StackPanel; if (sp == null) return;
            var card = sp.Children.OfType<Border>().FirstOrDefault(); var inner = card == null ? null : card.Child as StackPanel; if (inner == null) return;
            var row = inner.Children.OfType<Border>().FirstOrDefault(b => (b.Tag as string) == "row"); if (row == null) return;
            row.Background = Ui.Res("PanelHi"); var d = row.Child as DockPanel; if (d != null) foreach (var x in d.Children.OfType<StackPanel>()) x.Opacity = 1;
        }

        // ================================================================ settings
        void SettingsPage(StackPanel sp)
        {
            H1("Settings", null, sp);
            var s = c.S;
            var hk = new StackPanel(); hk.Children.Add(Ui.Label("SEARCH BAR"));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock { Text = "Hotkey", VerticalAlignment = VerticalAlignment.Center, Width = 110 });
            keyBox = new TextBox { Style = Ui.St("Field"), IsReadOnly = true, Cursor = Cursors.Hand, Width = 200, ToolTip = "Click, then press the keys" };
            Recorder(keyBox); row.Children.Add(keyBox);
            var def = Ui.Ghost("Use the default", "Alt+Space (or Ctrl+Alt+Space when another app holds Alt+Space)", () => { c.SetHotkey(null); FillKey(); }); def.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(def);
            hk.Children.Add(row);
            keyNote = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(110, 2, 0, 4) }; hk.Children.Add(keyNote);
            hk.Children.Add(Ui.Small("Click the box and press the keys you want; Backspace = no hotkey. Windows' own Win+ keys are refused. The tray icon (or Hallow Hub's) also opens the search bar."));
            hk.Children.Add(Ui.Switch("Show a preview of the selected file on the right (Ctrl+P in the search bar)", s.Preview, v => { s.Preview = v; s.Save(); c.ApplyPreview(); }));
            hk.Children.Add(Ui.Small("Off by default to keep the bar fast. Only the selected file is read: a thumbnail for pictures, videos and PDFs (Windows' own), the first lines of text files, size and dates."));
            // 1.2: recent files / frequent folders / pins
            hk.Children.Add(Ui.Switch("Remember the files and folders I open from the search bar (\"Recent files\" and \"Frequent folders\" when the box is empty)", s.RememberOpened, v => { s.RememberOpened = v; s.Save(); c.WriteStatus(false); }));
            var hr = new WrapPanel { Margin = new Thickness(-10, 2, 0, 0) };
            var clr = Ui.Ghost("Clear the history", "Forget the files and folders opened from the search bar (pins stay)", () => { c.History.ClearOpened(); MessageBox.Show(this, "Done - recent files and frequent folders are forgotten.", "Hallow Find"); }); clr.Margin = new Thickness(0, 0, 8, 0); hr.Children.Add(clr);
            var pins = c.History.Pins.Count;
            var unp = Ui.Ghost("Unpin all (" + pins + ")", "Remove every pin", () => { foreach (var p in c.History.Pins) c.History.Data.Pins.Remove(c.History.Data.Pins.First(x => x.Key == p.Key)); c.History.Save(); Refresh(); }); unp.IsEnabled = pins > 0; hr.Children.Add(unp);
            hk.Children.Add(hr);
            // 1.4: recent searches
            hk.Children.Add(Ui.Switch("Remember my searches (\"Recent searches\" when the box is empty - a search counts when you open one of its results)", s.RememberSearches, v => { s.RememberSearches = v; s.Save(); c.WriteStatus(false); }));
            hk.Children.Add(Ui.Small("Saved searches always stay - manage them on the Saved searches page."));
            hk.Children.Add(Ui.Small("Kept only on this PC, next to the index (%LOCALAPPDATA%\\HallowFind\\history.json). Recent files are topped up with the newest files in Desktop, Documents and Downloads from the index. Pin any file, folder, app or settings page with Ctrl+Shift+P (or right-click) - pins come first."));
            sp.Children.Add(Ui.Card(hk));
            FillKey();

            var web = new StackPanel(); web.Children.Add(Ui.Label("WEB SEARCH"));
            var wr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            wr.Children.Add(new TextBlock { Text = "Search engine", VerticalAlignment = VerticalAlignment.Center, Width = 110 });
            var names = Web.Order.Select(Web.Name).ToList();
            var cb = new ComboBox { Style = Ui.St("Combo"), Width = 200, ItemsSource = names, SelectedIndex = Math.Max(0, Array.IndexOf(Web.Order, s.Engine)) };
            cb.SelectionChanged += (o, e) => { s.Engine = Web.Order[Math.Max(0, cb.SelectedIndex)]; s.Save(); };
            wr.Children.Add(cb); web.Children.Add(wr);
            web.Children.Add(Ui.Switch("End every search with \"Search the web for ...\"", s.WebFallback, v => { s.WebFallback = v; s.Save(); }));
            web.Children.Add(Ui.Small("Shortcuts: g (Google), ddg (DuckDuckGo), b (Bing), br (Brave), ? (your engine) - for example \"g weather\". Nothing is sent anywhere until you press Enter; it opens in your default browser."));
            sp.Children.Add(Ui.Card(web));

            var lk = new StackPanel(); lk.Children.Add(Ui.Label("LOOK AND HALLOW FAMILY"));
            var lr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            lr.Children.Add(new TextBlock { Text = "Light or dark", VerticalAlignment = VerticalAlignment.Center, Width = 110 });
            var looks = new[] { Look.Follow, Look.Light, Look.Dark };
            var lc = new ComboBox { Style = Ui.St("Combo"), Width = 230, ItemsSource = new[] { "Same as Hallow (theme.json)", "Light", "Dark" }, SelectedIndex = Math.Max(0, Array.IndexOf(looks, s.Look)) };
            lc.SelectionChanged += (o, e) => { s.Look = looks[lc.SelectedIndex]; s.Save(); Dispatcher.BeginInvoke(new Action(() => c.ApplyLook(true))); };
            lr.Children.Add(lc); lk.Children.Add(lr);
            lk.Children.Add(Ui.Switch("Use the Hallow accent colour (from Hallow Toolkit)", s.UseHallowAccent, v => { s.UseHallowAccent = v; s.Save(); Dispatcher.BeginInvoke(new Action(() => c.ApplyLook(true))); }));
            lk.Children.Add(Ui.Switch("Use the Hallow icon (when Hallow Hub runs, Find is in its tray menu instead of having its own icon)", s.UseHallowIcon, v => { s.UseHallowIcon = v; s.Save(); }));
            sp.Children.Add(Ui.Card(lk));

            var ab = new StackPanel(); ab.Children.Add(Ui.Label("ABOUT"));
            ab.Children.Add(Ui.Small("Hallow Find " + Program.Version + ".  " + (c.UpdateText ?? "Checks GitHub for updates once a day and always asks before installing.")));
            var br = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var up = Ui.Btn("Check for updates", "Looks for a newer version on GitHub (asks before installing)", () => { if (c.HasUpdate) c.InstallUpdate(this); else { c.CheckForUpdate(true); Refresh(); } }); up.Margin = new Thickness(0, 0, 8, 0); br.Children.Add(up);
            var cr = Ui.Ghost("Crash reports", "Reports stay on this PC", () => { try { Directory.CreateDirectory(Crash.Dir); c.OpenFolder(Crash.Dir); } catch { } }); cr.Margin = new Thickness(0, 0, 8, 0); br.Children.Add(cr);
            br.Children.Add(Ui.Ghost("Quit", "Close Hallow Find (the index is saved first)", () => c.Quit()));
            ab.Children.Add(br);
            ab.Children.Add(Ui.Small("Everything stays on this PC. Other Hallow apps see counts and states, never file names, paths or what you search for. Icons: Font Awesome Free (CC BY 4.0)."));
            sp.Children.Add(Ui.Card(ab));
        }
        void FillKey()
        {
            if (keyBox == null || keyNote == null) return;
            if (!keyBox.IsKeyboardFocused) keyBox.Text = string.IsNullOrEmpty(c.HotkeyActive) ? (c.S.Hotkey == "" ? "(none)" : "(not working)") : c.HotkeyActive;
            var p = c.HotkeyProblem;
            keyNote.Text = p ?? (c.S.Hotkey == null ? "The default. Press it anywhere to search." : "");
            keyNote.Foreground = p != null ? Pal.B("#FFB060") : Ui.Res("Muted");
        }
        void Recorder(TextBox box)
        {
            box.GotKeyboardFocus += (s, e) => { c.SuspendHotkey(); box.Text = "Press the keys..."; };
            box.LostKeyboardFocus += (s, e) => { c.ApplyHotkey(); FillKey(); };
            box.PreviewKeyDown += (s, e) =>
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Tab) return;
                e.Handled = true;
                if (key == Key.Escape) { Keyboard.ClearFocus(); FocusManager.SetFocusedElement(this, this); return; }
                if (key == Key.Back || key == Key.Delete) { c.S.Hotkey = ""; c.S.Save(); box.Text = "(none)"; return; }
                var hk = Hotkey.FromKey(key, Keyboard.Modifiers);
                if (hk.IsNone) return;
                var why = Hotkeys.Refuse(hk) ?? Hotkeys.FamilyClash(hk.ToString());
                if (why != null) { keyNote.Text = why; keyNote.Foreground = Pal.B("#FFB060"); return; }
                c.S.Hotkey = hk.ToString(); c.S.Save(); box.Text = hk.ToString(); keyNote.Text = "";
            };
        }

        // ================================================================ tips
        void TipsPage(StackPanel sp)
        {
            H1("Search tips", "Type in the search bar - results appear as you type.", sp);
            Func<string, string[][], Border> table = (label, rowsData) =>
            {
                var p = new StackPanel(); p.Children.Add(Ui.Label(label));
                var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                int r = 0;
                foreach (var row in rowsData)
                {
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var a = new TextBlock { Text = row[0], FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Margin = new Thickness(0, 3, 12, 3), TextWrapping = TextWrapping.Wrap };
                    var b = new TextBlock { Text = row[1], FontSize = 12, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap };
                    Grid.SetRow(a, r); Grid.SetRow(b, r); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b); r++;
                }
                p.Children.Add(g); return Ui.Card(p);
            };
            sp.Children.Add(table("FILES", new[] {
                new[] { "tax 2025", "both words in the name, any order, any case" },
                new[] { "\"tax return\"", "these words together" },
                new[] { "invoice -draft", "leave names with \"draft\" out" },
                new[] { "rep*rt   img_20??", "1.5: wildcards inside a word - * any letters (or none), ? exactly one" },
                new[] { "*.psd   ext:pdf;docx", "only these file types" },
                new[] { "folder:   file:", "only folders / only files" },
                new[] { "in:projects readme", "inside a folder whose path has \"projects\"" },
                new[] { "path:src\\main   src\\app.cs", "anywhere in the full path" },
                new[] { "size:>100mb   size:<1kb", "bigger / smaller than (1 KB = 1024 bytes)" },
                new[] { "size:10mb..1gb   size:huge", "between; or empty, tiny, small, medium, large, huge, gigantic" },
                new[] { "folder: size:>1gb", "1.5: folders by everything in them (folder rows show that size too)" },
                new[] { "modified:today   dm:week", "today, yesterday, week, month, year" },
                new[] { "modified:>2025-01-01   dm:2024", "after a date; a year; a month (2025-03)" },
                new[] { "regex:^img_\\d{4}   regex:\"a b\"", "a regular expression on the name (any case; quote it when it has spaces). Stopped after 2 s" },
                new[] { "HallowFind.exe --in \"<folder>\"", "the search bar for just that folder (Hallow Files' \"Open in Hallow Find\"); Backspace searches everywhere" },
                new[] { "content: invoice 2025", "1.2: inside the text files of the folders you picked (Inside files page) - every word, the last one may be the start of a word" },
                new[] { "content: \"total due\" -draft ext:pdf", "1.7: exactly these words in this order, without files that have \"draft\", only PDFs" } }));
            sp.Children.Add(table("EVERYTHING ELSE", new[] {
                new[] { "= 2 * (3 + 4)^2", "a sum (Enter copies the answer); \"=\" only shows the calculator" },
                new[] { "200 + 15%   15% of 80", "percentages" },
                new[] { "sqrt 2   sin 30   log 1000", "functions (degrees for sin / cos / tan)" },
                new[] { "10 km to mi   5 gb in mb", "units: KB-TB, mm-km, in, ft, yd, mi, g, kg, lb, oz, °C, °F, K, L, ml, gal, km/h, mph" },
                new[] { "g weather   ddg   b   br   ?", "the web (Google, DuckDuckGo, Bing, Brave, your engine)" },
                new[] { "bluetooth   display   update", "Windows settings pages" },
                new[] { "> night", "commands from the running Hallow apps (the ones in Hallow Hub's menu)" } }));
            sp.Children.Add(table("KEYS", new[] {
                new[] { "↑ ↓   Page Up / Down", "move" },
                new[] { "Tab   Shift+Tab", "next / previous group" },
                new[] { "Enter", "open (run an app, open a file, copy a sum)" },
                new[] { "Ctrl+Enter", "open the folder it's in" },
                new[] { "Ctrl+C   Ctrl+Shift+C", "copy the file (paste it in Explorer) / copy the path" },
                new[] { "Alt+Enter", "Properties" },
                new[] { "Delete", "move it to the Recycle Bin (asks first; the caret must be at the end of the box)" },
                new[] { "right-click   menu key", "Open with..., Open in Hallow Files and the rest" },
                new[] { "Ctrl+P", "show / hide the preview pane" },
                new[] { "Ctrl+Shift+P", "pin the result to the top (again: unpin) - pins come first, also when the box is empty" },
                new[] { "Ctrl+S", "save the search under a name (Saved searches) - Enter on a saved or recent search runs it again" },
                new[] { "Esc", "close" } }));
        }
    }
}
