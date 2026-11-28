// Hallow Find - is a game running? The same rules as Hallow Mixer and Hallow Display: a program whose exe sits in a game library
// folder (Steam's libraries from libraryfolders.vdf, XboxGames, Epic, Riot, EA, Ubisoft, <drive>:\Games), or Windows says a
// full-screen app is in front (SHQueryUserNotificationState). Used only to pause the index walk - read only, nothing is changed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HallowFind
{
    public class ProcInfo { public int Pid; public string Name, Path; }
    public interface IProcessSource { List<ProcInfo> List(); }
    public class FakeProcesses : IProcessSource
    {
        public readonly List<ProcInfo> Procs = new List<ProcInfo>();
        public List<ProcInfo> List() { return Procs.ToList(); }
    }

    public class RealProcesses : IProcessSource
    {
        readonly Dictionary<int, string> paths = new Dictionary<int, string>();
        public List<ProcInfo> List()
        {
            var list = new List<ProcInfo>(); var alive = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    alive.Add(p.Id); string path;
                    if (!paths.TryGetValue(p.Id, out path)) { path = Native.ExePath(p.Id); paths[p.Id] = path; }
                    list.Add(new ProcInfo { Pid = p.Id, Name = p.ProcessName.ToLowerInvariant(), Path = path });
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var dead in paths.Keys.Where(k => !alive.Contains(k)).ToList()) paths.Remove(dead);
            return list;
        }
    }

    public class GameWatcher
    {
        readonly IProcessSource procs;
        public readonly List<string> Roots = new List<string>();
        public Func<IEnumerable<string>> Extra = () => new string[0];      // exe keys the user marked as games / has profiles for
        public string Current, CurrentName, CurrentPath;
        public int CurrentPid;
        // launchers and helpers that live in game folders but aren't the game
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "steam", "steamwebhelper", "steamservice", "epicgameslauncher", "epicwebhelper", "riotclientservices", "riotclientux", "riotclientcrashhandler",
            "eadesktop", "eabackgroundservice", "upc", "ubisoftconnect", "uplaywebcore", "crashreportclient", "unrealcefsubprocess", "easyanticheat",
            "easyanticheat_eos", "beservice", "battleye", "vc_redist.x64", "vc_redist.x86", "dxsetup", "launcher", "gamebar", "gamebarftserver", "xboxpcapp" };

        public GameWatcher(IProcessSource source) { procs = source; }

        public void FindRoots()
        {
            try
            {
                var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;   // read only
                if (steam != null)
                {
                    steam = steam.Replace('/', '\\');
                    AddRoot(Path.Combine(steam, @"steamapps\common"));
                    var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf)) foreach (var root in LibraryFolders(File.ReadAllText(vdf))) AddRoot(Path.Combine(root, @"steamapps\common"));
                }
            }
            catch { }
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed) continue;
                    foreach (var sub in new[] { "XboxGames", @"Program Files\Epic Games", "Epic Games", "Riot Games", "Games", @"Program Files\EA Games", @"Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games" })
                        AddRoot(Path.Combine(d.RootDirectory.FullName, sub));
                }
            }
            catch { }
        }
        public void AddRoot(string p) { try { if (Directory.Exists(p) && !Roots.Contains(p.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)) Roots.Add(p.TrimEnd('\\')); } catch { } }
        // the "path" lines of Steam's libraryfolders.vdf
        public static List<string> LibraryFolders(string vdf)
        {
            var list = new List<string>();
            foreach (Match m in Regex.Matches(vdf ?? "", "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)) list.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            return list;
        }

        public bool IsGame(ProcInfo p, HashSet<string> extra)
        {
            if (p == null || string.IsNullOrEmpty(p.Name) || NotGames.Contains(p.Name)) return false;
            if (extra.Contains(p.Name)) return true;
            if (p.Path == null) return false;
            if (p.Path.IndexOf(@"\WindowsApps\Microsoft.", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return Roots.Any(r => p.Path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
        }

        // looks at what runs now; true when the current game changed (started, closed or switched)
        public bool Poll()
        {
            List<ProcInfo> list; try { list = procs.List(); } catch { return false; }
            var extra = new HashSet<string>((Extra() ?? new string[0]).Where(x => x != null).Select(x => x.ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
            // the game that's still running stays the current one; otherwise the first one found (profiled games first)
            var games = list.Where(p => IsGame(p, extra)).ToList();
            var keep = Current == null ? null : games.FirstOrDefault(g => g.Name == Current);
            var pick = keep ?? games.OrderByDescending(g => extra.Contains(g.Name)).ThenBy(g => g.Pid).FirstOrDefault();
            var key = pick == null ? null : pick.Name;
            if (key == Current) return false;
            Current = key; CurrentPid = pick == null ? 0 : pick.Pid; CurrentPath = pick == null ? null : pick.Path;
            CurrentName = pick == null ? null : Friendly(pick.Path, pick.Name);
            return true;
        }
        public List<ProcInfo> RunningGames()
        {
            List<ProcInfo> list; try { list = procs.List(); } catch { return new List<ProcInfo>(); }
            var extra = new HashSet<string>((Extra() ?? new string[0]).Select(x => x.ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
            return list.Where(p => IsGame(p, extra)).GroupBy(p => p.Name).Select(g => g.First()).ToList();
        }

        // Windows' "a full-screen app is in front" (presentation / D3D full screen / busy) - read only
        public static Func<int> State = () => { try { int st; return Native.SHQueryUserNotificationState(out st) == 0 ? st : 0; } catch { return 0; } };
        public static bool FullscreenOn { get { var s = State(); return s == 2 || s == 3 || s == 4; } }

        // ---- names (same rules as Hallow Mixer 3.23): the exe's own description, else its file name made readable
        public static string Friendly(string exe, string key)
        {
            string file = exe != null ? Path.GetFileNameWithoutExtension(exe) : key;
            try
            {
                if (exe != null && File.Exists(exe))
                {
                    var fi = FileVersionInfo.GetVersionInfo(exe);
                    foreach (var cand in new[] { fi.FileDescription, fi.ProductName })
                    {
                        if (string.IsNullOrWhiteSpace(cand)) continue;
                        var n = cand.Trim();
                        if (n.Length >= 40 || n.Length < 2 || Junk(n)) continue;
                        if (n.IndexOf(' ') < 0 && Squash(n) == Squash(file)) return PrettyName(n);
                        return n;
                    }
                }
            }
            catch { }
            return PrettyName(file ?? key ?? "");
        }
        static bool Junk(string n) { var l = n.ToLowerInvariant(); return l.Contains("shipping") || l == "unreal engine" || l == "unrealgame" || l == "bootstrapper" || l == "launcher" || l == "application" || l.EndsWith(".exe"); }
        static string Squash(string s) { return new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); }
        static readonly Regex[] Tails = {
            new Regex(@"[-_. ]?(win64|win32|wingdk|x64|x86|64bit|32bit)?[-_. ]?shipping$", RegexOptions.IgnoreCase),
            new Regex(@"[-_. ](win64|win32|x64|x86|64|32|dx11|dx12|vulkan|vk|be|eac)$", RegexOptions.IgnoreCase),
            new Regex(@"_(x64|x86)$", RegexOptions.IgnoreCase),
            new Regex(@"(?<=[a-z]{3})[-_ ]?client$", RegexOptions.IgnoreCase),
        };
        public static string PrettyName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return raw ?? "";
            var s = raw.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            for (int pass = 0; pass < 3; pass++) foreach (var t in Tails) { var n = t.Replace(s, ""); if (n.Length >= 2) s = n; }
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-' || c == '.') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1])) sb.Append(' ');
                sb.Append(c);
            }
            var r = string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
            return r.Length > 0 ? r : raw;
        }
        public static string KeyOf(string exeOrName)
        {
            if (string.IsNullOrWhiteSpace(exeOrName)) return null;
            var n = Path.GetFileName(exeOrName.Trim());
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n.ToLowerInvariant();
        }
    }
}
