// Hallow Find - Windows calls (read-only ones, plus the few window flags the popup needs). Nothing here writes the registry or
// changes a Windows setting.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HallowFind
{
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

        // ---- windows / monitors
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

        // the work area (pixels) of the monitor the mouse is on; false = couldn't ask
        public static bool CursorWorkArea(out RECT work)
        {
            work = new RECT();
            try
            {
                POINT p; if (!GetCursorPos(out p)) return false;
                var mon = MonitorFromPoint(p, 2);   // MONITOR_DEFAULTTONEAREST
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return false;
                work = mi.rcWork; return true;
            }
            catch { return false; }
        }

        // ---- processes (game detection, read only)
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        public static string ExePath(int pid)
        {
            var h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { CloseHandle(h); }
        }

        // ---- background priority for the index walk: THREAD_MODE_BACKGROUND_BEGIN lowers CPU *and* I/O priority of this thread
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] public static extern bool SetThreadPriority(IntPtr thread, int priority);
        public static void BackgroundMode(bool on) { try { SetThreadPriority(GetCurrentThread(), on ? 0x00010000 : 0x00020000); } catch { } }

        // ---- the file walk
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public uint ftCreationLow, ftCreationHigh, ftLastAccessLow, ftLastAccessHigh, ftLastWriteLow, ftLastWriteHigh;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }
        public const int FindExInfoBasic = 1, FindExSearchNameMatch = 0, FIND_FIRST_EX_LARGE_FETCH = 2;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileEx(string name, int infoLevel, out WIN32_FIND_DATA data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool FindNextFile(IntPtr h, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll")] public static extern bool FindClose(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        public struct WIN32_FILE_ATTRIBUTE_DATA { public uint dwFileAttributes; public uint cLow, cHigh, aLow, aHigh, wLow, wHigh; public uint sizeHigh, sizeLow; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool GetFileAttributesEx(string name, int level, out WIN32_FILE_ATTRIBUTE_DATA data);

        public const uint AttrHidden = 0x2, AttrSystem = 0x4, AttrDirectory = 0x10, AttrReparse = 0x400;
        // "\\?\" so long paths work (absolute local paths only)
        public static string Long(string path) { return path.StartsWith(@"\\") ? path : @"\\?\" + path; }
        // FILETIME -> minutes since 1970-01-01 UTC (what the index keeps)
        public static int Minutes(uint low, uint high)
        {
            long ft = ((long)high << 32) | low;
            if (ft <= 116444736000000000L) return 0;
            long m = (ft - 116444736000000000L) / 600000000L;
            return m > int.MaxValue ? int.MaxValue : (int)m;
        }
        public static int Minutes(DateTime utc) { var m = (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMinutes; return m < 0 ? 0 : m > int.MaxValue ? int.MaxValue : (int)m; }
        public static DateTime FromMinutes(int m) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(m); }

        // one file or folder's attributes / size / time; false = not there (or not readable)
        public static bool Stat(string path, out uint attrs, out long size, out int minutes)
        {
            attrs = 0; size = 0; minutes = 0;
            WIN32_FILE_ATTRIBUTE_DATA d;
            if (!GetFileAttributesEx(Long(path), 0, out d)) return false;
            attrs = d.dwFileAttributes; size = (attrs & AttrDirectory) != 0 ? 0 : ((long)d.sizeHigh << 32) | d.sizeLow; minutes = Minutes(d.wLow, d.wHigh);
            return true;
        }

        // ---- icons for file types (by extension only - the file itself is never opened)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    }
}
