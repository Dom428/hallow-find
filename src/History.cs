// Hallow Find 1.2 - what you open from the search bar (recent files, how often each folder is opened - "frequent folders") and the
// results you pin to the top. Kept next to the index in %LOCALAPPDATA%\HallowFind\history.json (local, never roams, never over the
// pipe); "Remember what I open" can be switched off and cleared in Settings. Pins are kept even then (you made them).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace HallowFind
{
    [DataContract]
    public class Opened { [DataMember] public string Path; [DataMember] public int Count; [DataMember] public int Last; }   // Last: minutes since 1970 (UTC)

    [DataContract]
    public class Pin
    {
        [DataMember] public string Kind;     // file | folder | app | setting | hallow
        [DataMember] public string Title, Sub, Fa, Target, Path, AppId, HallowApp, HallowId;
        [DataMember] public int Added;
        public string Key { get { return (Kind + "|" + (Target ?? Path ?? HallowApp + "/" + HallowId ?? Title)).ToLowerInvariant(); } }
    }

    // 1.4: a search you named (the whole text, filters and all, and the folder when it was scoped to one) and the searches you made
    [DataContract]
    public class SavedSearch
    {
        [DataMember] public string Name, Query, Scope;
        [DataMember] public bool Pinned;
        [DataMember] public int Added, Used;   // minutes since 1970 (UTC)
    }
    [DataContract]
    public class RecentSearch { [DataMember] public string Text, Scope; [DataMember] public int Last; }

    [DataContract]
    public class HistoryData
    {
        [DataMember] public List<Opened> Files = new List<Opened>();
        [DataMember] public List<Opened> Folders = new List<Opened>();
        [DataMember] public List<Pin> Pins = new List<Pin>();
        [DataMember] public List<SavedSearch> Saved = new List<SavedSearch>();       // 1.4
        [DataMember] public List<RecentSearch> Searches = new List<RecentSearch>();  // 1.4: newest first
    }

    public class History
    {
        public const int MaxFiles = 60, MaxFolders = 60, MaxPins = 40;
        public readonly string File;
        public HistoryData Data = new HistoryData();
        readonly object gate = new object();
        public History(string file) { File = file; }
        public static string DefaultFile { get { return System.IO.Path.Combine(Paths.IndexDir, "history.json"); } }

        public void Load()
        {
            HistoryData d = null;
            try { if (File != null && System.IO.File.Exists(File)) using (var s = System.IO.File.OpenRead(File)) d = (HistoryData)Ser().ReadObject(s); } catch { d = null; }
            lock (gate)
            {
                Data = d ?? new HistoryData();
                if (Data.Files == null) Data.Files = new List<Opened>(); if (Data.Folders == null) Data.Folders = new List<Opened>(); if (Data.Pins == null) Data.Pins = new List<Pin>();
                Data.Files.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Path)); Data.Folders.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Path)); Data.Pins.RemoveAll(x => x == null);
                // 1.4: a history.json from 1.2 / 1.3 has neither list
                if (Data.Saved == null) Data.Saved = new List<SavedSearch>(); if (Data.Searches == null) Data.Searches = new List<RecentSearch>();
                Data.Saved.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Name) || string.IsNullOrWhiteSpace(x.Query)); Data.Searches.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Text));
            }
        }
        static System.Runtime.Serialization.Json.DataContractJsonSerializer Ser() { return new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(HistoryData)); }
        public void Save()
        {
            if (File == null) return;
            lock (gate)
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File));
                    var tmp = File + ".tmp"; using (var s = System.IO.File.Create(tmp)) Ser().WriteObject(s, Data);
                    if (System.IO.File.Exists(File)) System.IO.File.Replace(tmp, File, null); else System.IO.File.Move(tmp, File);
                }
                catch { }
        }

        // a file or folder was opened from the bar (Enter, Ctrl+Enter opens its folder)
        public void Note(string path, bool isDir, int nowMin)
        {
            if (string.IsNullOrEmpty(path)) return;
            path = path.Length > 3 ? path.TrimEnd('\\') : path;
            lock (gate)
            {
                if (!isDir) Bump(Data.Files, path, nowMin, MaxFiles);
                var folder = isDir ? path : System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder)) Bump(Data.Folders, folder.Length > 3 ? folder.TrimEnd('\\') : folder, nowMin, MaxFolders);
            }
        }
        static void Bump(List<Opened> l, string path, int now, int max)
        {
            var o = l.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
            if (o == null) { o = new Opened { Path = path }; l.Add(o); }
            o.Count++; o.Last = now;
            if (l.Count > max) { var drop = l.OrderBy(x => Frecency(x, now)).First(); l.Remove(drop); }
        }
        // how often, fading with age: a week halves it
        public static double Frecency(Opened o, int nowMin) { double days = Math.Max(0, nowMin - o.Last) / 1440.0; return o.Count * Math.Pow(0.5, days / 7.0); }

        // 1.5: files you opened, as extra ranking points for searches - a little, so a good name match still wins: 40 + 60 per
        // (fading) open, at most 150; ones that have faded right out (months ago, once) get nothing
        public const int BoostMax = 150;
        public Dictionary<string, int> RecentBoosts(int nowMin)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            lock (gate)
                foreach (var o in Data.Files)
                {
                    double f = Frecency(o, nowMin); if (f < 0.02) continue;
                    d[o.Path] = (int)Math.Min(BoostMax, Math.Round(40 + 60 * f));
                }
            return d;
        }
        public List<Opened> RecentFiles(int max, Func<string, bool> exists)
        {
            lock (gate) return Data.Files.OrderByDescending(x => x.Last).Where(x => exists(x.Path)).Take(max).ToList();
        }
        public List<Opened> FrequentFolders(int max, int nowMin, Func<string, bool> exists)
        {
            lock (gate) return Data.Folders.Where(x => x.Count >= 2 || Data.Folders.Count <= max).OrderByDescending(x => Frecency(x, nowMin)).ThenByDescending(x => x.Last).Where(x => exists(x.Path)).Take(max).ToList();
        }
        public void ClearOpened() { lock (gate) { Data.Files.Clear(); Data.Folders.Clear(); } Save(); }

        // ---- pins
        public static Pin PinFor(Result r, int nowMin)
        {
            if (r == null) return null;
            if (r.Group == Groups.Files || r.Group == Groups.Recent || r.Group == Groups.Frequent || r.Group == Groups.Content || (r.Group == Groups.Pinned && r.Path != null && r.App == null))
                return r.Path == null ? null : new Pin { Kind = r.IsDir ? "folder" : "file", Title = System.IO.Path.GetFileName(r.Path.TrimEnd('\\')) ?? r.Title, Fa = r.Fa, Path = r.Path, Target = r.Path, Added = nowMin };
            if (r.App != null) return new Pin { Kind = "app", Title = r.Title, Sub = r.Sub, Fa = r.Fa, Target = r.Target, Path = r.Path, AppId = r.App.Id, Added = nowMin };
            if (r.Group == Groups.Settings || (r.Target != null && r.Target.StartsWith("ms-settings:"))) return new Pin { Kind = "setting", Title = r.Title, Sub = "Windows settings", Fa = r.Fa, Target = r.Target, Added = nowMin };
            if (r.Hallow != null) return new Pin { Kind = "hallow", Title = r.Title, Sub = HallowCommands.Pretty(r.Hallow.App), Fa = r.Fa, HallowApp = r.Hallow.App, HallowId = r.Hallow.Id, Added = nowMin };
            return null;   // sums, the web, "Open Hallow ..." aren't pinned
        }
        public bool IsPinned(Result r) { var p = PinFor(r, 0); if (p == null) return false; lock (gate) return Data.Pins.Any(x => x.Key == p.Key); }
        // true = pinned now, false = unpinned; null = can't be pinned
        public bool? Toggle(Result r, int nowMin)
        {
            var p = PinFor(r, nowMin); if (p == null) return null;
            bool on;
            lock (gate)
            {
                var had = Data.Pins.FirstOrDefault(x => x.Key == p.Key);
                if (had != null) { Data.Pins.Remove(had); on = false; }
                else { if (Data.Pins.Count >= MaxPins) return null; Data.Pins.Add(p); on = true; }
            }
            Save(); return on;
        }
        public List<Pin> Pins { get { lock (gate) return Data.Pins.ToList(); } }

        // ---- 1.4: saved searches (kept like pins - you made them) and recent searches ("Remember my searches" can be off / cleared)
        public const int MaxSaved = 50, MaxSearches = 20, MaxName = 60;
        static string Clean(string s) { return (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim(); }
        // pinned first, then the most recently used
        public List<SavedSearch> Saved { get { lock (gate) return Data.Saved.OrderByDescending(x => x.Pinned).ThenByDescending(x => Math.Max(x.Used, x.Added)).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(); } }
        public SavedSearch FindSaved(string name) { lock (gate) return Data.Saved.FirstOrDefault(x => string.Equals(x.Name, Clean(name), StringComparison.OrdinalIgnoreCase)); }
        // null = saved; else why not. The same name again replaces that search (its pin stays)
        public string SaveSearch(string name, string query, string scope, int nowMin)
        {
            name = Clean(name); query = Clean(query);
            if (query.Length == 0) return "Type a search first.";
            if (name.Length == 0) return "Give the search a name.";
            if (name.Length > MaxName) return "Keep the name under " + MaxName + " characters.";
            lock (gate)
            {
                var had = Data.Saved.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (had == null)
                {
                    if (Data.Saved.Count >= MaxSaved) return "You have " + MaxSaved + " saved searches already - delete one first.";
                    Data.Saved.Add(new SavedSearch { Name = name, Query = query, Scope = string.IsNullOrEmpty(scope) ? null : scope, Added = nowMin });
                }
                else { had.Name = name; had.Query = query; had.Scope = string.IsNullOrEmpty(scope) ? null : scope; had.Added = nowMin; }
            }
            Save(); return null;
        }
        public bool DeleteSaved(string name) { bool done; lock (gate) done = Data.Saved.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 0; if (done) Save(); return done; }
        // true = pinned now, false = unpinned, null = no such search
        public bool? TogglePinSaved(string name)
        {
            bool on; lock (gate) { var s = Data.Saved.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); if (s == null) return null; s.Pinned = !s.Pinned; on = s.Pinned; }
            Save(); return on;
        }
        public void UsedSaved(string name, int nowMin) { lock (gate) { var s = Data.Saved.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); if (s == null) return; s.Used = nowMin; } Save(); }
        // saved searches whose name or text has every word (all of them for no words)
        public List<SavedSearch> SavedFor(IList<string> words)
        {
            return Saved.Where(s => words == null || words.Count == 0 || words.All(w => s.Name.ToLowerInvariant().Contains(w) || s.Query.ToLowerInvariant().Contains(w))).ToList();
        }
        // a search you made (you opened one of its results); the same text again moves to the top
        public void NoteSearch(string text, string scope, int nowMin)
        {
            text = Clean(text); if (text.Length < 2) return;
            scope = string.IsNullOrEmpty(scope) ? null : scope;
            lock (gate)
            {
                Data.Searches.RemoveAll(x => string.Equals(x.Text, text, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Scope, scope, StringComparison.OrdinalIgnoreCase));
                Data.Searches.Insert(0, new RecentSearch { Text = text, Scope = scope, Last = nowMin });
                if (Data.Searches.Count > MaxSearches) Data.Searches.RemoveRange(MaxSearches, Data.Searches.Count - MaxSearches);
            }
        }
        public List<RecentSearch> RecentSearches(int max) { lock (gate) return Data.Searches.Take(max).ToList(); }
        public void ForgetSearch(string text, string scope) { lock (gate) Data.Searches.RemoveAll(x => string.Equals(x.Text, text, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Scope, string.IsNullOrEmpty(scope) ? null : scope, StringComparison.OrdinalIgnoreCase)); Save(); }
        public void ClearSearches() { lock (gate) Data.Searches.Clear(); Save(); }
        // pins whose name (or, for files, path) has every word; all of them for an empty box
        public List<Pin> PinsFor(IList<string> words)
        {
            return Pins.Where(p => words == null || words.Count == 0 || words.All(w => (p.Title ?? "").ToLowerInvariant().Contains(w) || (p.Path != null && p.Path.ToLowerInvariant().Contains(w)))).ToList();
        }
    }
}
