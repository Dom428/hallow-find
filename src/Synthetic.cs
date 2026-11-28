// Hallow Find - made-up file trees: the synthetic 1.5 million entry index the timing test searches, and the small hand-made one the
// snapshots show. Every name here is invented; nothing is read from the disk.
using System;
using System.Collections.Generic;

namespace HallowFind
{
    public static class Synthetic
    {
        static readonly string[] Words = ("report budget invoice photo holiday project plan notes meeting draft final summary backup archive music track video clip " +
            "game save config settings readme license setup install update patch driver theme icon logo banner poster letter resume contract receipt statement " +
            "tax return school homework essay slides chart data export import sample test debug release build source module library package cache temp log " +
            "screenshot recording mix demo cover album season episode chapter level map texture model shader sound effect voice script tool helper utility " +
            "family trip wedding birthday garden kitchen recipe travel flight hotel ticket booking order shipping payment client server network router printer " +
            "alpha beta gamma delta omega north south east west spring summer autumn winter january february march april may june july august " +
            "september october november december monday friday weekend morning evening night blue green red black white silver gold orange purple " +
            "dragon knight castle forest river mountain ocean island desert city village tower bridge station harbor rocket planet galaxy comet star").Split(' ');
        static readonly string[] Exts = ".txt .pdf .docx .xlsx .pptx .jpg .png .gif .mp3 .flac .mp4 .mkv .zip .7z .exe .dll .cs .js .json .xml .html .css .py .md .log .ini .ps1 .bat .psd .svg .wav .iso .csv .dat .bin .cfg .sys".Split(' ');

        // about n entries (folders and files) under one root "C:"; names from the word list, sizes and dates spread out
        public static FileIndex Build(int n, int seed, DateTime nowUtc)
        {
            var r = new Random(seed);
            var ix = new FileIndex(n + 1024, n * 18);
            int now = Native.Minutes(nowUtc);
            ix.Lock.EnterWriteLock();
            try
            {
                int root = ix.AddRoot("C:");
                var queue = new Queue<KeyValuePair<int, int>>();   // folder id, depth
                foreach (var top in new[] { "Users", "Program Files", "Program Files (x86)", "ProgramData", "Windows", "Games", "Data", "Projects", "Media" })
                    queue.Enqueue(new KeyValuePair<int, int>(ix.Add(root, top, Native.AttrDirectory, 0, now - r.Next(1, 900000)), 1));
                while (ix.Count < n)
                {
                    if (queue.Count == 0) queue.Enqueue(new KeyValuePair<int, int>(ix.Add(root, Name(r, true), Native.AttrDirectory, 0, now - r.Next(1, 900000)), 1));
                    var kv = queue.Dequeue(); int dir = kv.Key, depth = kv.Value;
                    int subs = depth >= 10 ? 0 : r.Next(depth < 3 ? 3 : 0, depth < 3 ? 9 : 5);
                    int files = r.Next(2, 28);
                    for (int k = 0; k < subs && ix.Count < n; k++) queue.Enqueue(new KeyValuePair<int, int>(ix.Add(dir, Name(r, true), Native.AttrDirectory, 0, now - Age(r)), depth + 1));
                    for (int k = 0; k < files && ix.Count < n; k++) ix.Add(dir, Name(r, false), 0, Size(r), now - Age(r));
                }
            }
            finally { ix.Lock.ExitWriteLock(); }
            ix.BuiltUtc = nowUtc;
            return ix;
        }
        static int Age(Random r) { int x = r.Next(100); return x < 3 ? r.Next(1, 1440) : x < 10 ? r.Next(1440, 7 * 1440) : x < 25 ? r.Next(7 * 1440, 60 * 1440) : r.Next(60 * 1440, 4 * 365 * 1440); }
        static long Size(Random r) { int x = r.Next(100); return x < 50 ? r.Next(0, 64 * 1024) : x < 85 ? r.Next(64 * 1024, 8 * 1024 * 1024) : x < 98 ? (long)r.Next(8, 900) * 1024 * 1024 : (long)r.Next(1, 40) * 1024 * 1024 * 1024; }
        static string Name(Random r, bool dir)
        {
            int style = r.Next(10); string s;
            switch (style)
            {
                case 0: s = "IMG_" + (2015 + r.Next(12)) + r.Next(1, 13).ToString("00") + r.Next(1, 29).ToString("00") + "_" + r.Next(100000, 999999); break;
                case 1: s = Cap(Words[r.Next(Words.Length)]) + " " + Words[r.Next(Words.Length)] + " " + (2015 + r.Next(12)); break;
                case 2: s = Words[r.Next(Words.Length)] + "-" + Words[r.Next(Words.Length)] + "-v" + r.Next(1, 9); break;
                case 3: s = Words[r.Next(Words.Length)] + "_" + Words[r.Next(Words.Length)]; break;
                case 4: s = Cap(Words[r.Next(Words.Length)]) + Cap(Words[r.Next(Words.Length)]); break;
                default: s = Words[r.Next(Words.Length)] + (r.Next(3) == 0 ? " " + Words[r.Next(Words.Length)] : "") + (r.Next(4) == 0 ? " (" + r.Next(2, 9) + ")" : ""); break;
            }
            return dir ? s : s + Exts[r.Next(Exts.Length)];
        }
        static string Cap(string w) { return w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w.Substring(1); }

        // the snapshots' hand-made tree (invented names) on top of a synthetic bulk that keeps the counts realistic
        public static FileIndex Sample(DateTime nowUtc)
        {
            var ix = Build(180000, 7, nowUtc.AddDays(-400));
            int now = Native.Minutes(nowUtc);
            ix.Lock.EnterWriteLock();
            try
            {
                int c = ix.Roots[0];
                Func<int, string, int, int> dir = (p, name, age) => ix.Add(p, name, Native.AttrDirectory, 0, now - age);
                Action<int, string, long, int> file = (p, name, size, age) => ix.Add(p, name, 0, size, now - age);
                int users = ix.FindChild(c, "Users"), alex = dir(users, "Alex", 50000);
                int docs = dir(alex, "Documents", 600), pics = dir(alex, "Pictures", 3000), dl = dir(alex, "Downloads", 40), proj = dir(alex, "Projects", 900), vids = dir(alex, "Videos", 9000);
                file(docs, "Backup plan.docx", 48210, 2900); file(docs, "Budget 2026.xlsx", 88310, 300); file(docs, "Meeting notes 2026-11.docx", 30122, 1500);
                int inv = dir(docs, "Invoices", 4000); for (int k = 0; k < 6; k++) file(inv, "invoice-10" + (40 + k) + ".pdf", 120000 + k * 777, 4000 + k * 9000);
                int back = dir(pics, "Backgrounds", 20000); file(back, "aurora-backdrop.jpg", 4200000, 20000); file(back, "harbor-at-dusk.png", 6100000, 30000);
                file(pics, "backyard-garden-2026.jpg", 3100000, 7000);
                file(dl, "backup-tool-setup.exe", 24800000, 35); file(dl, "backgammon-rules.pdf", 812000, 4400); file(dl, "photo-editor.zip", 58000000, 2000);
                int site = dir(proj, "website", 900); int src = dir(site, "src", 900); file(src, "app.js", 22100, 60); file(src, "back-button.css", 1800, 900); file(site, "README.md", 3400, 9000);
                int be = dir(proj, "back-end", 1200); file(be, "server.cs", 41200, 1200); file(be, "backlog.md", 5200, 300);
                file(vids, "Backyard drone flight.mp4", 912000000, 9000);
                int bk = dir(c, "Backups", 30); file(bk, "backup-2026-11-20.zip", 4100000000, 10000); file(bk, "backup-2026-11-27.zip", 4160000000, 30);
            }
            finally { ix.Lock.ExitWriteLock(); }
            ix.BuiltUtc = nowUtc.AddHours(-3); ix.BuildSeconds = 74;
            return ix;
        }
    }
}
