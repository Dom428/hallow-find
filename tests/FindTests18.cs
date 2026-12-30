// Hallow Find 1.8 tests: the new look (Graphite) - every page has an icon in the bar on the left, they all fit the smallest window,
// a click on one opens its page, the greys are neutral and the text is readable.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HallowFind.Tests
{
    public static class Tests18
    {
        public static void All(Action<bool, string> Ok)
        {
            bool snap = Snap.On, keep = Look.IsLight; Snap.On = true; FindSettings.Frozen = true;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current); var tag = "1.8 look, " + (light ? "light" : "dark") + ": ";
                Func<string, Color> col = k => ((SolidColorBrush)Ui.Res(k)).Color; Func<Color, string> hex = x => "#" + x.R.ToString("X2") + x.G.ToString("X2") + x.B.ToString("X2");
                var tinted = new[] { "Bg", "Panel", "PanelHi", "Line", "BarLine", "Text", "Muted" }.Where(k => { var x = col(k); return x.R > x.G + 2; }).ToList();
                Ok(tinted.Count == 0, tag + "no purple in the greys " + string.Join(", ", tinted));
                Ok(new[] { "Bg", "Panel", "PanelHi" }.All(b => new[] { "Text", "Muted" }.All(t => Look.Contrast(hex(col(t)), hex(col(b))) >= 4.5)), tag + "text is at least 4.5:1");
                var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime())); var mw = new MainWindow(c); mw.Go("index");
                List<RailButton> all = null; double last = 0, room = 0, right = 0; string path = Path.Combine(Paths.TestRoot, "look18.png");
                Snap.Save(mw, path, mw.MinWidth, mw.MinHeight - 40, v =>
                {
                    var rail = Find<Rail>(v).First(); rail.Fit(); rail.UpdateLayout(); all = rail.Pages.Children.OfType<RailButton>().Concat(rail.End.Children.OfType<RailButton>()).ToList();
                    var l = rail.Pages.Children.OfType<RailButton>().Last(); last = l.TranslatePoint(new Point(0, l.ActualHeight), rail).Y; room = rail.ActualHeight - rail.End.ActualHeight;
                    var open = Find<Button>(v).First(b => b.Content as string == "Open search"); right = open.TranslatePoint(new Point(open.ActualWidth, 0), (UIElement)v).X;
                });
                try { File.Delete(path); } catch { }
                Ok(all.Count == 5 && all.All(b => b.Icon != null && b.ToolTip is string && AutomationProperties.GetName(b).Length > 0), tag + "every page has an icon, a tooltip and a name for screen readers (" + string.Join(", ", all.Select(b => AutomationProperties.GetName(b))) + ")");
                Ok(last > 200 && last <= room && right > 400 && right <= mw.MinWidth, tag + "the icons and Open search fit at the smallest window (" + Math.Round(last) + " of " + Math.Round(room) + ")");
                foreach (var b in all) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); if (mw.Page != (string)b.Tag || all.Count(x => x.IsChecked == true) != 1 || b.IsChecked != true) { Ok(false, tag + "a click opens " + b.Tag); break; } }
                Ok(mw.Page == "settings", tag + "a click on each icon opens its page, Settings last");
                mw.CloseForReal(); c.Index.Dispose();
            }
            Look.IsLight = keep; Snap.On = snap; Program.LoadTheme(Application.Current);
        }
        static IEnumerable<T> Find<T>(DependencyObject d) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var ch = VisualTreeHelper.GetChild(d, i); var t = ch as T; if (t != null) yield return t; foreach (var x in Find<T>(ch)) yield return x; }
        }
    }
}
