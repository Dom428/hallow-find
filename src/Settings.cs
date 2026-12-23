// Hallow Find settings: %APPDATA%\HallowFind\settings.json (also status.json and crashes\ there). The file index is a cache in
// %LOCALAPPDATA%\HallowFind\index.bin - local only, never roams, never synced or sent.
// Developer tests: HALLOW_FIND_TESTDIR = the data folder AND the index folder; only folders under it are indexed (<testdir>\files by
// default), its own pipe and mutex, no hotkeys, no tray, no update check, and nothing is ever launched (the launcher only records).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace HallowFind
{
    public static class Paths
    {
        static string Env(string n) { var v = Environment.GetEnvironmentVariable(n); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        public static string TestDir { get { var t = Env("HALLOW_FIND_TESTDIR"); return t == null ? null : Path.GetFullPath(t).TrimEnd('\\'); } }
        public static bool TestMode { get { return TestDir != null; } }
        public static string Dir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HallowFind"); } }
        public static string IndexDir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HallowFind"); } }
        public static string IndexFile { get { return Path.Combine(IndexDir, "index.bin"); } }
        public static string TestRoot { get { return TestDir == null ? null : Path.Combine(TestDir, "files"); } }
        // test mode: a path is allowed only when it's inside the test folder
        public static bool UnderTestDir(string p)
        {
            if (TestDir == null || string.IsNullOrEmpty(p)) return false;
            try { var full = Path.GetFullPath(p).TrimEnd('\\'); return full.StartsWith(TestDir + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }
    }

    [DataContract]
    public class AppUse
    {
        [DataMember] public int Count;
        [DataMember] public int Last;   // minutes since 1970 (UTC)
    }

    [DataContract]
    public class FindSettings
    {
        public static bool Frozen;   // --snap: never saved
        static string FilePath { get { return Path.Combine(Paths.Dir, "settings.json"); } }

        // ---- search bar
        [DataMember] public string Hotkey;                      // null = Alt+Space, or Ctrl+Alt+Space when Alt+Space is taken; "" = none
        [DataMember] public string Engine = "google";           // google | duckduckgo | bing | brave
        [DataMember] public bool WebFallback = true;            // "Search the web for ..." at the end of every search
        [DataMember] public bool Preview;                       // the preview pane on the right (Ctrl+P); off by default for speed
        [DataMember] public Dictionary<string, AppUse> Apps;    // app id -> how often / when it was launched from here (the "recent" boost)
        // ---- index
        [DataMember] public List<string> Excludes;              // "Don't index these folders" (full paths)
        [DataMember] public List<string> SkipDrives;            // "D:" ... fixed drives left out
        [DataMember] public bool SkipHidden;                    // leave hidden and system files out
        [DataMember] public bool PauseForGames = true;          // pause the walk while a game / full-screen app runs
        [DataMember] public bool RefreshAtStart = true;         // re-walk in the background after loading index.bin (catches changes made while closed)
        [DataMember] public bool QuickCatchUp = true;           // 1.6: ... by listing only the folders whose time changed (off = a full walk every start)
        [DataMember] public int FullWalkDays = 7;               // 1.6: a full walk at start at least this often all the same
        [DataMember] public List<string> TestRoots;             // test mode only: folders (inside the test folder) to index
        [DataMember] public List<KnownDrive> Removable;         // USB sticks / SD cards you switched on (by volume serial), indexed while plugged in
        [DataMember] public List<string> NetworkShares;         // \\server\share or a mapped letter you added
        [DataMember] public int NetworkRefreshMinutes = 30;     // network shares are walked again this often
        // ---- 1.2
        [DataMember] public bool ContentOn;                      // search inside files (opt-in)
        [DataMember] public List<string> ContentFolders;         // the folders whose text files are read
        [DataMember] public int ContentMaxKb = 1024;             // files bigger than this are left out (256 / 1024 / 4096)
        [DataMember] public bool RememberOpened = true;          // recent files / frequent folders (local history.json)
        // ---- 1.4
        [DataMember] public bool RememberSearches = true;        // recent searches on the empty bar (local history.json; saved searches always stay)
        // ---- family
        [DataMember] public bool UseHallowIcon = true;
        [DataMember] public bool UseHallowAccent = true;
        [DataMember] public string Look = HallowFind.Look.Follow;
        [DataMember] public string LastUpdateCheck;
        [DataMember] public string LastCrashShown;
        [DataMember] public bool TrayHintShown;

        [OnDeserializing] void Defaults(StreamingContext c) { Engine = "google"; WebFallback = true; PauseForGames = true; RefreshAtStart = true; QuickCatchUp = true; FullWalkDays = 7; NetworkRefreshMinutes = 30; ContentMaxKb = 1024; RememberOpened = true; RememberSearches = true; UseHallowIcon = true; UseHallowAccent = true; Look = HallowFind.Look.Follow; }

        public void Fix()
        {
            if (Apps == null) Apps = new Dictionary<string, AppUse>();
            if (Excludes == null) Excludes = new List<string>();
            if (SkipDrives == null) SkipDrives = new List<string>();
            if (TestRoots == null) TestRoots = new List<string>();
            if (Removable == null) Removable = new List<KnownDrive>();
            if (NetworkShares == null) NetworkShares = new List<string>();
            if (ContentFolders == null) ContentFolders = new List<string>();
            ContentFolders = ContentFolders.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (ContentMaxKb != 256 && ContentMaxKb != 4096) ContentMaxKb = 1024;
            Removable = Removable.Where(d => d != null && !string.IsNullOrEmpty(d.Id)).GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            NetworkShares = NetworkShares.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (FullWalkDays < 1 || FullWalkDays > 90) FullWalkDays = 7;
            NetworkRefreshMinutes = Math.Max(5, Math.Min(1440, NetworkRefreshMinutes <= 0 ? 30 : NetworkRefreshMinutes));
            if (!Web.Engines.ContainsKey(Engine ?? "")) Engine = "google";
            Excludes = Excludes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var k in Apps.Keys.ToList()) if (Apps[k] == null) Apps.Remove(k);
            if (Apps.Count > 400) foreach (var k in Apps.OrderBy(kv => kv.Value.Last).Take(Apps.Count - 400).Select(kv => kv.Key).ToList()) Apps.Remove(k);
            Look = HallowFind.Look.Normalize(Look);
        }

        static DataContractJsonSerializer Ser() { return new DataContractJsonSerializer(typeof(FindSettings), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }); }
        public static FindSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    using (var f = File.OpenRead(FilePath)) { var s = (FindSettings)Ser().ReadObject(f); if (s != null) { s.Fix(); return s; } }
            }
            catch { }
            var d = new FindSettings(); d.Fix(); return d;
        }
        static readonly object saveLock = new object();
        public void Save()
        {
            if (Frozen) return;
            lock (saveLock)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var tmp = FilePath + ".tmp";
                    using (var f = File.Create(tmp)) Ser().WriteObject(f, this);
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                }
                catch { }
            }
        }
    }
}
