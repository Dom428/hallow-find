// Hallow Find - the search bar: opens centred on the monitor the mouse is on, keyboard first. Type; Up / Down move; Tab / Shift+Tab
// jump between groups; Enter opens (copies for a sum); Ctrl+Enter opens the containing folder; Esc (or clicking elsewhere) closes.
// On a file or folder: Ctrl+C copies the file, Ctrl+Shift+C its path, Alt+Enter shows Properties, Delete (with the caret at the end
// of the box) moves it to the Recycle Bin after asking, right-click / the menu key opens the rest (Open with..., Open in Hallow Files).
// Ctrl+P shows / hides the preview pane. "--in <folder>" opens it scoped to one folder (a chip in the box; Backspace on an empty box
// or the chip's x removes it). Searching runs off the UI thread, newest text wins.
// 1.6: F2 renames (a strip under the box, IFileOperation, undoable), Ctrl+T opens a terminal there; Ctrl+click / Shift+click /
// Shift+Up / Down pick several file rows, and Enter, Ctrl+Enter, Ctrl+C, Ctrl+Shift+C, Delete and the menu then work on all of them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace HallowFind
{
    public class SearchPopup : Window
    {
        public const double W = 720, Pad = 18, PreviewW = 300;
        public Func<string, string, SearchResults> Search;  // (text, scope folder or null) - may run on a worker thread
        public Func<Result, bool, string> Pick;             // (result, containing folder) -> error text or null
        public Func<Result, string> CopyPath;
        public Func<Result, string, string> Act;            // (result, copyfile | properties | openwith | recycle | files) -> error or null
        public Func<string, bool> Confirm;                  // asks a yes / no question (null = a message box)
        public Func<bool> FilesInstalled = () => false;     // "Open in Hallow Files" is offered
        public Func<Result, ImageSource> IconFor;            // shell icons (null in --snap / tests)
        public Func<string[]> Status;                        // { icon, text } for the footer
        public Func<string, int> FolderItems;               // the preview pane: entries in a folder (from the index)
        public PreviewLoader Previews = new PreviewLoader();
        public Action<bool> PreviewChanged;                  // Ctrl+P (the setting is saved)
        public Func<Result, string> TogglePin;               // 1.2: Ctrl+Shift+P / the menu: pin to the top or unpin (-> a short message)
        public Func<Result, bool> IsPinned = r => false;
        // 1.4: saved and recent searches
        public Action<string, string> NoteSearch;            // (text, scope): a result of this search was opened
        public Func<string, string, string, string> SaveSearch; // (name, text, scope) -> error or null
        public Func<string, string> DeleteSaved, PinSaved;   // (name) -> a short message
        public Action<string> UsedSaved;                     // (name): it was run
        public Action<string, string> ForgetSearch;          // (text, scope): off the recent list
        public bool Sync;                                    // --snap / tests: search (and preview) on the UI thread
        public Action Opened;
        public Action<string> Failed, Done;                  // an action went wrong / worked (a short notice)
        // 1.6: rename (F2), a terminal in the folder, several results at once
        public Func<Result, string, string> RenameTo;        // (result, new name) -> error or null
        public Func<Result, string, string> RenameCheck;     // (result, new name) -> why not, or null (checked while you type)
        public Func<List<Result>, string, string> ActMany;   // (results, open | folders | copyfiles | copypaths | recycle) -> error or null

        readonly TextBox box = new TextBox();
        readonly TextBlock placeholder = new TextBlock(), status = new TextBlock(), problems = new TextBlock();
        readonly StackPanel list = new StackPanel();
        readonly WrapPanel pills = new WrapPanel();
        readonly ScrollViewer sv = new ScrollViewer();
        readonly Border statusIconHost = new Border(), scopeChip = new Border(), previewHost = new Border();
        readonly Border saveBar = new Border { Visibility = Visibility.Collapsed };   // 1.4: "Save this search as [name]"
        readonly TextBox saveName = new TextBox();
        readonly TextBlock saveError = new TextBlock();
        readonly Border renameBar = new Border { Visibility = Visibility.Collapsed };   // 1.6: "Rename to [name]"
        readonly TextBox renameName = new TextBox();
        readonly TextBlock renameMsg = new TextBlock();
        Result renaming;
        TextBlock footKeys;
        const string FootKeys = "↑↓ move  ·  Tab group  ·  Ctrl+Enter folder  ·  Ctrl+P preview  ·  Ctrl+S save";
        const string FootKeysMany = "Enter open all  ·  Ctrl+Enter folders  ·  Ctrl+C copy  ·  Ctrl+Shift+C paths  ·  Del Recycle Bin  ·  Esc";
        readonly SortedSet<int> marked = new SortedSet<int>(); int anchor = -1;   // 1.6: rows picked with Ctrl / Shift
        Button saveButton; string saveQuery, saveScope;
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        List<Result> items = new List<Result>();
        readonly List<Border> rows = new List<Border>();
        public SearchResults Last;
        int sel = -1, seq, previewSeq;
        bool hiding, modal, previewOn;
        string scope;
        public PreviewInfo LastPreview;                      // tests / snaps: what the pane shows now

        public SearchPopup()
        {
            Title = "Hallow Find"; Width = W + 2 * Pad; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = true;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5; Foreground = Ui.Res("Text");
            try { Icon = Program.AppIcon(); } catch { }
            Content = Build();
            box.TextChanged += (s, e) => { placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (saveButton != null) saveButton.Visibility = box.Text.Trim().Length == 0 ? Visibility.Collapsed : Visibility.Visible; Run(); };
            PreviewKeyDown += Keys;
            Deactivated += (s, e) => { if (!Snap.On && !modal) HideNow(); };
            tick.Tick += (s, e) => UpdateStatus();
            Closed += (s, e) => { try { Previews.Dispose(); } catch { } };
        }
        public void Rebuild() { var t = box.Text; Content = Build(); box.Text = t; Run(); }

        // ---- the preview pane (Ctrl+P)
        public bool PreviewOn
        {
            get { return previewOn; }
            set { if (previewOn == value) return; previewOn = value; Width = W + 2 * Pad + (value ? PreviewW : 0); Rebuild(); if (PreviewChanged != null) PreviewChanged(value); }
        }
        public void SetPreviewQuietly(bool on) { previewOn = on; Width = W + 2 * Pad + (on ? PreviewW : 0); }

        // ---- the folder scope (--in)
        public string Scope
        {
            get { return scope; }
            set { scope = string.IsNullOrEmpty(value) ? null : value.TrimEnd('\\'); FillScopeChip(); Run(); }
        }

        FrameworkElement Build()
        {
            // 1.3 (the Hallow Hub 2.28 look): one calm card - a hairline edge, a soft shadow, no lines inside; the box, the filters as
            // quiet pills, the results, a slim footer on the panel colour
            var card = new Border { Background = Ui.Res("Bg"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(Pad),
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = Look.IsLight ? 0.14 : 0.45, Color = Colors.Black } };
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // the box (with the scope chip in front of it)
            var top = new Grid { Margin = new Thickness(20, 14, 18, 6) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) }); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition());
            var mag = Icons.Make("magnifying-glass", 18, Ui.Res("Muted")); mag.VerticalAlignment = VerticalAlignment.Center; mag.HorizontalAlignment = HorizontalAlignment.Left; top.Children.Add(mag);
            var scp = scopeChip.Parent as Panel; if (scp != null) scp.Children.Remove(scopeChip);
            Grid.SetColumn(scopeChip, 1); top.Children.Add(scopeChip); FillScopeChip();
            var field = new Grid(); Grid.SetColumn(field, 2); top.Children.Add(field);
            placeholder.FontSize = 19; placeholder.Foreground = Ui.Res("Muted"); placeholder.VerticalAlignment = VerticalAlignment.Center; placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(3, 0, 0, 0);
            var oldParent = box.Parent as Panel; if (oldParent != null) oldParent.Children.Remove(box);
            box.FontSize = 19; box.Background = Brushes.Transparent; box.BorderThickness = new Thickness(0); box.Foreground = Ui.Res("Text"); box.CaretBrush = Accent.Brush;
            box.VerticalContentAlignment = VerticalAlignment.Center; box.Padding = new Thickness(0); box.Height = 32;
            box.Template = BareBox();
            var pp = placeholder.Parent as Panel; if (pp != null) pp.Children.Remove(placeholder);
            field.Children.Add(placeholder); field.Children.Add(box);
            // 1.4: save this search (Ctrl+S) - a quiet bookmark at the end of the box while there's text
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            saveButton = Ui.GhostIcon("bookmark", "Save this search (Ctrl+S)", () => ShowSaveBar(box.Text, scope));
            saveButton.VerticalAlignment = VerticalAlignment.Center; saveButton.Visibility = box.Text.Trim().Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(saveButton, 3); top.Children.Add(saveButton);
            var head = new StackPanel(); head.Children.Add(top); head.Children.Add(BuildSaveBar()); head.Children.Add(BuildRenameBar());
            g.Children.Add(head);
            // the filters, as quiet pills (they add or remove the same filter words you can type)
            var pp2 = pills.Parent as Panel; if (pp2 != null) pp2.Children.Remove(pills);
            pills.Children.Clear(); pills.Margin = new Thickness(14, 0, 14, 6);
            foreach (var f in Filters)
            {
                var def = f;
                var t = new SwitchToggle { Content = def[0], Style = Ui.St("Pill"), Margin = new Thickness(0, 0, 4, 0), Tag = def[1], ToolTip = def[1] };
                t.Click += (s, e) => { ToggleFilter(def); box.Focus(); };
                pills.Children.Add(t);
            }
            Grid.SetRow(pills, 1); g.Children.Add(pills);
            SyncPills();
            // results (and the preview pane beside them)
            var lp = list.Parent as ContentControl; if (lp != null) lp.Content = null;
            var sp = sv.Parent as Panel; if (sp != null) sp.Children.Remove(sv);
            sv.Content = list; sv.MaxHeight = 560; sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; sv.Focusable = false;
            list.Margin = new Thickness(8, 6, 8, 6);
            var mid = new Grid();
            mid.ColumnDefinitions.Add(new ColumnDefinition()); mid.ColumnDefinitions.Add(new ColumnDefinition { Width = previewOn ? new GridLength(PreviewW) : new GridLength(0) });
            mid.Children.Add(sv);
            var php = previewHost.Parent as Panel; if (php != null) php.Children.Remove(previewHost);
            previewHost.Background = Ui.Res("Panel"); previewHost.CornerRadius = new CornerRadius(8); previewHost.Margin = new Thickness(0, 6, 10, 8); previewHost.Padding = new Thickness(14, 12, 14, 12);
            previewHost.Visibility = previewOn ? Visibility.Visible : Visibility.Collapsed; previewHost.MinHeight = previewOn ? 300 : 0;
            Grid.SetColumn(previewHost, 1); mid.Children.Add(previewHost);
            Grid.SetRow(mid, 2); g.Children.Add(mid);
            // footer
            var foot = new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(0, 0, 9, 9), Padding = new Thickness(18, 7, 18, 8) };
            var fd = new DockPanel { LastChildFill = true };
            var keys = footKeys = new TextBlock { Text = FootKeys, FontSize = 11, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(keys, Dock.Right); fd.Children.Add(keys);
            var stp = status.Parent as Panel; if (stp != null) stp.Children.Remove(status);
            var sip = statusIconHost.Parent as Panel; if (sip != null) sip.Children.Remove(statusIconHost);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            statusIconHost.Margin = new Thickness(0, 0, 8, 0); statusIconHost.VerticalAlignment = VerticalAlignment.Center;
            status.FontSize = 11.5; status.Foreground = Ui.Res("Muted"); status.VerticalAlignment = VerticalAlignment.Center; status.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(statusIconHost); left.Children.Add(status);
            fd.Children.Add(left);
            var fs = new StackPanel();
            var prp = problems.Parent as Panel; if (prp != null) prp.Children.Remove(problems);
            problems.FontSize = 11.5; problems.Foreground = Pal.B("#FFB060"); problems.TextWrapping = TextWrapping.Wrap; problems.Margin = new Thickness(0, 0, 0, 4); problems.Visibility = Visibility.Collapsed;
            fs.Children.Add(problems); fs.Children.Add(fd);
            foot.Child = fs;
            Grid.SetRow(foot, 3); g.Children.Add(foot);
            card.Child = g;
            UpdateStatus();
            ShowPreview(LastPreview, Selected);
            return card;
        }
        // ---- 1.4: the save strip under the box - "Save as [name]  Cancel  Save"; Enter saves, Esc puts it away
        FrameworkElement BuildSaveBar()
        {
            var sbp = saveBar.Parent as Panel; if (sbp != null) sbp.Children.Remove(saveBar);
            saveBar.Background = Ui.Res("Panel"); saveBar.CornerRadius = new CornerRadius(8); saveBar.Margin = new Thickness(14, 2, 14, 8); saveBar.Padding = new Thickness(12, 8, 8, 8);
            var sp = new StackPanel();
            var d = new DockPanel();
            var lbl = new TextBlock { Text = "Save as", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(lbl, Dock.Left); d.Children.Add(lbl);
            var ok = new Button { Content = "Save", Style = Ui.St("Accent"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Save this search (Enter)" };
            ok.Click += (s, e) => CommitSave();
            DockPanel.SetDock(ok, Dock.Right); d.Children.Add(ok);
            var no = Ui.Ghost("Cancel", "Don't save (Esc)", () => CancelSave()); no.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(no, Dock.Right); d.Children.Add(no);
            var np = saveName.Parent as Panel; if (np != null) np.Children.Remove(saveName);
            saveName.Style = Ui.St("Field"); saveName.MaxLength = History.MaxName; saveName.ToolTip = "A name for this search";
            d.Children.Add(saveName);
            sp.Children.Add(d);
            var ep = saveError.Parent as Panel; if (ep != null) ep.Children.Remove(saveError);
            saveError.FontSize = 11.5; saveError.TextWrapping = TextWrapping.Wrap; saveError.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(saveError);
            saveBar.Child = sp;
            return saveBar;
        }
        public bool SaveBarOpen { get { return saveBar.Visibility == Visibility.Visible; } }
        public string SaveName { get { return saveName.Text; } set { saveName.Text = value ?? ""; } }
        public string SaveMessage { get { return saveError.Text; } }
        // opens the strip for this text (and folder); the name starts as the text itself, selected so typing replaces it
        public void ShowSaveBar(string text, string folder)
        {
            text = (text ?? "").Trim(); if (text.Length == 0 || SaveSearch == null) return;
            saveQuery = text; saveScope = folder;
            saveName.Text = text.Length > History.MaxName ? text.Substring(0, History.MaxName).Trim() : text;
            saveError.Text = (folder == null ? "" : "In " + System.IO.Path.GetFileName(folder) + "  ·  ") + "Runs \"" + text + "\" again from the empty bar, Settings > Saved searches, or by typing its name.";
            saveError.Foreground = Ui.Res("Muted");
            saveBar.Visibility = Visibility.Visible;
            saveName.Focus(); Keyboard.Focus(saveName); saveName.SelectAll();
        }
        public string CommitSave()
        {
            if (SaveSearch == null || saveQuery == null) return "Nothing to save.";
            var err = SaveSearch(saveName.Text, saveQuery, saveScope);
            if (err != null) { saveError.Text = err; saveError.Foreground = Pal.B("#FFB060"); return err; }
            var name = saveName.Text.Trim();
            CancelSave();
            if (Done != null) Done("Saved \"" + name + "\"");
            Run(); return null;
        }
        public void CancelSave() { saveBar.Visibility = Visibility.Collapsed; saveQuery = null; box.Focus(); Keyboard.Focus(box); }

        // ---- 1.6: the rename strip (F2) - "Rename to [name]  Cancel  Rename"; the name is checked as you type, Enter renames, Esc doesn't
        FrameworkElement BuildRenameBar()
        {
            var rbp = renameBar.Parent as Panel; if (rbp != null) rbp.Children.Remove(renameBar);
            renameBar.Background = Ui.Res("Panel"); renameBar.CornerRadius = new CornerRadius(8); renameBar.Margin = new Thickness(14, 2, 14, 8); renameBar.Padding = new Thickness(12, 8, 8, 8);
            var sp = new StackPanel();
            var d = new DockPanel();
            var lbl = new TextBlock { Text = "Rename to", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(lbl, Dock.Left); d.Children.Add(lbl);
            var ok = new Button { Content = "Rename", Style = Ui.St("Accent"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Rename it (Enter)" };
            ok.Click += (s, e) => CommitRename();
            DockPanel.SetDock(ok, Dock.Right); d.Children.Add(ok);
            var no = Ui.Ghost("Cancel", "Keep the name (Esc)", () => CancelRename()); no.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(no, Dock.Right); d.Children.Add(no);
            var np = renameName.Parent as Panel; if (np != null) np.Children.Remove(renameName);
            renameName.Style = Ui.St("Field"); renameName.MaxLength = 255; renameName.ToolTip = "The new name";
            renameName.TextChanged -= RenameTyped; renameName.TextChanged += RenameTyped;
            d.Children.Add(renameName);
            sp.Children.Add(d);
            var mp = renameMsg.Parent as Panel; if (mp != null) mp.Children.Remove(renameMsg);
            renameMsg.FontSize = 11.5; renameMsg.TextWrapping = TextWrapping.Wrap; renameMsg.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(renameMsg);
            renameBar.Child = sp;
            return renameBar;
        }
        public bool RenameBarOpen { get { return renameBar.Visibility == Visibility.Visible; } }
        public string RenameName { get { return renameName.Text; } set { renameName.Text = value ?? ""; } }
        public string RenameMessage { get { return renameMsg.Text; } }
        string RenameHelp() { var folder = renaming == null ? null : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(renaming.Path.TrimEnd('\\')) ?? ""); return (string.IsNullOrEmpty(folder) ? "" : "In " + folder + "  ·  ") + "File Explorer's Undo (Ctrl+Z) puts the old name back."; }
        void RenameTyped(object s, TextChangedEventArgs e)
        {
            if (renaming == null) return;
            var why = RenameCheck == null || renameName.Text == renaming.Title ? null : RenameCheck(renaming, renameName.Text);
            renameMsg.Text = why ?? RenameHelp(); renameMsg.Foreground = why == null ? Ui.Res("Muted") : Pal.B("#FFB060");
        }
        // opens the strip for the selected file or folder; the name is selected without its extension, so typing keeps ".pdf"
        public void ShowRenameBar()
        {
            var r = Selected; if (!IsFile(r) || RenameTo == null) return;
            if (marked.Count > 1) { if (Failed != null) Failed("Rename works on one file or folder at a time."); return; }
            if (SaveBarOpen) CancelSave();
            renaming = r; renameName.Text = r.Title;
            renameMsg.Text = RenameHelp(); renameMsg.Foreground = Ui.Res("Muted");
            renameBar.Visibility = Visibility.Visible;
            renameName.Focus(); Keyboard.Focus(renameName);
            int dot = r.IsDir ? -1 : r.Title.LastIndexOf('.');
            if (dot > 0) renameName.Select(0, dot); else renameName.SelectAll();
        }
        public string CommitRename()
        {
            if (RenameTo == null || renaming == null) return "Nothing to rename.";
            var name = renameName.Text;
            var err = RenameTo(renaming, name);
            if (err != null) { renameMsg.Text = err; renameMsg.Foreground = Pal.B("#FFB060"); return err; }
            CancelRename();
            if (Done != null) Done("Renamed to \"" + name + "\"");
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Sync ? 1 : 700) }; t.Tick += (s, e) => { t.Stop(); Run(); }; t.Start();
            return null;
        }
        public void CancelRename() { renameBar.Visibility = Visibility.Collapsed; renaming = null; box.Focus(); Keyboard.Focus(box); }

        // ---- 1.6: several results at once. Ctrl+click adds / takes out a file row, Shift+click or Shift+Up / Down picks a run of them;
        // Enter, Ctrl+Enter, Ctrl+C, Ctrl+Shift+C and Delete then work on all of them. Esc (or a plain click / arrow) lets them go.
        public int MarkedCount { get { return marked.Count; } }
        public bool IsMarked(int i) { return marked.Contains(i); }
        // what the actions work on: the picked rows when there are several, else the selected one
        public List<Result> Chosen
        {
            get
            {
                if (marked.Count > 1) return marked.Where(i => i < items.Count).Select(i => items[i]).ToList();
                var r = Selected; return r == null ? new List<Result>() : new List<Result> { r };
            }
        }
        public void ClearMarks() { if (marked.Count == 0 && anchor < 0) return; marked.Clear(); anchor = -1; for (int k = 0; k < rows.Count; k++) Paint(k); UpdateStatus(); }
        public void ToggleMark(int i)
        {
            if (i < 0 || i >= items.Count || !IsFile(items[i])) return;
            if (marked.Count == 0 && sel >= 0 && sel != i && IsFile(Selected)) marked.Add(sel);   // the one you were on comes along
            if (!marked.Remove(i)) marked.Add(i);
            anchor = i;
            if (marked.Count == 1) { int only = marked.Min; marked.Clear(); Select(only); } else Select(i);   // one left: just the selected row again
            UpdateStatus();
        }
        public void MarkTo(int i)
        {
            if (i < 0 || i >= items.Count) return;
            if (anchor < 0) anchor = sel >= 0 ? sel : i;
            marked.Clear();
            for (int k = Math.Min(anchor, i); k <= Math.Max(anchor, i); k++) if (IsFile(items[k])) marked.Add(k);
            Select(i); UpdateStatus();
        }
        public void ExtendTo(int i) { if (rows.Count == 0) return; MarkTo(Math.Max(0, Math.Min(rows.Count - 1, i))); }   // Shift+Up / Down
        public void GoMany(bool folders)
        {
            var list = Chosen.Where(IsFile).ToList(); if (list.Count == 0 || ActMany == null) return;
            if (!folders && list.Count > 12 && !Ask("Open all " + list.Count + " of them?")) return;
            if (NoteSearch != null && box.Text.Trim().Length > 0) NoteSearch(box.Text, scope);
            HideNow();
            var err = ActMany(list, folders ? "folders" : "open");
            if (err != null && Failed != null) Failed(err);
        }
        public string DoMany(string action)
        {
            var list = Chosen.Where(IsFile).ToList(); if (list.Count == 0 || ActMany == null) return "Nothing to do with that.";
            string err;
            switch (action)
            {
                case "recycle":
                    {
                        int dirs = list.Count(x => x.IsDir);
                        if (!Ask("Move these " + list.Count + " items to the Recycle Bin?" + (dirs > 0 ? "\n\n" + (dirs == 1 ? "One of them is a folder - everything in it goes too." : dirs + " of them are folders - everything in them goes too.") : "") + "\n\nYou can restore them from the Recycle Bin.")) return "cancelled";
                        err = ActMany(list, action);
                        if (err == null) { if (Done != null) Done("Moved " + list.Count + " to the Recycle Bin"); ClearMarks(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Sync ? 1 : 700) }; t.Tick += (s, e) => { t.Stop(); Run(); }; t.Start(); }
                        break;
                    }
                case "copyfiles":
                    err = ActMany(list, action);
                    if (err == null) { if (Done != null) Done("Copied " + list.Count + " - paste them in Explorer"); HideNow(); }
                    break;
                case "copypaths":
                    err = ActMany(list, action);
                    if (err == null) { if (Done != null) Done("Copied " + list.Count + " paths"); HideNow(); }
                    break;
                default: err = ActMany(list, action); break;
            }
            if (err != null && Failed != null) Failed(err);
            return err;
        }
        // Enter on a saved / recent search: it goes in the box (with its folder chip) and runs
        public void RunSearch(Result r)
        {
            if (r == null || r.Search == null) return;
            scope = string.IsNullOrEmpty(r.SearchScope) ? null : r.SearchScope.TrimEnd('\\'); FillScopeChip();
            if (r.SavedName != null && UsedSaved != null) UsedSaved(r.SavedName);
            Text = r.Search; box.Focus();
            Run();
        }
        public string DeleteSelectedSaved()
        {
            var r = Selected; if (r == null || r.SavedName == null || DeleteSaved == null) return null;
            if (!Ask("Delete the saved search \"" + r.SavedName + "\"?\n\nIt's deleted for good - this can't be undone (the files it finds aren't touched).")) return "cancelled";
            var msg = DeleteSaved(r.SavedName); if (Done != null && msg != null) Done(msg);
            Run(); return msg;
        }
        static ControlTemplate BareBox()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer)); sv.Name = "PART_ContentHost"; sv.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            t.VisualTree = sv; return t;
        }
        void FillScopeChip()
        {
            placeholder.Text = scope == null ? "Search apps, files, settings - or type a sum" : "Search in this folder";
            if (scope == null) { scopeChip.Child = null; scopeChip.Visibility = Visibility.Collapsed; return; }
            scopeChip.Visibility = Visibility.Visible;
            scopeChip.Background = Ui.Res("PanelHi"); scopeChip.BorderThickness = new Thickness(0); scopeChip.CornerRadius = new CornerRadius(8);   // 1.3: quiet
            scopeChip.Padding = new Thickness(9, 4, 4, 4); scopeChip.Margin = new Thickness(0, 0, 10, 0); scopeChip.VerticalAlignment = VerticalAlignment.Center;
            var spn = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Icons.Make("folder", 13, Ui.Res("Muted")); ic.VerticalAlignment = VerticalAlignment.Center; ic.Margin = new Thickness(0, 0, 6, 0); spn.Children.Add(ic);
            var name = System.IO.Path.GetFileName(scope); if (string.IsNullOrEmpty(name)) name = scope;
            spn.Children.Add(new TextBlock { Text = "in " + (name.Length > 28 ? name.Substring(0, 27) + "…" : name), FontSize = 13, Foreground = Ui.Res("Text"), VerticalAlignment = VerticalAlignment.Center, ToolTip = scope });
            var x = new Border { Background = Brushes.Transparent, Padding = new Thickness(6, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = "Search everywhere (Backspace)", Child = Icons.Make("xmark", 10, Ui.Res("Muted")) };
            x.MouseLeftButtonUp += (s, e) => { Scope = null; box.Focus(); };
            spn.Children.Add(x);
            scopeChip.Child = spn;
        }

        // ---- show / hide
        public void ShowCentered()
        {
            Native.RECT wa; double k = 96.0 / Math.Max(96, (double)SafeDpi());
            if (Native.CursorWorkArea(out wa))
            {
                double l = wa.Left * k, t = wa.Top * k, w = (wa.Right - wa.Left) * k, h = (wa.Bottom - wa.Top) * k;
                Left = l + (w - Width) / 2; Top = t + h * 0.16;
            }
            else { var a = SystemParameters.WorkArea; Left = a.Left + (a.Width - Width) / 2; Top = a.Top + a.Height * 0.16; }
            hiding = false;
            Show(); Activate();
            try { Native.SetForegroundWindow(new WindowInteropHelper(this).Handle); } catch { }
            box.Focus(); Keyboard.Focus(box); box.SelectAll();
            tick.Start(); UpdateStatus();
            if (Opened != null) Opened();
            Run();
        }
        // opens scoped to a folder (--in / the pipe's open-in), with optional text already typed
        public void ShowScoped(string folder, string text)
        {
            scope = folder.TrimEnd('\\'); FillScopeChip();
            box.Text = text ?? "";
            if (Showing) { Run(); box.CaretIndex = box.Text.Length; return; }
            ShowCentered(); box.CaretIndex = box.Text.Length;
        }
        static uint SafeDpi() { try { return Native.GetDpiForSystem(); } catch { return 96; } }
        public void HideNow()
        {
            if (hiding || !IsVisible) return; hiding = true; tick.Stop(); HiddenAt = DateTime.UtcNow;
            Hide(); if (Hidden != null) Hidden();
            saveBar.Visibility = Visibility.Collapsed; saveQuery = null;   // 1.4: an unfinished save is dropped
            renameBar.Visibility = Visibility.Collapsed; renaming = null; marked.Clear(); anchor = -1;   // 1.6: so is an unfinished rename, and the picked rows
            if (scope != null) { scope = null; FillScopeChip(); }   // the next Alt+Space searches everywhere again
        }
        public Action Hidden;   // 1.7: the texts of the files looked at are forgotten
        public bool Showing { get { return IsVisible && !hiding; } }
        public DateTime HiddenAt = DateTime.MinValue;
        public string Text { get { return box.Text; } set { box.Text = value ?? ""; box.CaretIndex = box.Text.Length; } }

        // ---- searching
        public void Run()
        {
            if (Search == null) return;
            var text = box.Text; var sc = scope; int my = ++seq;
            if (Sync) { Apply(Search(text, sc)); return; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (my != seq) return;   // newer text already waiting
                SearchResults r; try { r = Search(text, sc); } catch { return; }
                Dispatcher.BeginInvoke(new Action(() => { if (my == seq) { Apply(r); GoOn(r, sc, my); } }));
            });
        }
        // 1.7: exact words inside files: while there are files left to check, the same search goes on in the background (it remembers what
        // it checked) - until it's done, the text changes or the bar closes. The list is only drawn again when it has more to show.
        void GoOn(SearchResults r, string sc, int my)
        {
            if (!r.More || !IsVisible) return;
            var text = r.Text;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (my != seq) return;
                SearchResults next; try { next = Search(text, sc); } catch { return; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (my != seq || !IsVisible) return;
                    if (next.Items.Count == items.Count && next.More) ShowNotes(next);
                    else
                    {
                        var at = sel > 0 && sel < items.Count ? items[sel].Path : null; Apply(next);   // the row you moved to stays picked
                        int k = at == null ? -1 : items.FindIndex(x => x.Path == at); if (k > 0) Select(k);
                    }
                    GoOn(next, sc, my);
                }));
            });
        }
        void ShowNotes(SearchResults r)
        {
            var notes = new List<string>();
            if (r.Problems.Count > 0) notes.Add("Not understood: " + string.Join("; ", r.Problems));
            notes.AddRange(r.Notes);
            problems.Text = string.Join("   ", notes);
            problems.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        public void Apply(SearchResults r)
        {
            Last = r; items = r.Items; rows.Clear(); list.Children.Clear(); hover = -1; marked.Clear(); anchor = -1;   // (1.6: a new list lets the picked rows go)
            sel = items.Count > 0 ? 0 : -1;

            string group = null;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it.Group != group)
                {
                    group = it.Group;
                    int total; r.GroupTotals.TryGetValue(group, out total);
                    int shown = items.Count(x => x.Group == group);
                    var head = r.Mode == "empty" && group == Groups.Apps ? "Recent apps" : r.Mode == "scoped" ? (r.Text.Trim().Length == 0 ? "In this folder - newest first" : "In this folder") : group;
                    list.Children.Add(Header(head, total > shown ? shown.ToString("#,0", CultureInfo.InvariantCulture) + " of " + total.ToString("#,0", CultureInfo.InvariantCulture) : null, list.Children.Count == 0));
                }
                var row = Row(it, i); rows.Add(row); list.Children.Add(row);
            }
            if (items.Count == 0 && r.Mode != "empty")
                list.Children.Add(new TextBlock { Text = r.ScopeMissing ? "This folder isn't in the index (a drive that isn't indexed, or a folder left out) - search everywhere with Backspace." : r.Mode == "calc" ? "Not a sum Hallow Find understands." : r.More ? "Nothing yet." : "Nothing found.",
                    Foreground = Ui.Res("Muted"), Margin = new Thickness(12, 14, 12, 16), FontSize = 13, TextWrapping = TextWrapping.Wrap });
            if (r.Mode == "empty" && items.Count < 6) Tips();
            ShowNotes(r);
            Select(sel);
            sv.ScrollToTop();
            SyncPills();
            UpdateStatus();
        }

        // ---- 1.3: the filter pills - each one adds (or takes out) a filter you could also type; one per kind at a time
        public static readonly string[][] Filters = {
            new[] { "Folders", "folder:", "kind" }, new[] { "Files", "file:", "kind" },
            new[] { "Documents", "ext:pdf;doc;docx;odt;rtf;txt;md;xls;xlsx;ppt;pptx", "ext" }, new[] { "Pictures", "ext:jpg;jpeg;png;gif;webp;heic;bmp;svg", "ext" }, new[] { "Videos", "ext:mp4;mkv;mov;avi;webm", "ext" },
            new[] { "Today", "dm:today", "date" }, new[] { "This week", "dm:week", "date" }, new[] { "Over 100 MB", "size:>100mb", "size" } };
        static readonly Dictionary<string, string> FilterKinds = new Dictionary<string, string> {
            { "kind", "(?:folders?|dir|files?):" }, { "ext", "(?:ext:\\S+|\\*\\.\\S+)" }, { "date", "(?:dm|modified|date):\\S+" }, { "size", "size:\\S+" } };
        static System.Text.RegularExpressions.Regex Whole(string inner) { return new System.Text.RegularExpressions.Regex("(?<=^|\\s)" + inner + "(?=\\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant); }
        public static bool FilterOn(string text, string[] f)
        {
            var aliases = f[1] == "folder:" ? "(?:folders?|dir):" : f[1] == "file:" ? "files?:" : System.Text.RegularExpressions.Regex.Escape(f[1]);
            return Whole(aliases).IsMatch(text ?? "");
        }
        // the text with this pill's filter on or off (the other filters of its kind go; the filter goes in front, your words stay last)
        public static string WithFilter(string text, string[] f, bool on)
        {
            var rest = Whole(FilterKinds[f[2]]).Replace(text ?? "", "");
            rest = System.Text.RegularExpressions.Regex.Replace(rest, "\\s{2,}", " ").Trim();
            if (!on) return rest.Length == 0 ? "" : rest + " ";
            return f[1] + " " + (rest.Length == 0 ? "" : rest + " ");
        }
        public void ToggleFilter(string[] f) { Text = WithFilter(box.Text, f, !FilterOn(box.Text, f)); }
        void SyncPills()
        {
            var mode = Last == null ? "empty" : Last.Mode;
            pills.Visibility = mode == "all" || mode == "empty" || mode == "scoped" ? Visibility.Visible : Visibility.Collapsed;
            foreach (var t in pills.Children.OfType<ToggleButton>())
            {
                var f = Filters.FirstOrDefault(x => x[1] == (string)t.Tag);
                t.IsChecked = f != null && FilterOn(box.Text, f);
            }
        }
        void Tips()
        {
            list.Children.Add(Header("Try", null, list.Children.Count == 0));
            var tips = new[] {
                new[] { "magnifying-glass", "report 2025", "every word must be in the name, in any order" },
                new[] { "filter", "ext:pdf   size:>100mb   dm:week", "filters - more in Settings > Search tips" },
                new[] { "folder-tree", "in:projects readme", "inside a folder whose path has \"projects\"" },
                new[] { "code", "regex:^img_\\d{4}", "a regular expression on the name" },
                new[] { "calculator", "15% of 80   10 km to mi", "sums and units - Enter copies the answer" },
                new[] { "globe", "g weather   ddg news", "the web, in your default browser" },
                new[] { "layer-group", "> night mode", "commands from the running Hallow apps" },
                new[] { "file-lines", "content: \"total due\" 2025", "inside text files and documents (Settings > Inside files)" } };
            foreach (var t in tips)
            {
                var g = new Grid { Margin = new Thickness(10, 3, 10, 3) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var ic = Icons.Make(Icons.Has(t[0]) ? t[0] : "magnifying-glass", 14, Ui.Res("Muted")); ic.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(ic);
                var a = new TextBlock { Text = t[1], FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Foreground = Ui.Res("Text"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(a, 1); g.Children.Add(a);
                var b = new TextBlock { Text = t[2], FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(b, 2); g.Children.Add(b);
                list.Children.Add(g);
            }
        }
        FrameworkElement Header(string name, string count, bool first)
        {
            var d = new DockPanel { Margin = new Thickness(10, first ? 6 : 14, 10, 4) };
            if (count != null) { var c = new TextBlock { Text = count, FontSize = 11, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
            d.Children.Add(new TextBlock { Text = name.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted") });
            return d;
        }
        // 1.3: a calm row - icon, name, a muted second line; the row's actions show under the mouse and on the selected row
        Border Row(Result it, int index)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 6, 6), Margin = new Thickness(0, 1, 0, 1), MinHeight = 48, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement icon = null;
            var img = IconFor == null ? null : IconFor(it);
            if (img != null) icon = new Image { Source = img, Width = 24, Height = 24, Stretch = Stretch.Uniform };
            else icon = Icons.Make(Icons.Has(it.Fa) ? it.Fa : "file", 16, Ui.Res("Muted"));
            icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(2, 0, 0, 0);
            g.Children.Add(icon);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(texts, 1);
            var title = new TextBlock { FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.Res("Text") };
            Highlight(title, it.Title, it.Highlight);
            texts.Children.Add(title);
            if (!string.IsNullOrEmpty(it.Sub))
            {
                var sub = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
                if (it.SubMarks == null || it.SubMarks.Count == 0) sub.Text = it.Sub; else MarkRuns(sub, it.Sub, it.SubMarks);
                texts.Children.Add(sub);
            }
            g.Children.Add(texts);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden, Tag = "acts" };
            Action<string, string, Action> act = (ic, tip, a) => { var btn = Ui.GhostIcon(ic, tip, () => { Select(index); a(); }); btn.Margin = new Thickness(1, 0, 1, 0); acts.Children.Add(btn); };
            // 1.4: a saved search can be pinned among them and deleted (asks first); a recent one saved (named) or forgotten
            if (it.SavedName != null)
            {
                if (PinSaved != null) act("thumbtack", it.SavedPinned ? "Unpin (Ctrl+Shift+P)" : "Pin to the top of saved searches (Ctrl+Shift+P)", () => Pin());
                if (DeleteSaved != null) act("trash-can", "Delete this saved search (asks first)", () => DeleteSelectedSaved());
            }
            else if (it.Search != null)
            {
                if (SaveSearch != null) act("bookmark", "Save this search - give it a name", () => ShowSaveBar(it.Search, it.SearchScope));
                if (ForgetSearch != null) act("xmark", "Forget this search", () => { ForgetSearch(it.Search, it.SearchScope); Run(); });
            }
            if (it.Path != null && it.Group != Groups.Web) act("folder-open", "Open the folder it's in (Ctrl+Enter)", () => Go(true));
            if (it.Path != null && CopyPath != null) act("copy", "Copy the path (Ctrl+Shift+C)", () => { if (CopyPath(it) == null) HideNow(); });
            if (TogglePin != null && History.PinFor(it, 0) != null) act("thumbtack", IsPinned(it) ? "Unpin (Ctrl+Shift+P)" : "Pin to the top (Ctrl+Shift+P)", () => Pin());
            if (it.Search == null) act("ellipsis", "More (right-click)", () => OpenMenu(b));
            right.Children.Add(acts);
            var hint = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Tag = "hint" };
            hint.Children.Add(KeyChip("Enter", it.Hint.ToLowerInvariant()));
            right.Children.Add(hint);
            var mark = Icons.Make("circle-check", 14, Accent.Brush); mark.Tag = "mark"; mark.Visibility = Visibility.Collapsed; mark.VerticalAlignment = VerticalAlignment.Center; mark.Margin = new Thickness(8, 0, 6, 0);   // 1.6: picked (Ctrl / Shift)
            right.Children.Add(mark);
            Grid.SetColumn(right, 2); g.Children.Add(right);
            b.Child = g;
            b.MouseEnter += (s, e) => Paint(index);
            b.MouseLeave += (s, e) => Paint(index);
            b.MouseLeftButtonUp += (s, e) =>
            {
                if (InButton(e.OriginalSource as DependencyObject, b)) return;
                var m = Keyboard.Modifiers; bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
                // 1.6: Ctrl+click / Shift+click on files and folders picks several (Ctrl+click on other rows still opens the folder, as before)
                if (IsFile(it) && ctrl && !shift) { ToggleMark(index); return; }
                if (IsFile(it) && shift) { MarkTo(index); return; }
                ClearMarks(); Select(index); Go(ctrl);
            };
            b.MouseRightButtonUp += (s, e) => { if (!marked.Contains(index)) ClearMarks(); Select(index); OpenMenu(b); e.Handled = true; };
            return b;
        }
        static bool InButton(DependencyObject d, DependencyObject stop)
        {
            while (d != null && d != stop) { if (d is System.Windows.Controls.Primitives.ButtonBase) return true; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); }
            return false;
        }
        // one row's look: selected = the lighter surface and the Enter hint; under the mouse = a lighter veil; both show the actions
        int hover = -1;
        void Paint(int k)
        {
            if (k < 0 || k >= rows.Count) return;
            var b = rows[k]; bool on = k == sel, over = b.IsMouseOver || k == hover, many = marked.Count > 1, mk = many && marked.Contains(k);
            b.Background = on || mk ? Ui.Res("PanelHi") : over ? Pal.Tint(Look.IsLight ? (byte)150 : (byte)110, "#2E2639") : Brushes.Transparent;
            var g = b.Child as Grid; if (g == null) return;
            foreach (var sp in g.Children.OfType<StackPanel>())
                foreach (var c in sp.Children.OfType<FrameworkElement>().ToList())
                {
                    var tag = c.Tag as string;
                    if (tag == "acts") c.Visibility = !many && (on || over) ? Visibility.Visible : Visibility.Hidden;   // 1.6: with several picked, the keys work on all of them
                    if (tag == "mark") c.Visibility = mk ? Visibility.Visible : Visibility.Collapsed;
                    if (tag == "hint")
                    {
                        c.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                        var hp = c as StackPanel;
                        if (on && hp != null && k < items.Count) { hp.Children.Clear(); hp.Children.Add(KeyChip("Enter", mk ? "open " + marked.Count : items[k].Hint.ToLowerInvariant())); }
                    }
                }
        }
        // --snap: the actions a row shows under the mouse
        public void HoverRow(int i) { var was = hover; hover = i; Paint(was); Paint(i); }
        static FrameworkElement KeyChip(string key, string what)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 6, 0) };
            sp.Children.Add(new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2),
                Child = new TextBlock { Text = key, FontSize = 10.5, Foreground = Ui.Res("Muted") } });
            sp.Children.Add(new TextBlock { Text = what, FontSize = 11, Foreground = Ui.Res("Muted"), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }
        // 1.7: the found words in a file's line: semibold and in the text colour, the rest stays quiet
        static void MarkRuns(TextBlock tb, string text, List<int[]> marks)
        {
            int i = 0;
            foreach (var m in marks)
            {
                if (m[0] > i) tb.Inlines.Add(new Run(text.Substring(i, m[0] - i)));
                tb.Inlines.Add(new Run(text.Substring(m[0], m[1])) { FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Text") }); i = m[0] + m[1];
            }
            if (i < text.Length) tb.Inlines.Add(new Run(text.Substring(i)));
        }
        // the words you typed in semibold (1.3: in the text colour - the accent stays for the one main action)
        static void Highlight(TextBlock tb, string text, List<string> words)
        {
            tb.Inlines.Clear(); text = text ?? "";
            var marks = new bool[text.Length]; var low = text.ToLowerInvariant();
            if (words != null) foreach (var w in words) { if (string.IsNullOrEmpty(w)) continue; MarkWord(low, w, marks); }
            int i = 0;
            while (i < text.Length)
            {
                int j = i; while (j < text.Length && marks[j] == marks[i]) j++;
                var run = new Run(text.Substring(i, j - i));
                if (marks[i]) run.FontWeight = FontWeights.Bold;
                tb.Inlines.Add(run); i = j;
            }
        }
        // a word's letters in bold; 1.5: a wildcard word (rep*rt) marks the letters it matched (not what * or ? stood for)
        public static void MarkWord(string low, string w, bool[] marks)
        {
            if (!FileQuery.IsWild(w)) { int p = low.IndexOf(w, StringComparison.Ordinal); if (p >= 0) for (int k = p; k < p + w.Length && k < marks.Length; k++) marks[k] = true; return; }
            int end, start = FileQuery.WildFind(low, w, out end); if (start < 0) return;
            // walk the pieces again from the start to mark just the letters
            int at = start;
            foreach (var seg in w.Split('*'))
            {
                if (seg.Length == 0) continue;
                for (int s = at; s + seg.Length <= low.Length; s++)
                {
                    int k = 0; while (k < seg.Length && (seg[k] == '?' || seg[k] == low[s + k])) k++;
                    if (k < seg.Length) continue;
                    for (int j = 0; j < seg.Length; j++) if (seg[j] != '?' && s + j < marks.Length) marks[s + j] = true;
                    at = s + seg.Length; break;
                }
            }
        }
        void Select(int i)
        {
            if (rows.Count == 0) { sel = -1; RequestPreview(); return; }
            i = Math.Max(0, Math.Min(rows.Count - 1, i));
            sel = i;
            for (int k = 0; k < rows.Count; k++) Paint(k);
            if (!Snap.On) rows[i].BringIntoView();
            RequestPreview();
        }
        public Result Selected { get { return sel >= 0 && sel < items.Count ? items[sel] : null; } }
        public int SelectedIndex { get { return sel; } }
        public void SelectIndex(int i) { Select(i); }
        static bool IsFile(Result r) { return Groups.IsFile(r); }
        // 1.2: pin / unpin the selected result, then search again so it moves
        public string Pin()
        {
            var r = Selected; if (r == null) return null;
            if (r.SavedName != null) { if (PinSaved == null) return null; var m2 = PinSaved(r.SavedName); if (Done != null && m2 != null) Done(m2); Run(); return m2; }   // 1.4
            if (TogglePin == null) return null;
            var msg = TogglePin(r);
            if (Done != null && msg != null) Done(msg);
            Run(); return msg;
        }

        void Keys(object s, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;
            // 1.4: the save strip has the keys while it's open (Enter saves, Esc puts it away; the rest is typing the name)
            if (SaveBarOpen)
            {
                if (key == Key.Escape) { e.Handled = true; CancelSave(); return; }
                if (saveName.IsKeyboardFocusWithin) { if (key == Key.Enter) { e.Handled = true; CommitSave(); } return; }
            }
            // 1.6: so has the rename strip (Enter renames, Esc keeps the name)
            if (RenameBarOpen)
            {
                if (key == Key.Escape) { e.Handled = true; CancelRename(); return; }
                if (renameName.IsKeyboardFocusWithin) { if (key == Key.Enter) { e.Handled = true; CommitRename(); } return; }
            }
            bool many = marked.Count > 1;
            switch (key)
            {
                case Key.Escape: e.Handled = true; if (many) { ClearMarks(); return; } HideNow(); return;   // 1.6: first lets the picked rows go
                case Key.S:
                    if (ctrl && !alt && !shift) { e.Handled = true; ShowSaveBar(box.Text, scope); } return;
                case Key.F2: e.Handled = true; ShowRenameBar(); return;   // 1.6
                case Key.T:
                    if (ctrl && !alt && !shift && IsFile(Selected)) { e.Handled = true; DoAction("terminal"); } return;   // 1.6: a terminal in its folder
                case Key.Down: e.Handled = true; if (shift) { ExtendTo(sel + 1); return; } ClearMarks(); Select(sel + 1); return;
                case Key.Up: e.Handled = true; if (shift) { ExtendTo(sel - 1); return; } ClearMarks(); Select(sel - 1); return;
                case Key.PageDown: e.Handled = true; ClearMarks(); Select(sel + 6); return;
                case Key.PageUp: e.Handled = true; ClearMarks(); Select(sel - 6); return;
                case Key.Tab: e.Handled = true; ClearMarks(); JumpGroup(shift ? -1 : 1); return;
                case Key.Enter:
                    e.Handled = true;
                    if (alt) { if (IsFile(Selected)) DoAction("properties"); return; }
                    if (many) { GoMany(ctrl); return; }
                    Go(ctrl); return;
                case Key.P:
                    if (ctrl && shift && !alt) { e.Handled = true; Pin(); return; }
                    if (ctrl && !alt) { e.Handled = true; PreviewOn = !PreviewOn; } return;
                case Key.C:
                    if (ctrl && shift && many) { e.Handled = true; DoMany("copypaths"); return; }
                    if (ctrl && shift && Selected != null && CopyPath != null) { e.Handled = true; var err = CopyPath(Selected); if (err == null) HideNow(); return; }
                    if (ctrl && !shift && box.SelectionLength == 0 && many) { e.Handled = true; DoMany("copyfiles"); return; }
                    if (ctrl && !shift && box.SelectionLength == 0 && IsFile(Selected)) { e.Handled = true; DoAction("copyfile"); }
                    return;
                case Key.Delete:
                    if (!ctrl && !alt && box.SelectionLength == 0 && box.CaretIndex >= box.Text.Length && many) { e.Handled = true; DoMany("recycle"); return; }   // 1.6 (asks first)
                    if (!ctrl && !alt && box.SelectionLength == 0 && box.CaretIndex >= box.Text.Length && Selected != null && Selected.SavedName != null) { e.Handled = true; DeleteSelectedSaved(); return; }   // 1.4 (asks first)
                    if (!ctrl && !alt && box.SelectionLength == 0 && box.CaretIndex >= box.Text.Length && IsFile(Selected)) { e.Handled = true; DoAction("recycle"); }
                    return;
                case Key.Back:
                    if (scope != null && box.Text.Length == 0) { e.Handled = true; Scope = null; }
                    return;
                case Key.Apps: e.Handled = true; if (sel >= 0 && sel < rows.Count) OpenMenu(rows[sel]); return;
                case Key.F10: if (shift) { e.Handled = true; if (sel >= 0 && sel < rows.Count) OpenMenu(rows[sel]); } return;
            }
        }
        public void JumpGroup(int dir)
        {
            if (items.Count == 0) return;
            var starts = new List<int>();
            for (int i = 0; i < items.Count; i++) if (i == 0 || items[i].Group != items[i - 1].Group) starts.Add(i);
            int cur = starts.FindLastIndex(x => x <= Math.Max(0, sel));
            int next = cur + dir; if (next >= starts.Count) next = 0; if (next < 0) next = starts.Count - 1;
            Select(starts[next]);
        }
        public void Go(bool folder)
        {
            var r = Selected; if (r == null) return;
            if (r.Search != null) { if (!folder) RunSearch(r); return; }   // 1.4: a saved / recent search runs in the bar
            if (Pick == null) return;
            if (folder && r.Path == null) return;
            if (NoteSearch != null && box.Text.Trim().Length > 0) NoteSearch(box.Text, scope);   // 1.4: a search you used
            HideNow();
            var err = Pick(r, folder);
            if (err != null && Failed != null) Failed(err);
        }

        // ---- result actions (files and folders)
        public string DoAction(string action)
        {
            var r = Selected; if (!IsFile(r) || Act == null) return "Nothing to do with that.";
            string err;
            switch (action)
            {
                case "recycle":
                    if (!Ask("Move \"" + r.Title + "\" to the Recycle Bin?" + (r.IsDir ? "\n\nEverything in this folder goes with it." : "") + "\n\nYou can restore it from the Recycle Bin.")) return "cancelled";
                    err = Act(r, action);
                    if (err == null) { if (Done != null) Done("Moved to the Recycle Bin"); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Sync ? 1 : 700) }; t.Tick += (s, e) => { t.Stop(); Run(); }; t.Start(); }
                    break;
                case "properties": case "openwith": case "files": case "terminal":
                    if (!Sync) HideNow();   // Windows' own window takes over
                    err = Act(r, action);
                    break;
                case "copyfile":
                    err = Act(r, action);
                    if (err == null) { if (Done != null) Done("Copied - paste it in Explorer"); HideNow(); }
                    break;
                default: err = Act(r, action); break;
            }
            if (err != null && Failed != null) Failed(err);
            return err;
        }
        bool Ask(string question)
        {
            if (Confirm != null) return Confirm(question);
            modal = true;
            try { return MessageBox.Show(this, question, "Hallow Find", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes; }
            finally { modal = false; Activate(); box.Focus(); }
        }
        // the right-click menu of the selected row
        public ContextMenu MenuFor(Result r)
        {
            var m = new ContextMenu();
            Func<string, string, Action, MenuItem> add = (text, gesture, a) => { var it = new MenuItem { Header = text, InputGestureText = gesture }; it.Click += (s, e) => a(); m.Items.Add(it); return it; };
            if (marked.Count > 1 && IsFile(r)) return ManyMenu(m, add);   // 1.6: several picked
            add(r.Hint, "Enter", () => Go(false));
            if (r.Search != null)
            {
                // 1.4: saved and recent searches
                if (r.SavedName != null)
                {
                    if (PinSaved != null) add(r.SavedPinned ? "Unpin" : "Pin to the top", "Ctrl+Shift+P", () => Pin());
                    if (DeleteSaved != null) { m.Items.Add(new Separator()); add("Delete this saved search...", "Delete", () => DeleteSelectedSaved()); }
                }
                else
                {
                    if (SaveSearch != null) add("Save this search...", null, () => ShowSaveBar(r.Search, r.SearchScope));
                    if (ForgetSearch != null) add("Forget it", null, () => { ForgetSearch(r.Search, r.SearchScope); Run(); });
                }
                return m;
            }
            if (r.Path != null && r.Group != Groups.Web) add("Open the folder it's in", "Ctrl+Enter", () => Go(true));
            if (IsFile(r))
            {
                if (!r.IsDir) add("Open with...", null, () => DoAction("openwith"));
                if (FilesInstalled != null && FilesInstalled()) add("Open in Hallow Files", null, () => DoAction("files"));
                add("Open in Terminal", "Ctrl+T", () => DoAction("terminal"));   // 1.6
                if (RenameTo != null) add("Rename...", "F2", () => ShowRenameBar());
                m.Items.Add(new Separator());
                add("Copy", "Ctrl+C", () => DoAction("copyfile"));
            }
            if (r.Path != null && CopyPath != null) add("Copy path", "Ctrl+Shift+C", () => { if (CopyPath(r) == null) HideNow(); });
            if (TogglePin != null && History.PinFor(r, 0) != null) { m.Items.Add(new Separator()); add(IsPinned(r) ? "Unpin" : "Pin to the top", "Ctrl+Shift+P", () => Pin()); }
            if (IsFile(r))
            {
                m.Items.Add(new Separator());
                add("Move to the Recycle Bin", "Delete", () => DoAction("recycle"));
                add("Properties", "Alt+Enter", () => DoAction("properties"));
            }
            return m;
        }
        // 1.6: the menu for several picked rows
        ContextMenu ManyMenu(ContextMenu m, Func<string, string, Action, MenuItem> add)
        {
            int n = marked.Count;
            add("Open all " + n, "Enter", () => GoMany(false));
            add("Open the folders they're in", "Ctrl+Enter", () => GoMany(true));
            m.Items.Add(new Separator());
            add("Copy " + n + " items", "Ctrl+C", () => DoMany("copyfiles"));
            add("Copy " + n + " paths", "Ctrl+Shift+C", () => DoMany("copypaths"));
            m.Items.Add(new Separator());
            add("Move " + n + " to the Recycle Bin", "Delete", () => DoMany("recycle"));
            add("Let them go", "Esc", () => ClearMarks());
            return m;
        }
        void OpenMenu(FrameworkElement at)
        {
            var r = Selected; if (r == null) return;
            var m = MenuFor(r); m.PlacementTarget = at; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.HorizontalOffset = 40;
            m.IsOpen = true;
        }

        // ---- the preview pane
        void RequestPreview()
        {
            if (!previewOn) return;
            var r = Selected; int my = ++previewSeq;
            if (!IsFile(r)) { LastPreview = null; ShowPreview(null, r); return; }
            ShowPreview(new PreviewInfo { Path = r.Path, Name = r.Title, IsDir = r.IsDir, Size = -2 }, r);   // "loading"
            Action<PreviewInfo> done = info =>
            {
                if (info != null && info.IsDir && FolderItems != null) try { info.Items = FolderItems(info.Path); } catch { }
                if (info != null && info.Image != null && !info.Image.IsFrozen) try { info.Image.Freeze(); } catch { }
                if (Sync) { LastPreview = info; ShowPreview(info, r); return; }
                Dispatcher.BeginInvoke(new Action(() => { if (my == previewSeq) { LastPreview = info; ShowPreview(info, Selected); } }));
            };
            if (Sync) { PreviewInfo info = null; try { info = Previews.Source(r.Path, r.IsDir); } catch { } done(info); }
            else Previews.Request(r.Path, r.IsDir, done);
        }
        void ShowPreview(PreviewInfo p, Result r)
        {
            if (!previewOn) { previewHost.Child = null; return; }
            var sp = new StackPanel();
            previewHost.Child = sp;
            if (r == null) { sp.Children.Add(new TextBlock { Text = "Nothing selected", Foreground = Ui.Res("Muted"), FontSize = 12 }); return; }
            if (!IsFile(r))
            {
                var ic = Icons.Make(Icons.Has(r.Fa) ? r.Fa : "file", 34, Ui.Res("Muted")); ic.HorizontalAlignment = HorizontalAlignment.Left; ic.Margin = new Thickness(0, 4, 0, 12); sp.Children.Add(ic);
                sp.Children.Add(new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrEmpty(r.Sub)) sp.Children.Add(new TextBlock { Text = r.Sub, FontSize = 11.5, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                return;
            }
            // the picture / the text / a big icon
            if (p != null && p.Image != null)
            {
                var img = new Image { Source = p.Image, MaxWidth = PreviewW - 30, MaxHeight = 220, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                sp.Children.Add(new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = img, HorizontalAlignment = HorizontalAlignment.Left });
            }
            else if (p != null && p.Lines != null)
            {
                sp.Children.Add(TextPreview(p.Lines));
            }
            else
            {
                var ic = Icons.Make(Icons.Has(r.Fa) ? r.Fa : "file", 40, Ui.Res("Muted")); ic.HorizontalAlignment = HorizontalAlignment.Left; ic.Margin = new Thickness(0, 4, 0, 14); sp.Children.Add(ic);
            }
            sp.Children.Add(new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var folder = System.IO.Path.GetDirectoryName(r.Path.TrimEnd('\\'));
            if (!string.IsNullOrEmpty(folder)) sp.Children.Add(new TextBlock { Text = folder, FontSize = 11, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) });
            var facts = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) }); facts.ColumnDefinitions.Add(new ColumnDefinition());
            Action<string, string> fact = (k, v) =>
            {
                int row = facts.RowDefinitions.Count; facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var a = new TextBlock { Text = k, FontSize = 11.5, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 1, 0, 1) }; Grid.SetRow(a, row); facts.Children.Add(a);
                var b = new TextBlock { Text = v, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) }; Grid.SetRow(b, row); Grid.SetColumn(b, 1); facts.Children.Add(b);
            };
            var inv = CultureInfo.InvariantCulture;
            if (p == null) fact("", "No preview.");
            else if (p.Size == -2) fact("", "Loading...");
            else if (p.Missing) fact("", "It isn't there any more.");
            else
            {
                if (p.IsDir) { if (p.Items >= 0) fact("Items", p.Items.ToString("#,0", inv)); if (r.FolderSize >= 0) fact("Size", Searcher.Size(r.FolderSize) + "  (everything in it)"); }   // 1.5
                else if (p.Size >= 0) fact("Size", Searcher.Size(p.Size) + (p.Size >= 1024 ? "  (" + p.Size.ToString("#,0", inv) + " bytes)" : ""));
                if (p.Modified.HasValue) fact("Modified", p.Modified.Value.ToString("yyyy-MM-dd  HH:mm", inv));
                if (p.Created.HasValue) fact("Created", p.Created.Value.ToString("yyyy-MM-dd  HH:mm", inv));
            }
            sp.Children.Add(facts);
        }

        // 1.2: the text preview wraps long lines (1.1 cut them off at the pane's edge) and scrolls when it's taller than the pane
        public static Border TextPreview(List<string> lines)
        {
            var tb = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10.5, Foreground = Ui.Res("Text"), TextWrapping = TextWrapping.Wrap, Text = lines == null || lines.Count == 0 ? "(empty)" : string.Join("\n", lines.Take(22)) };
            var sv = new ScrollViewer { Content = tb, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            return new Border { Background = Ui.Res("Bg"), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 7, 4, 7), Margin = new Thickness(0, 0, 0, 12), MaxHeight = 260, Child = sv, Tag = "text-preview" };
        }
        public void UpdateStatus()
        {
            if (Status == null) return;
            var st = Status(); if (st == null || st.Length < 2) return;
            status.Text = st[1];
            statusIconHost.Child = Icons.Make(Icons.Has(st[0]) ? st[0] : "hard-drive", 12, st[0] == "spinner" || st[0] == "pause" ? Accent.Brush : (Brush)Ui.Res("Muted"));
            if (Last != null && Last.FileTotal > 0 && (!string.IsNullOrEmpty(Last.Text) || Last.Scope != null))
                status.Text = Last.FileTotal.ToString("#,0", CultureInfo.InvariantCulture) + (Last.FileTotal == 1 ? " match" : " matches") + " in " + Last.FileMs.ToString(Last.FileMs < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms   ·   " + st[1];
            // 1.6: several picked - say how many, and what the keys do with them
            if (footKeys != null) footKeys.Text = marked.Count > 1 ? FootKeysMany : FootKeys;
            if (marked.Count > 1) { status.Text = marked.Count + " picked"; statusIconHost.Child = Icons.Make("circle-check", 12, Accent.Brush); }
        }
    }
}
