// Hallow Find 1.2 - search inside files (opt-in): the folders you pick, plain-text and code files only (the preview pane's text types,
// not .env), up to a size cap. A local inverted index - every word (2-48 letters / digits / _) -> the files that have it - kept in
// %LOCALAPPDATA%\HallowFind\content.bin, encrypted for this Windows user (DPAPI), never synced or sent. Built and refreshed on one
// background-mode thread (lowest CPU and I/O priority), only files whose size or time changed are read again, and it waits while a
// game or a full-screen app runs. "content: words" in the search bar searches it (every word, the last one as a prefix).
// 1.4: also the text inside Word, Excel, PowerPoint and PDF files (Documents.cs) - those may be DocText.SizeFactor times the size cap.
// 1.7: "exact words", -left out and filters (ContentQuery.cs); finding the files is one pass over a stamp per file, no sets.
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
        public int Reader = DocText.Reader;                                         // the version of the document readers its words came from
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
            var q = exact ? new ContentQuery() : ContentQuery.Of(words);
            if (exact) foreach (var w in words) q.Phrases.Add(new ContentPhrase { Words = new[] { w } });
            bool[] read; return Find(q, out read);
        }
        // 1.7: the files (in index order) that have every word, pass the filters and don't have a left-out word. read[file] = the index
        // can't tell for sure: exact words next to each other, words left out together, words it doesn't keep (one letter, very long)
        int[] spare;   // a stamp per file: how many of the words so far it has (reused; a second search at the same time makes its own)
        public List<int> Find(ContentQuery q, out bool[] read)
        {
            int n = Files.Count; var rd = new bool[n]; read = rd; var l = new List<int>(); if (postings == null || q == null || !q.HasWords) return l;
            var st = Interlocked.Exchange(ref spare, null); if (st == null || st.Length != n) st = new int[n]; else Array.Clear(st, 0, n);
            var need = q.Words.Select(w => new KeyValuePair<string, bool>(w, true)).ToList();
            foreach (var p in q.Phrases) need.AddRange(Indexed(p));
            int k = 0;
            foreach (var w in need.OrderByDescending(x => x.Key.Length)) { if (!Stamp(st, k, w)) { Interlocked.Exchange(ref spare, st); return l; } k++; }
            bool sure = !q.Phrases.Any(p => p.NeedsText);
            for (int f = 0; f < n; f++) if (st[f] == k && !Files[f].Binary && q.Passes(Files[f])) { l.Add(f); rd[f] = !sure; }
            foreach (var p in q.Not)
            {
                Array.Clear(st, 0, n); int j = 0; bool any = true; foreach (var w in Indexed(p)) { if (!Stamp(st, j, w)) { any = false; break; } j++; }
                // a file with more different words than the index keeps may have it all the same: read
                l.RemoveAll(f => { bool has = any && st[f] == j; if (has && !p.NeedsText) return true; if (has || Files[f].Words.Length >= MaxWordsPerFile) rd[f] = true; return false; });
            }
            Interlocked.Exchange(ref spare, st);
            return l;
        }
        static List<KeyValuePair<string, bool>> Indexed(ContentPhrase p) { return Enumerable.Range(0, p.Words.Length).Where(p.Indexed).Select(i => new KeyValuePair<string, bool>(p.Words[i], p.Open && i == p.Words.Length - 1)).ToList(); }
        bool Stamp(int[] st, int k, KeyValuePair<string, bool> w)
        {
            bool any = false; foreach (var id in Lookup(w.Key, w.Value)) foreach (var f in postings[id]) if (st[f] == k) { st[f] = k + 1; any = true; }
            return any;
        }
        // the best first: most of the words in the name, then the newest. max = only that many are wanted
        static readonly long Since = new DateTime(1980, 1, 1).Ticks;   // (55 bits of ticks from here: over a hundred years)
        public List<int> Best(List<int> ids, ContentQuery q, int max)
        {
            var words = q.Shown; var key = new long[ids.Count]; var id = ids.ToArray();
            for (int i = 0; i < id.Length; i++)
            {
                var f = Files[id[i]]; int cut = f.Path.LastIndexOf('\\') + 1; long s = 0;
                foreach (var w in words) if (f.Path.IndexOf(w, cut, StringComparison.OrdinalIgnoreCase) >= 0) s++;
                key[i] = -(Math.Min(s, 250) << 55 | Math.Max(0, Math.Min((1L << 55) - 1, f.MTicks - Since)));
            }
            if (max < id.Length && max <= 64)
            {
                var top = new List<int>();   // places in id, best first
                for (int i = 0; i < id.Length; i++)
                {
                    if (top.Count == max && key[i] >= key[top[max - 1]]) continue;
                    int at = top.Count; while (at > 0 && key[top[at - 1]] > key[i]) at--;
                    top.Insert(at, i); if (top.Count > max) top.RemoveAt(max);
                }
                return top.Select(i => id[i]).ToList();
            }
            Array.Sort(key, id);
            for (int i = 0; i < id.Length;) { int j = i + 1; while (j < id.Length && key[j] == key[i]) j++; if (j - i > 1) Array.Sort(id, i, j - i); i = j; }   // the same time: in index order
            return id.ToList();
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
                w.Write("HFR"); w.Write(Reader);   // 1.7: after everything else, so 1.2 - 1.6 still read the file (they stop before this)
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
                    ix.Reader = 16; if (r.BaseStream.Position < r.BaseStream.Length && r.ReadString() == "HFR") ix.Reader = r.ReadInt32();   // none: written by 1.6 or older
                    ix.Seal(); return ix;
                }
            }
            catch { return null; }   // another user's or a broken file: built again
        }

        // the line with the words, for the result row (reads the file again, at most the size cap)
        public static string Snippet(string path, List<string> words, int maxBytes)
        {
            try
            {
                return ContentQuery.Of(words).Snippet(new ContentTexts().Get(path, maxBytes).Text);
            }
            catch { return null; }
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
                                bool same = known.TryGetValue(p, out had) && had.Size == fi.Length && had.MTicks == mt;
                                if (same && !DocText.ReadBetter(p, old.Reader)) { ix.Files.Add(new ContentFile { Path = p, Size = had.Size, MTicks = mt, Binary = had.Binary, Words = had.Words.Select(id => ix.Id(old.Words[id])).ToArray() }); continue; }
                                var lines = DocText.IsDoc(p) ? DocText.Lines(p, max * DocText.SizeFactor) : PreviewText.Read(p, int.MaxValue, (int)Math.Min(int.MaxValue, Math.Max(1, fi.Length)), int.MaxValue);
                                Read++;
                                if (lines == null && same && !had.Binary) { ix.Files.Add(new ContentFile { Path = p, Size = had.Size, MTicks = mt, Words = had.Words.Select(id => ix.Id(old.Words[id])).ToArray() }); if (Busy(p)) ix.Reader = old.Reader; continue; }   // 1.7: only read again for a better reader, and can't be: keep what we had (in use right now: try again next time)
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

        static bool Busy(string p) { try { using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return false; } catch (IOException) { return true; } catch { return false; } }

        // "content: words" -> the best files (newest first, names with the words first)
        public static List<ContentFile> Search(ContentIndex ix, List<string> words, int max, out int total)
        {
            total = 0; if (ix == null || words.Count == 0) return new List<ContentFile>();
            var q = ContentQuery.Of(words); bool[] read; var ids = ix.Find(q, out read); total = ids.Count;
            return ix.Best(ids, q, max).Select(i => ix.Files[i]).ToList();
        }
    }
}
