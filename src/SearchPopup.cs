// Hallow Find - the search bar: opens centred on the monitor the mouse is on, keyboard first. Type; Up / Down move; Tab / Shift+Tab
// jump between groups; Enter opens (copies for a sum); Ctrl+Enter opens the containing folder; Ctrl+Shift+C copies the path;
// Esc (or clicking elsewhere) closes. Searching runs off the UI thread, newest text wins.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
        public const double W = 720, Pad = 18;
        public Func<string, SearchResults> Search;          // may run on a worker thread
        public Func<Result, bool, string> Pick;             // (result, containing folder) -> error text or null
        public Func<Result, string> CopyPath;
        public Func<Result, ImageSource> IconFor;            // shell icons (null in --snap / tests)
        public Func<string[]> Status;                        // { icon, text } for the footer
        public bool Sync;                                    // --snap / tests: search on the UI thread
        public Action Opened;

        readonly TextBox box = new TextBox();
        readonly TextBlock placeholder = new TextBlock(), status = new TextBlock(), problems = new TextBlock();
        readonly StackPanel list = new StackPanel();
        readonly ScrollViewer sv = new ScrollViewer();
        readonly Border statusIconHost = new Border();
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        List<Result> items = new List<Result>();
        readonly List<Border> rows = new List<Border>();
        public SearchResults Last;
        int sel = -1, seq;
        bool hiding;

        public SearchPopup()
        {
            Title = "Hallow Find"; Width = W + 2 * Pad; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = true;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5; Foreground = Ui.Res("Text");
            try { Icon = Program.AppIcon(); } catch { }
            Content = Build();
            box.TextChanged += (s, e) => { placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Run(); };
            PreviewKeyDown += Keys;
            Deactivated += (s, e) => { if (!Snap.On) HideNow(); };
            tick.Tick += (s, e) => UpdateStatus();
        }
        public void Rebuild() { var t = box.Text; Content = Build(); box.Text = t; Run(); }

        FrameworkElement Build()
        {
            var card = new Border { Background = Ui.Res("Bg"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Margin = new Thickness(Pad),
                Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = Look.IsLight ? 0.18 : 0.5, Color = Colors.Black } };
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // the box
            var top = new Grid { Margin = new Thickness(18, 14, 18, 12) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) }); top.ColumnDefinitions.Add(new ColumnDefinition());
            var mag = Icons.Make("magnifying-glass", 19, Accent.Brush); mag.VerticalAlignment = VerticalAlignment.Center; mag.HorizontalAlignment = HorizontalAlignment.Left; top.Children.Add(mag);
            var field = new Grid(); Grid.SetColumn(field, 1); top.Children.Add(field);
            placeholder.Text = "Search apps, files, settings - or type a sum"; placeholder.FontSize = 19; placeholder.Foreground = Ui.Res("Muted"); placeholder.VerticalAlignment = VerticalAlignment.Center; placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(3, 0, 0, 0);
            var oldParent = box.Parent as Panel; if (oldParent != null) oldParent.Children.Remove(box);
            box.FontSize = 19; box.Background = Brushes.Transparent; box.BorderThickness = new Thickness(0); box.Foreground = Ui.Res("Text"); box.CaretBrush = Accent.Brush;
            box.VerticalContentAlignment = VerticalAlignment.Center; box.Padding = new Thickness(0); box.Height = 32;
            box.Template = BareBox();
            var pp = placeholder.Parent as Panel; if (pp != null) pp.Children.Remove(placeholder);
            field.Children.Add(placeholder); field.Children.Add(box);
            g.Children.Add(top);
            var line = new Border { Height = 1, Background = Ui.Res("Line") }; Grid.SetRow(line, 1); g.Children.Add(line);
            // results
            var lp = list.Parent as ContentControl; if (lp != null) lp.Content = null;
            var sp = sv.Parent as Panel; if (sp != null) sp.Children.Remove(sv);
            sv.Content = list; sv.MaxHeight = 560; sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; sv.Focusable = false;
            list.Margin = new Thickness(8, 6, 8, 6);
            Grid.SetRow(sv, 2); g.Children.Add(sv);
            // footer
            var foot = new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(0, 0, 13, 13), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 7, 16, 8) };
            var fd = new DockPanel { LastChildFill = true };
            var keys = new TextBlock { Text = "↑↓ move   Tab group   Enter open   Ctrl+Enter folder", FontSize = 11, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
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
            return card;
        }
        static ControlTemplate BareBox()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer)); sv.Name = "PART_ContentHost"; sv.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            t.VisualTree = sv; return t;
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
        static uint SafeDpi() { try { return Native.GetDpiForSystem(); } catch { return 96; } }
        public void HideNow()
        {
            if (hiding || !IsVisible) return; hiding = true; tick.Stop(); HiddenAt = DateTime.UtcNow;
            Hide();
        }
        public bool Showing { get { return IsVisible && !hiding; } }
        public DateTime HiddenAt = DateTime.MinValue;
        public string Text { get { return box.Text; } set { box.Text = value ?? ""; box.CaretIndex = box.Text.Length; } }

        // ---- searching
        public void Run()
        {
            if (Search == null) return;
            var text = box.Text; int my = ++seq;
            if (Sync) { Apply(Search(text)); return; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (my != seq) return;   // newer text already waiting
                SearchResults r; try { r = Search(text); } catch { return; }
                Dispatcher.BeginInvoke(new Action(() => { if (my == seq) Apply(r); }));
            });
        }
        public void Apply(SearchResults r)
        {
            Last = r; items = r.Items; rows.Clear(); list.Children.Clear();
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
                    list.Children.Add(Header(r.Mode == "empty" ? "Recent apps" : group, total > shown ? shown.ToString("#,0", CultureInfo.InvariantCulture) + " of " + total.ToString("#,0", CultureInfo.InvariantCulture) : null, list.Children.Count == 0));
                }
                var row = Row(it, i); rows.Add(row); list.Children.Add(row);
            }
            if (items.Count == 0 && r.Mode != "empty")
                list.Children.Add(new TextBlock { Text = r.Mode == "calc" ? "Not a sum Hallow Find understands." : "Nothing found.", Foreground = Ui.Res("Muted"), Margin = new Thickness(12, 14, 12, 16), FontSize = 13 });
            if (r.Mode == "empty") Tips();
            problems.Text = r.Problems.Count == 0 ? "" : "Not understood: " + string.Join("; ", r.Problems);
            problems.Visibility = r.Problems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Select(sel);
            sv.ScrollToTop();
            UpdateStatus();
        }
        void Tips()
        {
            list.Children.Add(Header("Try", null, list.Children.Count == 0));
            var tips = new[] {
                new[] { "magnifying-glass", "report 2025", "every word must be in the name, in any order" },
                new[] { "filter", "ext:pdf   size:>100mb   dm:week", "filters - more in Settings > Search tips" },
                new[] { "folder-tree", "in:projects readme", "inside a folder whose path has \"projects\"" },
                new[] { "calculator", "15% of 80   10 km to mi", "sums and units - Enter copies the answer" },
                new[] { "globe", "g weather   ddg news", "the web, in your default browser" },
                new[] { "layer-group", "> night mode", "commands from the running Hallow apps" } };
            foreach (var t in tips)
            {
                var g = new Grid { Margin = new Thickness(10, 3, 10, 3) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var ic = Icons.Make(t[0], 14, Ui.Res("Muted")); ic.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(ic);
                var a = new TextBlock { Text = t[1], FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Foreground = Ui.Res("Text"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(a, 1); g.Children.Add(a);
                var b = new TextBlock { Text = t[2], FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(b, 2); g.Children.Add(b);
                list.Children.Add(g);
            }
        }
        FrameworkElement Header(string name, string count, bool first)
        {
            var d = new DockPanel { Margin = new Thickness(10, first ? 4 : 10, 10, 3) };
            if (count != null) { var c = new TextBlock { Text = count, FontSize = 10.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
            d.Children.Add(new TextBlock { Text = name.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Pal.B("#A98BE0") });
            return d;
        }
        Border Row(Result it, int index)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 12, 6), Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent, BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement icon = null;
            var img = IconFor == null ? null : IconFor(it);
            if (img != null) icon = new Image { Source = img, Width = 24, Height = 24, Stretch = Stretch.Uniform };
            else icon = Icons.Make(Icons.Has(it.Fa) ? it.Fa : "file", 17, it.Group == Groups.Files && it.IsDir ? Accent.Brush : (Brush)Ui.Res("Muted"));
            icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(2, 0, 0, 0);
            g.Children.Add(icon);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(texts, 1);
            var title = new TextBlock { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.Res("Text") };
            Highlight(title, it.Title, it.Highlight);
            texts.Children.Add(title);
            if (!string.IsNullOrEmpty(it.Sub)) texts.Children.Add(new TextBlock { Text = it.Sub, FontSize = 11.5, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            g.Children.Add(texts);
            var hint = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Hidden, Tag = "hint" };
            if (it.Path != null && it.Group != Groups.Web) hint.Children.Add(KeyChip("Ctrl+Enter", "folder"));
            hint.Children.Add(KeyChip("Enter", it.Hint.ToLowerInvariant()));
            Grid.SetColumn(hint, 2); g.Children.Add(hint);
            b.Child = g;
            b.MouseEnter += (s, e) => { if (sel != index) b.Background = Pal.Tint(90, "#2E2639"); };
            b.MouseLeave += (s, e) => { if (sel != index) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => { Select(index); Go((Keyboard.Modifiers & ModifierKeys.Control) != 0); };
            return b;
        }
        static FrameworkElement KeyChip(string key, string what)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            sp.Children.Add(new Border { Background = Pal.B("#2A2333"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1),
                Child = new TextBlock { Text = key, FontSize = 10.5, Foreground = Ui.Res("Text") } });
            sp.Children.Add(new TextBlock { Text = what, FontSize = 11, Foreground = Ui.Res("Muted"), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }
        // the words you typed in bold accent
        static void Highlight(TextBlock tb, string text, List<string> words)
        {
            tb.Inlines.Clear(); text = text ?? "";
            var marks = new bool[text.Length]; var low = text.ToLowerInvariant();
            if (words != null) foreach (var w in words) { if (string.IsNullOrEmpty(w)) continue; int p = low.IndexOf(w, StringComparison.Ordinal); if (p >= 0) for (int k = p; k < p + w.Length && k < marks.Length; k++) marks[k] = true; }
            int i = 0;
            while (i < text.Length)
            {
                int j = i; while (j < text.Length && marks[j] == marks[i]) j++;
                var run = new Run(text.Substring(i, j - i));
                if (marks[i]) { run.FontWeight = FontWeights.SemiBold; run.Foreground = Accent.Brush; }
                tb.Inlines.Add(run); i = j;
            }
        }
        void Select(int i)
        {
            if (rows.Count == 0) { sel = -1; return; }
            i = Math.Max(0, Math.Min(rows.Count - 1, i));
            for (int k = 0; k < rows.Count; k++)
            {
                bool on = k == i; var b = rows[k];
                b.Background = on ? Pal.B("#2E2639") : Brushes.Transparent;
                b.BorderBrush = on ? Accent.Brush : Brushes.Transparent;
                var g = b.Child as Grid; if (g == null) continue;
                foreach (var c in g.Children.OfType<FrameworkElement>()) if ((c.Tag as string) == "hint") c.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            }
            sel = i;
            if (!Snap.On) rows[i].BringIntoView();
        }
        public Result Selected { get { return sel >= 0 && sel < items.Count ? items[sel] : null; } }
        public int SelectedIndex { get { return sel; } }

        void Keys(object s, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (key)
            {
                case Key.Escape: e.Handled = true; HideNow(); return;
                case Key.Down: e.Handled = true; Select(sel + 1); return;
                case Key.Up: e.Handled = true; Select(sel - 1); return;
                case Key.PageDown: e.Handled = true; Select(sel + 6); return;
                case Key.PageUp: e.Handled = true; Select(sel - 6); return;
                case Key.Tab: e.Handled = true; JumpGroup(shift ? -1 : 1); return;
                case Key.Enter: e.Handled = true; Go(ctrl); return;
                case Key.C:
                    if (ctrl && shift && Selected != null && CopyPath != null) { e.Handled = true; var err = CopyPath(Selected); if (err == null) HideNow(); }
                    return;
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
            var r = Selected; if (r == null || Pick == null) return;
            if (folder && r.Path == null) return;
            HideNow();
            var err = Pick(r, folder);
            if (err != null && Failed != null) Failed(err);
        }
        public Action<string> Failed;

        public void UpdateStatus()
        {
            if (Status == null) return;
            var st = Status(); if (st == null || st.Length < 2) return;
            status.Text = st[1];
            statusIconHost.Child = Icons.Make(Icons.Has(st[0]) ? st[0] : "hard-drive", 12, st[0] == "spinner" || st[0] == "pause" ? Accent.Brush : (Brush)Ui.Res("Muted"));
            if (Last != null && Last.FileTotal > 0 && !string.IsNullOrEmpty(Last.Text))
                status.Text = Last.FileTotal.ToString("#,0", CultureInfo.InvariantCulture) + (Last.FileTotal == 1 ? " match" : " matches") + " in " + Last.FileMs.ToString(Last.FileMs < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms   ·   " + st[1];
        }
    }
}
