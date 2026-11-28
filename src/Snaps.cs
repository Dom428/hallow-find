// Hallow Find - "--snap <folder>": every window drawn to PNGs in dark and light, from made-up data only: an invented file tree
// (Synthetic.Sample), invented apps and invented Hallow apps' menus. Nothing is saved; no hotkey, tray, pipe, index file or launch.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace HallowFind
{
    public static class Snaps
    {
        public static readonly DateTime When = new DateTime(2026, 11, 27, 22, 15, 0, DateTimeKind.Local);

        public static void All(Application app, string dir)
        {
            Directory.CreateDirectory(dir);
            var sample = Synthetic.Sample(When.ToUniversalTime());
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Accent.Hex = Accent.Own; Program.LoadTheme(app);
                var look = light ? "light" : "dark";
                var c = Seeded(sample);
                var p = c.MakePopup(); p.Sync = true;
                Action<string, string> shot = (text, name) => { p.Text = text; p.Run(); Snap.Save(p, Path.Combine(dir, "popup-" + name + "-" + look + ".png"), p.Width, 0); };
                shot("", "empty");
                shot("back", "results");
                shot("2 * (3 + 4)^2 / 7", "calculator");
                shot("10 km to mi", "units");
                shot(">", "hallow");
                shot("ext:pdf invoice", "filters");
                shot("regex:^invoice-10\\d[0-4]\\.pdf$", "regex");
                shot("notpad", "fuzzy");
                c.Index.SnapWalking(true, 812344, 0, "C:");
                shot("budget 2026", "indexing");
                c.Index.SnapReady(sample);
                // 1.1: scoped to one folder (--in), the preview pane (Ctrl+P)
                p.Scope = @"C:\Users\Alex\Documents"; shot("", "scoped"); shot("invoice", "scoped-search"); p.Scope = null;
                p.PreviewOn = true;
                shot("website\\readme.md", "preview-text");
                shot("aurora", "preview-image");
                shot("invoices", "preview-folder");
                p.PreviewOn = false;
                p.Close();

                var mw = new MainWindow(c);
                foreach (var page in new[] { "index", "settings", "tips" })
                {
                    mw.Go(page);
                    Snap.Save(mw, Path.Combine(dir, "main-" + page + "-" + look + ".png"), 900, 0);
                }
                c.Index.SnapWalking(false, 118402, 190000, "C:");
                mw.Go("index");
                Snap.Save(mw, Path.Combine(dir, "main-index-progress-" + look + ".png"), 900, 0);
                c.Index.SnapReady(sample);
                mw.CloseForReal();

                var n = new Notice(); n.SetMessage("check", "Copied 14 to the clipboard");
                Snap.Save(n, Path.Combine(dir, "notice-" + look + ".png"), 360, 0); n.Close();
            }
            Console.WriteLine("Snapshots in " + dir);
        }

        // the preview pane in --snap: made-up contents for the made-up files (nothing is read from the disk)
        public static PreviewInfo FakePreview(string path, bool dir)
        {
            var p = new PreviewInfo { Path = path, Name = Path.GetFileName(path), IsDir = dir, Modified = When.AddDays(-3).AddHours(-2), Created = When.AddDays(-40) };
            if (dir) return p;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            p.Size = ext == ".jpg" ? 4200000 : 3400;
            if (ext == ".md") p.Lines = new List<string> { "# website", "", "A small personal site - plain HTML, CSS and a little", "JavaScript. No build step.", "", "## Run it", "", "    npx serve src", "", "## Folders", "", "- src/      the pages and app.js", "- assets/   pictures and fonts", "", "## Notes", "", "Back button styles live in back-button.css." };
            else if (Preview.ImageExts.Contains(ext)) p.Image = MadeUpPicture();
            return p;
        }
        static System.Windows.Media.ImageSource MadeUpPicture()
        {
            var dv = new System.Windows.Media.DrawingVisual();
            using (var g = dv.RenderOpen())
            {
                var sky = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(12, 20, 48), System.Windows.Media.Color.FromRgb(40, 110, 120), 90);
                g.DrawRectangle(sky, null, new Rect(0, 0, 270, 180));
                var glow = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromArgb(0, 80, 255, 160), System.Windows.Media.Color.FromArgb(170, 80, 255, 160), 0);
                for (int k = 0; k < 5; k++) g.DrawEllipse(glow, null, new Point(60 + k * 45, 70 + (k % 2) * 14), 70, 18);
                g.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(10, 14, 22)), null, new Rect(0, 150, 270, 30));
                var hill = new System.Windows.Media.StreamGeometry();
                using (var c = hill.Open()) { c.BeginFigure(new Point(0, 160), true, true); c.LineTo(new Point(70, 128), true, false); c.LineTo(new Point(130, 150), true, false); c.LineTo(new Point(200, 120), true, false); c.LineTo(new Point(270, 152), true, false); c.LineTo(new Point(270, 180), true, false); c.LineTo(new Point(0, 180), true, false); }
                g.DrawGeometry(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 22, 30)), null, hill);
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(270, 180, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(dv); bmp.Freeze(); return bmp;
        }

        // a controller on made-up data (memory only - never saved, nothing launched)
        public static Controller Seeded(FileIndex sample)
        {
            var c = new Controller(true);
            c.Now = () => When;
            c.Index.SnapReady(sample); c.Index.SnapWatchers = 23;
            c.Hallow.RefreshNow();
            c.S.Excludes.Add(@"C:\Users\Alex\Videos\Raw footage");
            c.S.Excludes.Add(@"D:\VM images");
            c.S.Removable.Add(new KnownDrive { Id = "vol:5EED1234", Label = "Holiday stick" });
            c.S.Removable.Add(new KnownDrive { Id = "vol:0BADF00D", Label = "Camera card" });
            c.S.NetworkShares.Add(@"\\nas\photos");
            int now = Native.Minutes(When.ToUniversalTime());
            c.S.Apps["app:notepad"] = new AppUse { Count = 12, Last = now - 30 };
            c.S.Apps["app:visual studio code"] = new AppUse { Count = 30, Last = now - 120 };
            c.S.Apps["app:photos"] = new AppUse { Count = 3, Last = now - 2000 };
            c.S.Apps["app:terminal"] = new AppUse { Count = 8, Last = now - 600 };
            return c;
        }
    }
}
