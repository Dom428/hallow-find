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
                c.Index.SnapWalking(true, 812344, 0, "C:");
                shot("budget 2026", "indexing");
                c.Index.SnapReady(sample);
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

        // a controller on made-up data (memory only - never saved, nothing launched)
        public static Controller Seeded(FileIndex sample)
        {
            var c = new Controller(true);
            c.Now = () => When;
            c.Index.SnapReady(sample); c.Index.SnapWatchers = 23;
            c.Hallow.RefreshNow();
            c.S.Excludes.Add(@"C:\Users\Alex\Videos\Raw footage");
            c.S.Excludes.Add(@"D:\VM images");
            int now = Native.Minutes(When.ToUniversalTime());
            c.S.Apps["app:notepad"] = new AppUse { Count = 12, Last = now - 30 };
            c.S.Apps["app:visual studio code"] = new AppUse { Count = 30, Last = now - 120 };
            c.S.Apps["app:photos"] = new AppUse { Count = 3, Last = now - 2000 };
            c.S.Apps["app:terminal"] = new AppUse { Count = 8, Last = now - 600 };
            return c;
        }
    }
}
