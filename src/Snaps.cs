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
                // 1.4: saving a search (the strip under the box), a saved search found by its name, documents inside files
                p.Text = "ext:pdf invoice dm:month"; p.Run(); p.ShowSaveBar(p.Text, null); p.SaveName = "This month's invoices";
                Snap.Save(p, Path.Combine(dir, "popup-save-" + look + ".png"), p.Width, 0); p.CancelSave();
                shot("receipts", "saved-typed");
                shot("content: quarterly revenue", "content-docs");
                shot("content: \"quarterly revenue\" -draft", "content-exact");   // 1.7: exact words, a word left out, .ppt / .xls / .epub / .rtf
                shot("content: \"rent paid\" ext:xls;ppt", "content-exact-filter");
                p.Text = ""; p.Run(); p.HoverRow(3); Snap.Save(p, Path.Combine(dir, "popup-saved-hover-" + look + ".png"), p.Width, 0); p.HoverRow(-1);
                // 1.2: inside files, and a pinned result on top of a search
                shot("content: invoice total", "content");
                shot("budget", "pinned");
                shot("back", "results");
                p.HoverRow(3); Snap.Save(p, Path.Combine(dir, "popup-results-hover-" + look + ".png"), p.Width, 0);
                // 1.3: the filter pills (Documents + This week on, made with the pills themselves)
                p.Text = "invoice"; p.ToggleFilter(SearchPopup.Filters[2]); p.ToggleFilter(SearchPopup.Filters[6]); p.Run(); Snap.Save(p, Path.Combine(dir, "popup-pills-" + look + ".png"), p.Width, 0);
                shot("2 * (3 + 4)^2 / 7", "calculator");
                shot("10 km to mi", "units");
                shot(">", "hallow");
                shot("ext:pdf invoice", "filters");
                shot("regex:^invoice-10\\d[0-4]\\.pdf$", "regex");
                shot("notpad", "fuzzy");
                // 1.5: folder sizes (size: on folders, sizes on the folder rows) and wildcards inside words
                shot("folder: size:>1gb", "folder-sizes");
                shot("b?ck*2026", "wildcard");
                // 1.6: renaming (F2) - the strip, and a name Windows won't take; several results picked with Ctrl+click
                p.Text = "invoice-10"; p.Run(); p.SelectIndex(p.Last.Items.FindIndex(Groups.IsFile)); p.ShowRenameBar();
                Snap.Save(p, Path.Combine(dir, "popup-rename-" + look + ".png"), p.Width, 0);
                p.RenameName = "invoice 1041?.pdf"; Snap.Save(p, Path.Combine(dir, "popup-rename-problem-" + look + ".png"), p.Width, 0); p.CancelRename();
                p.Text = "invoice-10"; p.Run(); { int f0 = p.Last.Items.FindIndex(Groups.IsFile); p.SelectIndex(f0); p.ToggleMark(f0 + 1); p.ToggleMark(f0 + 3); p.ToggleMark(f0 + 4); }
                Snap.Save(p, Path.Combine(dir, "popup-many-" + look + ".png"), p.Width, 0); p.ClearMarks();
                c.Index.SnapWalking(true, 812344, 0, "C:");
                shot("budget 2026", "indexing");
                c.Index.SnapReady(sample);
                // 1.1: scoped to one folder (--in), the preview pane (Ctrl+P)
                p.Scope = @"C:\Users\Alex\Documents"; shot("", "scoped"); shot("invoice", "scoped-search"); p.Scope = null;
                p.PreviewOn = true;
                shot("website\\readme.md", "preview-text");
                shot("server.cs", "preview-longlines");
                shot("aurora", "preview-image");
                // (1.4 put a saved search on top for "invoices" - pick the folder row, whose size 1.5 shows in the pane)
                p.Text = "invoices"; p.Run(); p.SelectIndex(p.Last.Items.FindIndex(x => x.IsDir)); Snap.Save(p, Path.Combine(dir, "popup-preview-folder-" + look + ".png"), p.Width, 0);
                p.PreviewOn = false;
                p.Close();

                var mw = new MainWindow(c);
                foreach (var page in new[] { "index", "content", "saved", "settings", "tips" })
                {
                    mw.Go(page);
                    Snap.Save(mw, Path.Combine(dir, "main-" + page + "-" + look + ".png"), 900, 0);
                }
                // 1.3: the narrowest the window goes
                mw.Go("index"); Snap.Save(mw, Path.Combine(dir, "main-narrow-" + look + ".png"), mw.MinWidth, 760);
                mw.Go("settings"); Snap.Save(mw, Path.Combine(dir, "main-settings-narrow-" + look + ".png"), mw.MinWidth, 760);
                // 1.4: saved searches - narrow, and a row under the mouse
                mw.Go("saved"); Snap.Save(mw, Path.Combine(dir, "main-saved-narrow-" + look + ".png"), mw.MinWidth, 0);
                mw.Go("saved"); mw.SnapHoverFirstSaved(); Snap.Save(mw, Path.Combine(dir, "main-saved-hover-" + look + ".png"), 900, 0);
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
            if (ext == ".cs") p.Lines = new List<string> { "// back-end/server.cs - a tiny HTTP server for the website project (long lines on purpose: 1.2 wraps them instead of cutting them off)", "using System; using System.Net; using System.Text; using System.Threading.Tasks; using System.Collections.Generic;", "", "static readonly Dictionary<string, string> Types = new Dictionary<string, string> { { \".html\", \"text/html\" }, { \".css\", \"text/css\" }, { \".js\", \"application/javascript\" } };", "", "public static async Task Serve(HttpListener l) { while (true) { var ctx = await l.GetContextAsync(); Respond(ctx); } }" };
            else if (ext == ".md") p.Lines = new List<string> { "# website", "", "A small personal site - plain HTML, CSS and a little", "JavaScript. No build step.", "", "## Run it", "", "    npx serve src", "", "## Folders", "", "- src/      the pages and app.js", "- assets/   pictures and fonts", "", "## Notes", "", "Back button styles live in back-button.css." };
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
            c.Index.LastCatchUp = When.ToUniversalTime().AddHours(-3); c.Index.LastCatchUpSeconds = 1.4; c.Index.CatchUpFolders = 18422; c.Index.CatchUpChanged = 37;   // 1.6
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
            // 1.2: made-up history, pins and an inside-files index (memory only; existence is checked against the made-up index)
            c.Searcher.FileExists = p => { var id = sample.Find(p); return id >= 0 && !sample.IsDir(id); };
            c.Searcher.DirExists = p => { var id = sample.Find(p); return id >= 0 && sample.IsDir(id); };
            c.Searcher.RecentRoots = () => new List<string> { @"C:\Users\Alex\Documents", @"C:\Users\Alex\Downloads" };
            c.S.RememberOpened = true;
            c.History.Note(@"C:\Users\Alex\Projects\website\README.md", false, now - 50); c.History.Note(@"C:\Users\Alex\Projects\website\README.md", false, now - 45);
            c.History.Note(@"C:\Users\Alex\Documents\Invoices\invoice-1041.pdf", false, now - 300);
            c.History.Note(@"C:\Users\Alex\Projects\back-end", true, now - 200); c.History.Note(@"C:\Users\Alex\Projects\back-end", true, now - 100); c.History.Note(@"C:\Users\Alex\Projects\back-end\server.cs", false, now - 90);
            c.History.Note(@"C:\Users\Alex\Pictures\Backgrounds", true, now - 2000); c.History.Note(@"C:\Users\Alex\Pictures\Backgrounds", true, now - 1000);
            c.History.Data.Pins.Add(new Pin { Kind = "file", Title = "Budget 2026.xlsx", Path = @"C:\Users\Alex\Documents\Budget 2026.xlsx", Target = @"C:\Users\Alex\Documents\Budget 2026.xlsx", Added = now - 5000 });
            c.History.Data.Pins.Add(new Pin { Kind = "folder", Title = "website", Path = @"C:\Users\Alex\Projects\website", Target = @"C:\Users\Alex\Projects\website", Added = now - 4000 });
            c.History.Data.Pins.Add(new Pin { Kind = "app", Title = "Visual Studio Code", AppId = "app:visual studio code", Added = now - 3000 });
            c.S.ContentOn = true; c.S.ContentFolders.Add(@"C:\Users\Alex\Documents"); c.S.ContentFolders.Add(@"C:\Users\Alex\Projects");
            var ci = new ContentIndex { BuiltUtc = When.ToUniversalTime().AddMinutes(-12), Folders = c.S.ContentFolders.ToList() };
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // 1.7: what the made-up files say (nothing is read)
            Action<string, string, long> cf = (path, text, ago) => { texts[path] = text; ci.Files.Add(new ContentFile { Path = path, Size = text.Length, MTicks = When.ToUniversalTime().AddMinutes(-ago).Ticks, Words = ContentIndex.Tokenize(text).Select(ci.Id).ToArray() }); };
            cf(@"C:\Users\Alex\Documents\Notes\freelance.md", "# Freelance\n\nInvoice total for October: 2,450 EUR - send the invoice to the client by Friday", 300);
            cf(@"C:\Users\Alex\Projects\back-end\billing.cs", "// billing\ndecimal InvoiceTotal(Invoice invoice) { return invoice.Lines.Sum(l => l.Total); }  // invoice total with tax", 1200);
            cf(@"C:\Users\Alex\Documents\Notes\todo.txt", "renew the domain\ncheck the invoice total from the hosting company", 4000);
            cf(@"C:\Users\Alex\Projects\website\src\app.js", "const total = items.reduce((a, b) => a + b.price, 0);", 60);
            // 1.4: documents in the made-up inside-files index (nothing is read - their "text" is right here)
            cf(@"C:\Users\Alex\Documents\Work\Quarterly report.docx", "Quarterly report - revenue grew 12% this quarter; the invoice total for the year", 900);
            cf(@"C:\Users\Alex\Documents\Work\Revenue 2026.xlsx", "Month Revenue Costs\nJanuary 4200 1800 quarterly total", 2500);
            cf(@"C:\Users\Alex\Documents\Invoices\invoice-1041.pdf", "Invoice 1041 - website work - total 2,450 EUR - quarterly revenue share", 300);
            cf(@"C:\Users\Alex\Documents\Work\Kick-off.pptx", "Kick-off\nAgenda\ngoals for the quarterly revenue review", 6000);
            cf(@"C:\Users\Alex\Documents\Work\Revenue plan (draft).docx", "Draft - quarterly revenue plan", 100);
            cf(@"C:\Users\Alex\Documents\Archive\Review 2003.ppt", "Year in review\nThe quarterly revenue was up in every region, and the new shop opened in May", 7000);
            cf(@"C:\Users\Alex\Documents\Archive\Household 2004.xls", "Household\nDate What Amount\n2004-03-01 Rent paid 640.00\n2004-03-04 Phone 31.90", 8000);
            cf(@"C:\Users\Alex\Documents\Books\Small business basics.epub", "Small business basics\nChapter 4\nWrite down the quarterly revenue before anything else.", 7500);
            // 1.4: made-up saved and recent searches
            c.History.Data.Saved.Add(new SavedSearch { Name = "This month's invoices", Query = "ext:pdf invoice dm:month", Pinned = true, Added = now - 9000 });
            c.History.Data.Saved.Add(new SavedSearch { Name = "Big videos", Query = "ext:mp4;mkv;mov size:>1gb", Added = now - 8000, Used = now - 600 });
            c.History.Data.Saved.Add(new SavedSearch { Name = "Website readmes", Query = "readme", Scope = @"C:\Users\Alex\Projects\website", Added = now - 7000 });
            c.History.Data.Saved.Add(new SavedSearch { Name = "Receipts this year", Query = "receipt dm:year", Added = now - 6500 });
            c.S.RememberSearches = true;
            c.History.NoteSearch("in:projects todo", null, now - 400); c.History.NoteSearch("budget 2026", null, now - 120); c.History.NoteSearch("server.cs", null, now - 30);
            ci.Seal(); c.Content.Live = ci; c.Content.State = "ready";
            c.Searcher.Texts.Fake = path => { string s; return texts.TryGetValue(path, out s) ? s : null; };
            return c;
        }
    }
}
