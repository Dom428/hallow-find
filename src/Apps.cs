// Hallow Find - apps: Windows' own app list (shell:AppsFolder, the same list as Start's "All apps": desktop programs and Store /
// packaged apps), plus the Start menu shortcuts (all users and yours) so a shortcut's folder can be opened. Launched through the
// shell ("shell:AppsFolder\<id>"), exactly like clicking them in Start. Apps you launch from here often or lately rank higher.
// Icons come from the shell (IShellItemImageFactory) and file-type icons from SHGetFileInfo - by extension only, files are never opened.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowFind
{
    public class AppEntry
    {
        public string Name;     // "Visual Studio Code"
        public string Launch;   // what Enter opens: "shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" or a .lnk path
        public string Folder;   // a file whose folder Ctrl+Enter opens (exe or shortcut); null for Store apps
        public string Kind;     // "App" | "Store app"
        public string Id;       // the key for the "recent" boost
        public string IconKey;  // shell parsing name for the icon
        public string Fa;       // Font Awesome icon (tests / snaps / no shell icon)
    }

    public class AppCatalog
    {
        public volatile List<AppEntry> Items = new List<AppEntry>();
        public DateTime Loaded = DateTime.MinValue;
        volatile bool loading;

        // ---- matching: every word in the name, or the initials ("vsc" -> Visual Studio Code)
        public static int Score(AppEntry a, IList<string> terms, FindSettings s, int nowMin)
        {
            if (terms.Count == 0) return int.MinValue;
            var name = a.Name.ToLowerInvariant(); int score = 0;
            var whole = string.Join(" ", terms);
            bool all = true;
            foreach (var t in terms)
            {
                int p = name.IndexOf(t, StringComparison.Ordinal);
                if (p < 0) { all = false; break; }
                if (p == 0) score += 300; else if (name[p - 1] == ' ' || name[p - 1] == '-' || name[p - 1] == '.') score += 180; else score += 40;
            }
            if (!all)
            {
                if (terms.Count == 1 && whole.Length >= 2 && Initials(name).IndexOf(whole, StringComparison.Ordinal) == 0) score = 260;
                else
                {
                    // typo-tolerant: every word close to a word of the name ("notpad", "fierfox", "visul studio")
                    int fz = Fuzzy(name, terms);
                    if (fz < 0) return int.MinValue;
                    score = 150 - 45 * fz;
                }
            }
            if (name == whole) score += 600;
            score -= Math.Min(40, name.Length - whole.Length);
            AppUse u;
            if (s != null && a.Id != null && s.Apps.TryGetValue(a.Id, out u))
            {
                score += Math.Min(150, u.Count * 15);
                int age = nowMin - u.Last;
                if (age < 1440) score += 80; else if (age < 7 * 1440) score += 40;
            }
            if (name.StartsWith("uninstall")) score -= 200;
            return score;
        }
        // total edits needed to match every word against a word of the name (or its start), -1 = too far. Words shorter than 3
        // letters must appear as they are; up to 1 edit for 3-5 letters, 2 for longer ones (a swap of two letters is one edit).
        public static int Fuzzy(string name, IList<string> terms)
        {
            var words = name.Split(new[] { ' ', '-', '.', '_', '(', ')', '[', ']', ',', '+' }, StringSplitOptions.RemoveEmptyEntries);
            int total = 0;
            foreach (var t in terms)
            {
                if (name.IndexOf(t, StringComparison.Ordinal) >= 0) continue;
                if (t.Length < 3) return -1;
                int allow = t.Length <= 5 ? 1 : 2, best = int.MaxValue;
                foreach (var w in words)
                {
                    best = Math.Min(best, Osa(t, w));
                    if (w.Length > t.Length) best = Math.Min(best, Osa(t, w.Substring(0, t.Length)));
                    if (best == 0) break;
                }
                best = Math.Min(best, Osa(t, name.Replace(" ", "")));   // words run together ("visualstudio")
                if (best > allow) return -1;
                total += best;
            }
            return total;
        }
        // optimal string alignment distance (Levenshtein + adjacent swaps); 99 when the lengths are too far apart to matter
        public static int Osa(string a, string b)
        {
            int n = a.Length, m = b.Length;
            if (Math.Abs(n - m) > 2) return 99;
            var d = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                    d[i, j] = v;
                }
            return d[n, m];
        }
        public static string Initials(string name)
        {
            var sb = new System.Text.StringBuilder(); bool start = true;
            foreach (var c in name) { if (char.IsLetterOrDigit(c)) { if (start) sb.Append(c); start = false; } else start = true; }
            return sb.ToString();
        }
        public List<KeyValuePair<AppEntry, int>> Search(IList<string> terms, FindSettings s, int nowMin, int max)
        {
            var r = new List<KeyValuePair<AppEntry, int>>();
            foreach (var a in Items) { int sc = Score(a, terms, s, nowMin); if (sc != int.MinValue) r.Add(new KeyValuePair<AppEntry, int>(a, sc)); }
            return r.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Name, StringComparer.OrdinalIgnoreCase).Take(max).ToList();
        }
        // the apps you launched from here most recently (for the empty search bar)
        public List<AppEntry> Recent(FindSettings s, int max)
        {
            var byId = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in Items) if (a.Id != null && !byId.ContainsKey(a.Id)) byId[a.Id] = a;
            return s.Apps.OrderByDescending(kv => kv.Value.Last).Select(kv => { AppEntry a; return byId.TryGetValue(kv.Key, out a) ? a : null; }).Where(a => a != null).Take(max).ToList();
        }

        // ---- loading (real): on its own STA thread, because the shell wants one
        public void LoadAsync(Action done)
        {
            if (loading) return; loading = true;
            var t = new Thread(() =>
            {
                try { var l = LoadReal(); if (l.Count > 0) { Items = l; Loaded = DateTime.UtcNow; } }
                catch { }
                finally { loading = false; if (done != null) try { done(); } catch { } }
            }) { IsBackground = true, Name = "apps" };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        static List<AppEntry> LoadReal()
        {
            var list = new List<AppEntry>();
            var byName = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            // 1. Start menu shortcuts (all users, then yours)
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) })
            {
                try
                {
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                    foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                    {
                        var name = Path.GetFileNameWithoutExtension(lnk);
                        if (byName.ContainsKey(name)) continue;
                        var target = Shell.LinkTarget(lnk);
                        var a = new AppEntry { Name = name, Launch = lnk, Folder = string.IsNullOrEmpty(target) ? lnk : target, Kind = "App", Id = "lnk:" + name.ToLowerInvariant(), IconKey = lnk, Fa = "rocket" };
                        byName[name] = a; list.Add(a);
                    }
                }
                catch { }
            }
            // 2. Windows' app list: Store / packaged apps, and anything the shortcuts missed
            foreach (var it in Shell.AppsFolder())
            {
                var name = it.Key; var parsing = it.Value;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(parsing)) continue;
                AppEntry have;
                if (byName.TryGetValue(name, out have)) { have.Launch = "shell:AppsFolder\\" + parsing; have.IconKey = "shell:AppsFolder\\" + parsing; continue; }   // the shell's way of starting it (works for every kind)
                bool store = parsing.IndexOf('!') > 0 && parsing.IndexOf('\\') < 0;
                string file = store ? null : Shell.ResolveKnownFolder(parsing);
                if (file != null && !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) file = null;
                var a = new AppEntry { Name = name, Launch = "shell:AppsFolder\\" + parsing, Folder = file, Kind = store ? "Store app" : "App", Id = "app:" + name.ToLowerInvariant(), IconKey = "shell:AppsFolder\\" + parsing, Fa = store ? "windows" : "rocket" };
                byName[name] = a; list.Add(a);
            }
            return list;
        }
    }

    // ---- the shell bits (COM): the AppsFolder list, shortcut targets, known folders, icons
    public static class Shell
    {
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attrs);
            void Compare(IShellItem psi, uint hint, out int order);
        }
        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumShellItems
        {
            [PreserveSig] int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Interface, SizeParamIndex = 0)] IShellItem[] items, out uint fetched);
            void Skip(uint celt); void Reset(); void Clone(out IEnumShellItems e);
        }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbmp); }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        static readonly Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), IID_IEnum = new Guid("70629033-e363-4a28-a567-0db78006e6d7"),
            IID_Image = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), BHID_EnumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");

        // (display name, parsing name) of every entry in shell:AppsFolder
        public static List<KeyValuePair<string, string>> AppsFolder()
        {
            var r = new List<KeyValuePair<string, string>>();
            try
            {
                object o; SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, IID_IShellItem, out o);
                var folder = (IShellItem)o; object eo;
                folder.BindToHandler(IntPtr.Zero, BHID_EnumItems, IID_IEnum, out eo);
                var en = (IEnumShellItems)eo; var one = new IShellItem[1]; uint got;
                int guard = 0;
                while (en.Next(1, one, out got) == 0 && got == 1 && guard++ < 5000)
                {
                    try { string name, parsing; one[0].GetDisplayName(0, out name); one[0].GetDisplayName(0x80018001, out parsing); r.Add(new KeyValuePair<string, string>(name, parsing)); }
                    catch { }
                    finally { if (one[0] != null) Marshal.ReleaseComObject(one[0]); one[0] = null; }
                }
                Marshal.ReleaseComObject(en); Marshal.ReleaseComObject(folder);
            }
            catch { }
            return r;
        }
        // "{6D809377-...}\Mozilla Firefox\firefox.exe" -> "C:\Program Files\Mozilla Firefox\firefox.exe"; a plain path stays; null otherwise
        public static string ResolveKnownFolder(string parsing)
        {
            try
            {
                if (parsing.Length > 3 && parsing[1] == ':' && parsing[2] == '\\') return parsing;
                if (!parsing.StartsWith("{")) return null;
                int end = parsing.IndexOf('}'); if (end < 0) return null;
                var id = new Guid(parsing.Substring(0, end + 1)); IntPtr p;
                if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out p) != 0) return null;
                var root = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p);
                return root + parsing.Substring(end + 1);
            }
            catch { return null; }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkCo { }
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int cch, IntPtr fd, uint flags);
        }
        [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPersistFile
        {
            void GetClassID(out Guid id); [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        }
        // where a shortcut points (read only - STGM_READ); null when it can't be read
        public static string LinkTarget(string lnk)
        {
            object o = null;
            try
            {
                o = new ShellLinkCo(); ((IPersistFile)o).Load(lnk, 0);
                var sb = new System.Text.StringBuilder(1024); ((IShellLinkW)o).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4);   // SLGP_RAWPATH off, UNC ok
                var t = sb.ToString(); return string.IsNullOrWhiteSpace(t) ? null : Environment.ExpandEnvironmentVariables(t);
            }
            catch { return null; }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }

        // ---- icons (UI thread; cached)
        static readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAP bm);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }

        public static ImageSource ItemIcon(string parsing)
        {
            if (string.IsNullOrEmpty(parsing)) return null;
            ImageSource img; if (icons.TryGetValue("i|" + parsing, out img)) return img;
            img = null; object o = null; IntPtr hb = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(parsing, IntPtr.Zero, IID_Image, out o);
                if (((IShellItemImageFactory)o).GetImage(new SIZE { cx = 32, cy = 32 }, 0x1 | 0x4, out hb) == 0 && hb != IntPtr.Zero) img = FromHBitmap(hb);
            }
            catch { }
            finally { if (hb != IntPtr.Zero) DeleteObject(hb); if (o != null) Marshal.ReleaseComObject(o); }
            icons["i|" + parsing] = img; return img;
        }
        // the preview pane: Windows' own thumbnail of a file (images, videos, documents with a thumbnail handler), or null.
        // Never on the UI thread (it can take a moment) - Preview calls it from its worker.
        public static ImageSource Thumbnail(string path, int size)
        {
            object o = null; IntPtr hb = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, IID_Image, out o);
                if (((IShellItemImageFactory)o).GetImage(new SIZE { cx = size, cy = size }, 0x8, out hb) == 0 && hb != IntPtr.Zero) return FromHBitmap(hb);   // SIIGBF_THUMBNAILONLY
            }
            catch { }
            finally { if (hb != IntPtr.Zero) DeleteObject(hb); if (o != null) Marshal.ReleaseComObject(o); }
            return null;
        }
        static ImageSource FromHBitmap(IntPtr hb)
        {
            var bm = new BITMAP(); if (GetObject(hb, Marshal.SizeOf(typeof(BITMAP)), ref bm) == 0) return null;
            int w = bm.bmWidth, h = bm.bmHeight; if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;
            var bi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var px = new byte[w * h * 4]; var dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, hb, 0, (uint)h, px, ref bi, 0) == 0) return null; } finally { ReleaseDC(IntPtr.Zero, dc); }
            bool anyAlpha = false; for (int k = 3; k < px.Length; k += 4) if (px[k] != 0) { anyAlpha = true; break; }
            if (!anyAlpha) for (int k = 3; k < px.Length; k += 4) px[k] = 255;   // old-style icons without alpha
            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4); src.Freeze(); return src;
        }
        // the icon Windows shows for this kind of file ("x.pdf"), or for folders - by extension only
        public static ImageSource TypeIcon(string ext, bool folder)
        {
            var key = folder ? "t|<dir>" : "t|" + (ext ?? "").ToLowerInvariant();
            if (!folder && (key == "t|.exe" || key == "t|.lnk" || key == "t|.ico")) key = "t|.exe";
            ImageSource img; if (icons.TryGetValue(key, out img)) return img;
            img = null;
            try
            {
                var fi = new Native.SHFILEINFO();
                var r = Native.SHGetFileInfo(folder ? "folder" : "x" + (ext ?? ""), folder ? 0x10u : 0x80u, ref fi, (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), 0x100 | 0x10);   // SHGFI_ICON | SHGFI_USEFILEATTRIBUTES (large)
                if (r != IntPtr.Zero && fi.hIcon != IntPtr.Zero)
                {
                    try { var b = Imaging.CreateBitmapSourceFromHIcon(fi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); img = b; }
                    finally { Native.DestroyIcon(fi.hIcon); }
                }
            }
            catch { }
            icons[key] = img; return img;
        }
    }
}
