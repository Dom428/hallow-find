// Hallow Find 1.2 tests: search inside files (tokens, the inverted index, the background indexer - pause, incremental refresh,
// size cap, never .env / binaries / node_modules, DPAPI-encrypted content.bin), recent files and frequent folders, pins, the text
// preview that wraps long lines, and status (counts only). Same rules as FindTests.cs: only files inside the test folder, nothing is
// launched (RecordingLauncher), and every file and folder made here is deleted again by name - never a recursive delete.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HallowFind.Tests
{
    public static class Tests12
    {
        static Action<bool, string> Ok;
        static readonly List<string> files = new List<string>(), dirs = new List<string>();
        static string Root;

        public static void All(Action<bool, string> ok)
        {
            Ok = ok; Root = Path.Combine(Paths.TestRoot, "v12");
            try { Tokens(); IndexMath(); Indexer(); HistoryStore(); SearcherGroups(); PopupBits(); }
            finally { Cleanup(); }
        }
        static string D(string rel) { var p = Path.Combine(Root, rel).TrimEnd('\\'); for (var x = p; x.Length > Paths.TestRoot.Length; x = Path.GetDirectoryName(x)) if (!dirs.Contains(x)) dirs.Add(x); Directory.CreateDirectory(p); return p; }
        static string F(string rel, string text) { var p = Path.Combine(Root, rel); D(Path.GetDirectoryName(rel)); File.WriteAllText(p, text, new UTF8Encoding(false)); if (!files.Contains(p)) files.Add(p); return p; }
        static void Cleanup()
        {
            foreach (var f in files) try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var n in new[] { "content.bin", "content.bin.tmp", "content-a.bin", "content-a.bin.tmp", "history.json", "history.json.tmp", "history-t.json", "history-t.json.tmp" })
                try { var p = Path.Combine(Paths.IndexDir, n); if (File.Exists(p)) File.Delete(p); } catch { }
            foreach (var d in dirs.OrderByDescending(x => x.Length)) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }

        // ---------------- words
        static void Tokens()
        {
            var t = ContentIndex.Tokenize("Invoice_Total = 2,450 EUR; invoiceTotal x Ärger CAFÉ");
            Ok(t.Contains("invoice_total") && t.Contains("450") && t.Contains("eur") && t.Contains("invoicetotal") && t.Contains("ärger") && t.Contains("café") && !t.Contains("x"), "inside files: words are letters / digits / _, lower case, 2+ characters (" + string.Join(" ", t) + ")");
            Ok(ContentIndex.QueryWords("content-ish: Invoice  TOTAL invoice").SequenceEqual(new[] { "content", "ish", "invoice", "total" }), "the words typed after content:");
            Ok(ContentIndexer.Wanted(@"C:\a\notes.md", 100, 1024) && ContentIndexer.Wanted(@"C:\a\main.cs", 100, 1024) && !ContentIndexer.Wanted(@"C:\a\photo.png", 100, 1024) && !ContentIndexer.Wanted(@"C:\a\big.txt", 5000, 1024), "plain-text and code types only, under the size cap");
            Ok(!ContentIndexer.Wanted(@"C:\a\.env", 10, 1024) && !ContentIndexer.Wanted(@"C:\a\.env.local", 10, 1024) && !ContentIndexer.Wanted(@"C:\a\prod.env", 10, 1024), "never .env files (secrets live there)");
        }
        static void IndexMath()
        {
            var ix = new ContentIndex();
            Action<string, string> add = (p, text) => ix.Files.Add(new ContentFile { Path = p, Words = ContentIndex.Tokenize(text).Select(ix.Id).ToArray() });
            add(@"C:\n\a.txt", "invoice total october"); add(@"C:\n\b.txt", "invoices are due"); add(@"C:\n\c.txt", "the total is wrong");
            ix.Seal();
            Func<List<int>, string> names = l => string.Join(",", l.OrderBy(x => x).Select(i => Path.GetFileName(ix.Files[i].Path)));
            Ok(names(ix.Match(new List<string> { "invoice" }, true)) == "a.txt" && names(ix.Match(new List<string> { "invoice" }, false)) == "a.txt,b.txt", "whole word vs start of a word (invoice -> invoices)");
            Ok(names(ix.Match(new List<string> { "invoice", "total" }, false)) == "a.txt" && names(ix.Match(new List<string> { "tot" }, false)) == "a.txt,c.txt", "every word must be there; the last can be a start");
            Ok(ix.Match(new List<string> { "nothing" }, false).Count == 0 && ix.Match(new List<string>(), false).Count == 0, "no match, no words: nothing");
        }

        // ---------------- the background indexer on real files in the test folder
        static void Indexer()
        {
            F(@"notes\freelance.md", "# Freelance\n\nInvoice total for October: 2,450 EUR\nsend the invoice by Friday");
            F(@"notes\todo.txt", "renew the domain\ncheck hosting bill");
            F(@"code\billing.cs", "decimal InvoiceTotal(Invoice invoice) { return invoice.Lines.Sum(l => l.Total); }");
            F(@"code\.env", "API_KEY=ENV-SECRET-MARKER-q7");
            F(@"code\node_modules\lib\index.js", "module.exports = 'NODEMOD-MARKER-z3';");
            F(@"code\big.txt", "BIGFILE-MARKER " + new string('a', 3000));
            var bin = Path.Combine(D("code"), "data.txt"); File.WriteAllBytes(bin, new byte[] { 0x42, 0x49, 0x4E, 0x0, 0x41 }); files.Add(bin);
            F(@"skipme\private.txt", "SKIPPED-MARKER-k1");
            var file = Path.Combine(Paths.IndexDir, "content-a.bin");
            bool paused = true;
            var x = new ContentIndexer { File = file, Folders = () => new List<string> { Path.Combine(Root, "notes"), Path.Combine(Root, "code"), Path.Combine(Root, "skipme") }, MaxBytes = () => 2048, Paused = () => paused, Excluded = p => p.EndsWith("skipme") };
            x.Refresh(); Thread.Sleep(400);
            Ok(x.Running && x.State == "paused" && x.Read == 0, "inside files: waits while a game / full-screen app runs (nothing read)");
            paused = false;
            Ok(x.Wait(15000) && !x.Running && x.State == "ready", "it finishes, and its thread ends (nothing left running)");
            Ok(x.ThreadId != Thread.CurrentThread.ManagedThreadId, "built on its own (background-mode) thread");
            var live = x.Live; var paths = live.Files.Where(f => !f.Binary).Select(f => Path.GetFileName(f.Path)).OrderBy(n => n).ToList();
            Ok(string.Join(",", paths) == "billing.cs,freelance.md,todo.txt", "read: the text and code files; left out: .env, node_modules, a file over the cap, a binary, an excluded folder (" + string.Join(",", paths) + ")");
            int total; var hits = ContentIndexer.Search(live, new List<string> { "invoice", "total" }, 8, out total);
            Ok(total == 2 && hits.Any(h => h.Path.EndsWith("freelance.md")) && hits.Any(h => h.Path.EndsWith("billing.cs")), "content: invoice total -> the note and the code file");
            Ok(ContentIndexer.Search(live, new List<string> { "env" }, 8, out total).Count == 0 && ContentIndexer.Search(live, new List<string> { "nodemod" }, 8, out total).Count == 0 && ContentIndexer.Search(live, new List<string> { "bigfile" }, 8, out total).Count == 0, "secrets in .env, node_modules and big files aren't searchable");
            var snip = ContentIndex.Snippet(Path.Combine(Root, @"notes\freelance.md"), new List<string> { "october" }, 4096);
            Ok(snip != null && snip.StartsWith("line 3:") && snip.Contains("Invoice total for October"), "the result shows the line with the word (" + snip + ")");
            // content.bin: encrypted, loads back
            var raw = File.ReadAllBytes(file);
            Ok(!Encoding.UTF8.GetString(raw).Contains("freelance") && !Encoding.UTF8.GetString(raw).Contains("invoice"), "content.bin holds no readable words or paths (DPAPI)");
            var back = ContentIndex.Load(file);
            Ok(back != null && back.TextFiles == 3 && back.Files.Count == 4 && back.Match(new List<string> { "hosting" }, false).Count == 1, "content.bin loads back and searches the same");
            // incremental: only the changed file is read again
            File.WriteAllText(Path.Combine(Root, @"notes\todo.txt"), "renew the domain\ncheck hosting bill\nZEBRAWORD", new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(Path.Combine(Root, @"notes\todo.txt"), DateTime.UtcNow.AddMinutes(1));
            x.Refresh(); x.Wait(15000);
            Ok(x.Read == 1 && ContentIndexer.Search(x.Live, new List<string> { "zebraword" }, 8, out total).Count == 1 && ContentIndexer.Search(x.Live, new List<string> { "friday" }, 8, out total).Count == 1, "a refresh reads only the file that changed (" + x.Read + " read)");
            x.Clear();
            Ok(!File.Exists(file) && x.Live == null && x.State == "off", "turning it off deletes content.bin");
            var y = new ContentIndexer { Folders = () => new List<string> { Path.Combine(Root, "code") } };
            y.Refresh(); Thread.Sleep(5); y.Stop(); Ok(y.Wait(10000), "it stops when asked (quit)");
        }

        // ---------------- recent files, frequent folders, pins
        static void HistoryStore()
        {
            var hf = Path.Combine(Paths.IndexDir, "history-t.json");
            var h = new History(hf); int now = 30000000;
            h.Note(@"C:\x\a.txt", false, now - 100); h.Note(@"C:\x\b.txt", false, now - 10); h.Note(@"C:\y", true, now - 5); h.Note(@"C:\y", true, now - 4); h.Note(@"C:\x\a.txt", false, now - 1);
            var rec = h.RecentFiles(5, p => true);
            Ok(rec.Select(o => o.Path).SequenceEqual(new[] { @"C:\x\a.txt", @"C:\x\b.txt" }), "recent files: newest first");
            var fr = h.FrequentFolders(5, now, p => true);
            Ok(fr.Count == 2 && fr[0].Path == @"C:\x" && fr[0].Count == 3 && fr[1].Path == @"C:\y", "frequent folders: opening a file counts for its folder too; most often first");
            Ok(h.RecentFiles(5, p => p.EndsWith("b.txt")).Count == 1, "files that are gone aren't shown");
            Ok(History.Frecency(new Opened { Count = 4, Last = now - 7 * 1440 }, now) < History.Frecency(new Opened { Count = 3, Last = now }, now), "older opens count less (a week halves them)");
            for (int i = 0; i < 80; i++) h.Note(@"C:\many\f" + i + ".txt", false, now + i);
            Ok(h.Data.Files.Count <= History.MaxFiles && h.Data.Folders.Count <= History.MaxFolders, "kept small (60 files, 60 folders at most)");
            h.Save(); var h2 = new History(hf); h2.Load();
            Ok(h2.Data.Files.Count == h.Data.Files.Count && h2.Data.Folders.Any(f => f.Path == @"C:\y"), "history.json round trip (local only, next to the index)");
            var file = new Result { Group = Groups.Files, Title = "a.txt", Path = @"C:\x\a.txt", Target = @"C:\x\a.txt" };
            Ok(h.Toggle(file, now) == true && h.IsPinned(file) && h.Toggle(file, now) == false && !h.IsPinned(file), "pin and unpin a file");
            Ok(History.PinFor(new Result { Group = Groups.Calc, Title = "= 4", Copy = "4" }, now) == null && History.PinFor(new Result { Group = Groups.Web, Title = "web", Target = "https://x" }, now) == null, "sums and the web aren't pinned");
            h.Toggle(file, now); h.Toggle(new Result { Group = Groups.Settings, Title = "Bluetooth & devices", Target = "ms-settings:bluetooth", Fa = "bluetooth-b" }, now);
            Ok(h.PinsFor(new[] { "blue" }).Count == 1 && h.PinsFor(new[] { "x" }).Count == 1 && h.PinsFor(null).Count == 2, "pins that match the words (name, or a file's path)");
            h.ClearOpened(); Ok(h.Data.Files.Count == 0 && h.Data.Folders.Count == 0 && h.Pins.Count == 2, "Clear the history: pins stay");
        }

        // ---------------- the search results: empty box, pins on top, content:, history from what you open
        static void SearcherGroups()
        {
            F(@"Downloads\new-download.zip", "zip");
            F(@"Documents\budget plan.txt", "Budget plan for 2027: rent, food, savings");
            F(@"Projects\site\readme.md", "the website readme");
            var s = new IndexService { RootsProvider = () => new List<string> { Paths.TestRoot }, IgnoreDir = Paths.IndexDir, WalkerThreads = 2 };
            s.ExcludesProvider = () => Excludes.Build(new[] { Paths.TestRoot }, null, null, null, null);
            s.Start(false, false); Ok(s.WaitIdle(30000), "a test index for the 1.2 searches");
            var rec = new RecordingLauncher();
            var c = new Controller(false, rec, FakeFamilyLink.Sample(), new FakeProcesses(), Controller.SampleApps());
            c.Searcher.Index = () => s.Live; c.Searcher.RecentRoots = () => new List<string> { Path.Combine(Root, "Downloads"), Path.Combine(Root, "Documents") };
            c.S.RememberOpened = true; c.History.ClearOpened(); foreach (var p in c.History.Pins) c.History.Data.Pins.Clear();
            var r = c.Searcher.Run("");
            Ok(r.Items.Any(x => x.Group == Groups.Recent && x.Title == "new-download.zip") && r.Items.Any(x => x.Group == Groups.Recent && x.Title == "budget plan.txt"), "empty box: Recent files topped up with the newest files in Downloads / Documents (from the index)");
            var readme = Path.Combine(Root, @"Projects\site\readme.md");
            var hit = c.Searcher.Run("readme").Items.First(x => x.Group == Groups.Files && x.Path == readme);
            c.Searcher.Run(hit, false, rec);
            c.Searcher.Run(hit, true, rec);
            Ok(rec.Log.Contains("open " + readme) && c.History.Data.Files.Any(o => o.Path == readme) && c.History.Data.Folders.First(o => o.Path == Path.GetDirectoryName(readme)).Count == 2, "opening a file (and its folder) from the bar is remembered");
            r = c.Searcher.Run("");
            var groups = r.Items.Select(x => x.Group).Distinct().ToList();
            Ok(r.Items.First(x => x.Group == Groups.Recent).Path == readme && groups.Contains(Groups.Frequent) && r.Items.Any(x => x.Group == Groups.Frequent && x.Path == Path.GetDirectoryName(readme)), "empty box: Recent files (opened first) and Frequent folders (" + string.Join(", ", groups) + ")");
            Ok(c.TogglePin(hit) == "Pinned to the top", "Ctrl+Shift+P pins a result");
            r = c.Searcher.Run("");
            Ok(r.Items[0].Group == Groups.Pinned && r.Items[0].Path == readme && r.Items.Count(x => x.Path == readme) == 1, "empty box: pins come first, and aren't shown twice");
            r = c.Searcher.Run("readme");
            Ok(r.Items[0].Group == Groups.Pinned && r.Items.Count(x => x.Path == readme) == 1 && r.Items.Any(x => x.Group == Groups.Files), "a search: the pinned match goes to the top (not twice)");
            r = c.Searcher.Run("budget");
            Ok(r.Items.All(x => x.Group != Groups.Pinned), "pins that don't match the words stay out of the way");
            c.S.RememberOpened = false; r = c.Searcher.Run("");
            Ok(!r.Items.Any(x => x.Group == Groups.Frequent) && !r.Items.Any(x => x.Group == Groups.Recent && x.Path == readme) && r.Items[0].Group == Groups.Pinned, "Remember off: no history shown (pins stay)");
            c.S.RememberOpened = true;
            Ok(c.TogglePin(hit) == "Unpinned" && c.History.Pins.Count == 0, "Ctrl+Shift+P again unpins");
            // content:
            c.S.ContentOn = false;
            r = c.Searcher.Run("content: budget");
            Ok(r.Mode == "content" && r.Items.Count == 0 && r.Notes.Any(n => n.Contains("off")), "content: while it's off says how to turn it on");
            c.S.ContentOn = true; c.S.ContentFolders.Clear(); Ok(c.AddContentFolder(Path.Combine(Root, "Documents")) == null && c.AddContentFolder(@"C:\Windows") != null, "Inside files: folders inside the test folder only (test mode)");
            c.Content.File = null; c.Content.Refresh(); c.Content.Wait(15000);
            r = c.Searcher.Run("content: savings rent");
            Ok(r.Items.Count == 1 && r.Items[0].Group == Groups.Content && r.Items[0].Title == "budget plan.txt" && r.Items[0].Sub.StartsWith("line 1:"), "content: savings rent -> the file and the line (" + (r.Items.Count > 0 ? r.Items[0].Sub : "none") + ")");
            Ok(Groups.IsFile(r.Items[0]) && c.Act(r.Items[0], "copyfile") == null && rec.Log.Last() == "copyfile " + r.Items[0].Path, "file actions work on inside-files (and pinned / recent) rows");
            var st = c.StatusJson();
            Ok(st.Contains("\"contentOn\":true") && st.Contains("\"contentFiles\":1") && st.Contains("\"pins\":0") && !st.Contains("budget") && !st.Contains("savings") && !st.Contains(Root.Replace("\\", "\\\\")), "status: counts only - no words, file names or folders");
            var menu = Family.Json(new Dictionary<string, object> { { "items", c.MenuItems() } });
            Ok(menu.Contains("\"id\":\"content-refresh\"") && c.Invoke("content-refresh") == null, "Hub menu: update search inside files");
            c.Content.Wait(15000);
            c.SetContentOn(false); Ok(c.Content.Live == null, "off: the inside-files index is dropped");
            c.StopForTests(); s.Dispose();
        }

        // ---------------- the popup: pin key / menu, the text preview wraps
        static List<string> Texts(DependencyObject d)
        {
            var l = new List<string>(); if (d == null) return l;
            var t = d as TextBlock; if (t != null) l.Add(t.Text);
            foreach (var o in LogicalTreeHelper.GetChildren(d)) { var dd = o as DependencyObject; if (dd != null) l.AddRange(Texts(dd)); }
            return l;
        }
        static void PopupBits()
        {
            Snap.On = true; FindSettings.Frozen = true;
            var c = Snaps.Seeded(Synthetic.Sample(Snaps.When.ToUniversalTime()));
            var p = c.MakePopup(); p.Sync = true;
            p.Text = ""; p.Run();
            var t = Texts(p.Content as DependencyObject);
            Ok(t.Contains("PINNED") && t.Contains("RECENT APPS") && t.Contains("RECENT FILES") && t.Contains("FREQUENT FOLDERS"), "empty bar: Pinned, Recent apps, Recent files, Frequent folders");
            Ok(p.Last.Items[0].Group == Groups.Pinned && !p.Last.Items.Skip(3).Any(x => x.Group == Groups.Pinned), "pins first");
            p.Text = "backyard"; p.Run(); var first = p.Selected;
            Ok(p.MenuFor(first).Items.OfType<MenuItem>().Any(m => (m.Header as string) == "Pin to the top"), "right-click: Pin to the top");
            p.Pin(); Ok(p.Selected != null && p.Selected.Group == Groups.Pinned && c.History.IsPinned(first), "Ctrl+Shift+P: pinned, and it moves to the top at once");
            Ok(p.MenuFor(p.Selected).Items.OfType<MenuItem>().Any(m => (m.Header as string) == "Unpin"), "... and the menu offers Unpin");
            p.Close();
            // the text preview: long lines wrap inside the pane (1.1 cut them off)
            var line = "LONGLINE " + string.Join(" ", Enumerable.Range(0, 120).Select(i => "word" + i));
            var box = SearchPopup.TextPreview(new List<string> { "short", line });
            box.Measure(new Size(SearchPopup.PreviewW - 28, double.PositiveInfinity)); box.Arrange(new Rect(box.DesiredSize));
            var sv = (ScrollViewer)box.Child; var tb = (TextBlock)sv.Content;
            Ok(tb.TextWrapping == TextWrapping.Wrap && sv.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled && box.DesiredSize.Width <= SearchPopup.PreviewW - 28 + 0.5, "preview: long lines wrap to the pane's width");
            Ok(box.MaxHeight == 260 && sv.VerticalScrollBarVisibility == ScrollBarVisibility.Auto && tb.ActualHeight > 60, "preview: taller text scrolls instead of being cut off");
            var lf = F(@"preview\long.txt", "first\n" + new string('x', 900) + "\nlast");
            var lines = PreviewText.Read(lf, 40, 16 * 1024, 2000);
            Ok(lines != null && lines.Count == 3 && lines[1].Length == 900, "the preview reads whole lines up to 2000 characters (1.1: cut at 160)");
            var s = new FindSettings(); s.ContentMaxKb = 999; s.Fix();
            Ok(s.ContentMaxKb == 1024 && !s.ContentOn && s.RememberOpened && s.ContentFolders.Count == 0, "settings: inside files off by default (1 MB cap), history on");
            c.Index.Dispose();
            Snap.On = false; FindSettings.Frozen = false;
        }
    }
}
