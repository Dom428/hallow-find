// Hallow Find 1.2 - search inside files (opt-in): the folders you pick, plain-text and code files only (the preview pane's text types,
// not .env), up to a size cap. A local inverted index - every word (2-48 letters / digits / _) -> the files that have it - kept in
// %LOCALAPPDATA%\HallowFind\content.bin, encrypted for this Windows user (DPAPI), never synced or sent. Built and refreshed on one
// background-mode thread (lowest CPU and I/O priority), only files whose size or time changed are read again, and it waits while a
// game or a full-screen app runs. "content: words" in the search bar searches it (every word, the last one as a prefix).
// 1.4: also the text inside Word, Excel, PowerPoint and PDF files (Documents.cs) - those may be DocText.SizeFactor times the size cap.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace HallowFind
{
    public class ContentFile { public string Path; public long Size, MTicks; public int[] Words; public bool Binary; }   // Binary: not text after all (kept so it isn't read again)

    // one snapshot of the index: built by the indexer, then swapped in whole (searches never see half of it)
    public class ContentIndex
    {
        public readonly List<string> Words = new List<string>();                   // word id -> word
        public readonly Dictionary<string, int> WordId = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<ContentFile> Files = new List<ContentFile>();
        public List<string> Folders = new List<string>();
        public DateTime BuiltUtc;
        string[] sorted; int[] sortedIds; int[][] postings;

        public const int MinLen = 2, MaxLen = 48, MaxWordsPerFile = 20000;
        public int Id(string w) { int id; if (!WordId.TryGetValue(w, out id)) { id = Words.Count; Words.Add(w); WordId[w] = id; } return id; }

        // words: runs of letters, digits and _ (lower case); camelCase / snake_case stay one word (prefix search finds their start)
        public static HashSet<string> Tokenize(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal); var sb = new StringBuilder();
            Action flush = () => { if (sb.Length >= MinLen && sb.Length <= MaxLen && set.Count < MaxWordsPerFile) set.Add(sb.ToString()); sb.Clear(); };
            foreach (var ch in text ?? "")
            {
                if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0) flush();
            }
            if (sb.Length > 0) flush();
            return set;
        }
        public static List<string> QueryWords(string text)
        {
            var l = new List<string>(); var sb = new StringBuilder();
            foreach (var ch in (text ?? "") + " ")
            {
                if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0) { if (sb.Length >= 1 && sb.Length <= MaxLen) l.Add(sb.ToString()); sb.Clear(); }
            }
            return l.Distinct().ToList();
        }

        // after building (or loading): the sorted word list for prefix lookups and word -> files
        public void Seal()
        {
            var order = Enumerable.Range(0, Words.Count).OrderBy(i => Words[i], StringComparer.Ordinal).ToArray();
            sorted = order.Select(i => Words[i]).ToArray(); sortedIds = order;
            var lists = new List<int>[Words.Count];
            for (int f = 0; f < Files.Count; f++) foreach (var w in Files[f].Words) { if (lists[w] == null) lists[w] = new List<int>(); lists[w].Add(f); }
            postings = lists.Select(x => x == null ? new int[0] : x.ToArray()).ToArray();
        }
        public int WordCount { get { return Words.Count; } }
        public int TextFiles { get { return Files.Count(f => !f.Binary); } }
        // ids of words equal to w (exact) or starting with it (prefix)
        IEnumerable<int> Lookup(string w, bool prefix)
        {
            if (sorted == null) yield break;
            int lo = 0, hi = sorted.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (string.CompareOrdinal(sorted[mid], w) < 0) lo = mid + 1; else hi = mid; }
            for (int i = lo; i < sorted.Length; i++)
            {
                if (prefix ? !sorted[i].StartsWith(w, StringComparison.Ordinal) : sorted[i] != w) break;
                yield return sortedIds[i];
                if (!prefix) break;
            }
        }
        // files that have every word (each word matches a word that starts with it; whole words when exact)
        public List<int> Match(List<string> words, bool exact)
        {
            if (words == null || words.Count == 0 || postings == null) return new List<int>();
            HashSet<int> acc = null;
            foreach (var w in words.OrderByDescending(x => x.Length))
            {
                var set = new HashSet<int>();
                foreach (var id in Lookup(w, !exact)) foreach (var f in postings[id]) set.Add(f);
                if (acc == null) acc = set; else acc.IntersectWith(set);
                if (acc.Count == 0) break;
            }
            return acc == null ? new List<int>() : acc.ToList();
        }

        // ---- content.bin: "HFCT" v1, DPAPI (CurrentUser) with its own entropy
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HallowFind.content.v1");
        public void Save(string file)
        {
            byte[] data;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write("HFCT"); w.Write(1); w.Write(BuiltUtc.Ticks);
                w.Write(Folders.Count); foreach (var f in Folders) w.Write(f);
                w.Write(Words.Count); foreach (var s in Words) w.Write(s);
                w.Write(Files.Count);
                foreach (var f in Files) { w.Write(f.Path); w.Write(f.Size); w.Write(f.MTicks); w.Write(f.Binary); w.Write(f.Words.Length); foreach (var id in f.Words) w.Write(id); }
                w.Flush(); data = ProtectedData.Protect(ms.ToArray(), Entropy, DataProtectionScope.CurrentUser);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var tmp = file + ".tmp"; File.WriteAllBytes(tmp, data);
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
        public static ContentIndex Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                using (var r = new BinaryReader(new MemoryStream(ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser)), Encoding.UTF8))
                {
                    if (r.ReadString() != "HFCT" || r.ReadInt32() != 1) return null;
                    var ix = new ContentIndex { BuiltUtc = new DateTime(r.ReadInt64(), DateTimeKind.Utc) };
                    int nf = r.ReadInt32(); for (int i = 0; i < nf; i++) ix.Folders.Add(r.ReadString());
                    int nw = r.ReadInt32(); for (int i = 0; i < nw; i++) { var s = r.ReadString(); ix.WordId[s] = ix.Words.Count; ix.Words.Add(s); }
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        var f = new ContentFile { Path = r.ReadString(), Size = r.ReadInt64(), MTicks = r.ReadInt64(), Binary = r.ReadBoolean() };
                        int k = r.ReadInt32(); f.Words = new int[k]; for (int j = 0; j < k; j++) f.Words[j] = r.ReadInt32();
                        ix.Files.Add(f);
                    }
                    ix.Seal(); return ix;
                }
            }
            catch { return null; }   // another user's or a broken file: built again
        }

        // the line around the first word, for the result row (reads the file again, at most the size cap)
        public static string Snippet(string path, List<string> words, int maxBytes)
        {
            try
            {
                var lines = DocText.IsDoc(path) ? DocText.Lines(path, (long)maxBytes * DocText.SizeFactor) : PreviewText.Read(path, 100000, maxBytes, 100000); if (lines == null) return null;
                foreach (var w in words)
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var low = lines[i].ToLowerInvariant(); int p = low.IndexOf(w, StringComparison.Ordinal); if (p < 0) continue;
                        var l = lines[i].Trim(); p = l.ToLowerInvariant().IndexOf(w, StringComparison.Ordinal); if (p < 0) p = 0;
                        int a = Math.Max(0, p - 30), b = Math.Min(l.Length, p + w.Length + 60);
                        return "line " + (i + 1) + ":  " + (a > 0 ? "…" : "") + l.Substring(a, b - a) + (b < l.Length ? "…" : "");
                    }
            }
            catch { }
            return null;
        }
    }

    // ---- builds / refreshes the index on one background-mode thread; gone when it's done
    public class ContentIndexer
    {
        public volatile ContentIndex Live;
        public Func<List<string>> Folders = () => new List<string>();
        public Func<long> MaxBytes = () => 1024 * 1024;
        public Func<bool> Paused = () => false;
        public Func<string, bool> Excluded = p => false;
        public string File;                              // content.bin (null = memory only)
        public int MaxFiles = 100000;
        public volatile string State = "off";            // off | building | ready | paused
        public volatile int Scanned, Read;
        public Action Changed;
        Thread t; volatile bool stop, again;
        public int ThreadId { get; private set; }
        public bool Running { get { var x = t; return x != null && x.IsAlive; } }

        public static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", ".git", ".svn", ".hg", ".vs", ".idea", "__pycache__", "bin", "obj", ".venv", "venv" };
        // the preview pane's text types - but never .env (secrets live there)
        public static bool Wanted(string path, long size, long max)
        {
            if (size < 0) return false;
            if (DocText.IsDoc(path)) return size <= max * DocText.SizeFactor;   // 1.4: .docx / .xlsx / .pptx / .pdf (compressed, so a bigger cap)
            if (size > max) return false;
            var e = System.IO.Path.GetExtension(path ?? ""); var n = System.IO.Path.GetFileName(path ?? "");
            if (n.Equals(".env", StringComparison.OrdinalIgnoreCase) || e.Equals(".env", StringComparison.OrdinalIgnoreCase) || n.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)) return false;
            return PreviewText.IsText(path);
        }

        public void LoadSaved() { if (File != null && Live == null) { var ix = ContentIndex.Load(File); if (ix != null) { Live = ix; State = "ready"; } } }
        public void Refresh()
        {
            lock (this)
            {
                if (Running) { again = true; return; }
                stop = false; again = false;
                t = new Thread(Work) { IsBackground = true, Name = "content index", Priority = ThreadPriority.Lowest };
                t.Start();
            }
        }
        public void Stop() { stop = true; }
        public bool Wait(int ms) { var x = t; return x == null || x.Join(ms); }
        public void Clear() { Stop(); Wait(5000); Live = null; State = "off"; try { if (File != null && System.IO.File.Exists(File)) System.IO.File.Delete(File); if (File != null && System.IO.File.Exists(File + ".tmp")) System.IO.File.Delete(File + ".tmp"); } catch { } Fire(); }
        void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }

        void Work()
        {
            ThreadId = Thread.CurrentThread.ManagedThreadId;
            Native.BackgroundMode(true);
            try
            {
                do
                {
                    again = false;
                    var folders = Folders().Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (folders.Count == 0) { Live = null; State = "off"; Fire(); return; }
                    State = Live == null ? "building" : "ready"; Scanned = 0; Read = 0; Fire();
                    var old = Live; var known = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
                    if (old != null) foreach (var f in old.Files) known[f.Path] = f;
                    var ix = new ContentIndex { Folders = folders };
                    long max = MaxBytes();
                    foreach (var root in folders)
                    {
                        if (stop) break;
                        var stack = new Stack<string>(); stack.Push(root);
                        while (stack.Count > 0 && !stop && ix.Files.Count < MaxFiles)
                        {
                            var dir = stack.Pop(); if (Excluded(dir)) continue;
                            string[] files = new string[0], dirs = new string[0];
                            try { files = Directory.GetFiles(dir); } catch { }
                            try { dirs = Directory.GetDirectories(dir); } catch { }
                            foreach (var d in dirs)
                            {
                                try { var a = System.IO.File.GetAttributes(d); if ((a & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                                if (!SkipDirs.Contains(System.IO.Path.GetFileName(d))) stack.Push(d);
                            }
                            foreach (var p in files)
                            {
                                if (stop || ix.Files.Count >= MaxFiles) break;
                                while (Paused() && !stop) { if (State != "paused") { State = "paused"; Fire(); } Thread.Sleep(500); }
                                if (State == "paused") { State = old == null ? "building" : "ready"; Fire(); }
                                Scanned++;
                                FileInfo fi; try { fi = new FileInfo(p); if ((fi.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0) continue; } catch { continue; }
                                if (!Wanted(p, fi.Length, max)) continue;
                                long mt = fi.LastWriteTimeUtc.Ticks; ContentFile had;
                                if (known.TryGetValue(p, out had) && had.Size == fi.Length && had.MTicks == mt) { ix.Files.Add(new ContentFile { Path = p, Size = had.Size, MTicks = mt, Binary = had.Binary, Words = had.Words.Select(id => ix.Id(old.Words[id])).ToArray() }); continue; }
                                var lines = DocText.IsDoc(p) ? DocText.Lines(p, max * DocText.SizeFactor) : PreviewText.Read(p, int.MaxValue, (int)Math.Min(int.MaxValue, Math.Max(1, fi.Length)), int.MaxValue);
                                Read++;
                                if (lines == null) { ix.Files.Add(new ContentFile { Path = p, Size = fi.Length, MTicks = mt, Binary = true, Words = new int[0] }); continue; }   // binary after all, or unreadable: not read again until it changes
                                var words = ContentIndex.Tokenize(string.Join("\n", lines));
                                ix.Files.Add(new ContentFile { Path = p, Size = fi.Length, MTicks = mt, Words = words.Select(ix.Id).ToArray() });
                            }
                        }
                    }
                    if (stop) break;
                    ix.BuiltUtc = DateTime.UtcNow; ix.Seal();
                    Live = ix; State = "ready";
                    if (File != null) try { ix.Save(File); } catch { }
                    Fire();
                } while (again && !stop);
            }
            finally { Native.BackgroundMode(false); if (State == "paused" || State == "building") State = Live == null ? "off" : "ready"; Fire(); }
        }

        // "content: words" -> the best files (newest first, names with the words first)
        public static List<ContentFile> Search(ContentIndex ix, List<string> words, int max, out int total)
        {
            total = 0; if (ix == null || words.Count == 0) return new List<ContentFile>();
            var ids = ix.Match(words, false); total = ids.Count;
            return ids.Select(i => ix.Files[i])
                .OrderByDescending(f => words.Count(w => System.IO.Path.GetFileName(f.Path).ToLowerInvariant().Contains(w)))
                .ThenByDescending(f => f.MTicks).Take(max).ToList();
        }
    }
}
