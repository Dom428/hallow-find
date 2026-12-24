// Hallow Find 1.7: a made-up inside-files index and how long searches in it take ("FindTests.exe --bench-content [files]"). Uses only
// what 1.6 already had, so the same file compiled with the 1.6 sources gives the "before" numbers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace HallowFind.Tests
{
    public static class ContentBench
    {
        const string Syl = "ba be bi bo bu da de di do du fa fe fi fo ga ge gi go ha he hi ho ka ke ki ko la le li lo lu ma me mi mo mu na ne ni no pa pe pi po ra re ri ro sa se si so su ta te ti to tu va ve vi vo wa we za ze";
        // 60,000 made-up words, common ones first; a file has about 250 different ones
        public static string[] Vocabulary(int n)
        {
            var s = Syl.Split(' '); var r = new Random(7); var set = new HashSet<string>(); var l = new List<string> { "invoice", "total", "draft", "report", "quarterly", "revenue" }; foreach (var w in l) set.Add(w);
            while (l.Count < n) { int k = 2 + r.Next(3); var w = ""; for (int i = 0; i < k; i++) w += s[r.Next(s.Length)]; if (set.Add(w)) l.Add(w); }
            return l.ToArray();
        }
        public static int Pick(Random r, int n) { return (int)(Math.Pow(n + 1, r.NextDouble()) - 1); }   // like real text: a few words everywhere, most of them rare
        public static ContentIndex Make(int files)
        {
            var v = Vocabulary(60000); var r = new Random(42); var ix = new ContentIndex(); foreach (var w in v) ix.Id(w);
            for (int f = 0; f < files; f++)
            {
                var have = new HashSet<int>(); for (int k = 0; k < 400; k++) have.Add(Pick(r, v.Length));
                ix.Files.Add(new ContentFile { Path = @"C:\Made up\folder " + f % 700 + @"\" + v[r.Next(v.Length)] + "-" + f + (f % 9 == 0 ? ".docx" : ".txt"), Size = 2000 + f % 5000, MTicks = new DateTime(2020, 1, 1).Ticks + r.Next(2000) * TimeSpan.TicksPerDay + f, Words = have.ToArray() });
            }
            ix.Seal(); return ix;
        }
        public static readonly string[] Queries = { "invoice", "invoice total", "quarterly revenue report", "in", "ba", "invoice dra", "report be", "total quarterly draft invoice", "mubosa", "revenue kolu" };
        // each query typed letter by letter; the best of three runs per keystroke
        public static void Run(ContentIndex ix)
        {
            var all = new List<double>(); int total; var inv = CultureInfo.InvariantCulture;
            foreach (var q in Queries)
            {
                var one = new List<double>();
                for (int n = 1; n <= q.Length; n++)
                {
                    var words = ContentIndex.QueryWords(q.Substring(0, n)); double best = 1e9;
                    for (int k = 0; k < 3; k++) { var sw = Stopwatch.StartNew(); ContentIndexer.Search(ix, words, 8, out total); best = Math.Min(best, sw.Elapsed.TotalMilliseconds); }
                    one.Add(best);
                }
                ContentIndexer.Search(ix, ContentIndex.QueryWords(q), 8, out total);
                Console.WriteLine("     content: " + q.PadRight(30) + " " + total.ToString("#,0", inv).PadLeft(8) + " files   whole " + one.Last().ToString("0.0", inv).PadLeft(6) + " ms   slowest letter " + one.Max().ToString("0.0", inv).PadLeft(6) + " ms");
                all.AddRange(one);
            }
            all.Sort();
            Console.WriteLine("     typing, " + all.Count + " keystrokes on " + ix.Files.Count.ToString("#,0", inv) + " files / " + ix.WordCount.ToString("#,0", inv) + " words: median " + all[all.Count / 2].ToString("0.0", inv) + " ms, p95 " + all[(int)(all.Count * 0.95)].ToString("0.0", inv) + " ms, max " + all.Last().ToString("0.0", inv) + " ms");
        }
    }
}
