// Hallow Find - what can be done with a file or folder result besides opening it:
//   Ctrl+C          copy the file itself (Explorer can paste it)          Ctrl+Shift+C   copy its path
//   Alt+Enter       Windows' Properties window (SHObjectProperties)       Delete         move it to the Recycle Bin (asks first;
//   Open with...    Windows' own "Open with" dialog (SHOpenWithDialog)                    IFileOperation, so Explorer's undo works)
//   Open in Hallow Files   when Hallow Files is installed
// The real calls live here (FileOps); the search bar goes through ILauncher, so tests and test mode only write requests down.
// And the preview pane's readers: the first lines of a text file (PreviewText) and size / dates / a thumbnail (Preview), always
// read off the UI thread. Preview reads only the one selected file, and only while the pane is switched on.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowFind
{
    public static class FileOps
    {
        // ---- Recycle Bin / delete through IFileOperation (the shell's own copy engine: undo in Explorer, no extra prompts)
        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] class FileOperationCo { }
        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise(IntPtr sink, out uint cookie); void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string msg); void SetProgressDialog(IntPtr dlg);
            void SetProperties(IntPtr props); void SetOwnerWindow(IntPtr hwnd);
            void ApplyPropertiesToItem(IntPtr item); void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
            void MoveItem(IntPtr item, IntPtr dest, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); void MoveItems(IntPtr items, IntPtr dest);
            void CopyItem(IntPtr item, IntPtr dest, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); void CopyItems(IntPtr items, IntPtr dest);
            void DeleteItem(IShellItemRef item, IntPtr sink); void DeleteItems(IntPtr items);
            void NewItem(IntPtr dest, uint attrs, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IntPtr sink);
            void PerformOperations();
            [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
        }
        // IShellItem, only to be handed back to the shell (no methods called), so the right interface pointer is passed
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellItemRef { }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);
        static readonly Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOFX_RECYCLEONDELETE = 0x80000;

        // recycle = true: to the Recycle Bin (what the search bar does). false = gone for good - only the tests use that, and only
        // on their own temp files. Test mode refuses anything outside the test folder either way. null = done, else why not.
        // Must run on an STA thread (the search bar starts one).
        public static string Delete(string path, bool recycle)
        {
            if (string.IsNullOrEmpty(path)) return "Nothing to delete.";
            if (Paths.TestMode && !Paths.UnderTestDir(path)) return "Test mode: only files inside the test folder.";
            if (!File.Exists(path) && !Directory.Exists(path)) return "It isn't there any more.";
            object item = null; IFileOperation op = null;
            try
            {
                op = (IFileOperation)new FileOperationCo();
                op.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | (recycle ? FOF_ALLOWUNDO | FOFX_RECYCLEONDELETE : 0));
                SHCreateItemFromParsingName(path, IntPtr.Zero, IID_IShellItem, out item);
                op.DeleteItem((IShellItemRef)item, IntPtr.Zero);
                op.PerformOperations();
                if (op.GetAnyOperationsAborted()) return "Windows didn't delete it (in use, or no permission).";
                return File.Exists(path) || Directory.Exists(path) ? "Windows didn't delete it (in use, or no permission)." : null;
            }
            catch (Exception e) { return "Couldn't delete it: " + e.Message; }
            finally { if (item != null) Marshal.ReleaseComObject(item); if (op != null) Marshal.ReleaseComObject(op); }
        }
        // runs Delete on a fresh STA thread and waits (the UI thread stays free to paint in between)
        public static string DeleteOnSta(string path, bool recycle)
        {
            string r = null;
            var t = new Thread(() => r = Delete(path, recycle)) { IsBackground = true, Name = "recycle" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(60000);
            return r;
        }

        // ---- copy the file itself: what Explorer puts on the clipboard for Ctrl+C (a file drop list + "copy", not "move")
        public static DataObject FileDropData(IEnumerable<string> paths)
        {
            var list = new StringCollection(); foreach (var p in paths) list.Add(p);
            var d = new DataObject(); d.SetFileDropList(list);
            d.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }));   // DROPEFFECT_COPY
            return d;
        }
        public static string CopyFile(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return "It isn't there any more.";
            for (int i = 0; i < 5; i++) { try { Clipboard.SetDataObject(FileDropData(new[] { path }), true); return null; } catch { Thread.Sleep(40); } }
            return "The clipboard is busy - try again.";
        }

        // ---- Windows' Properties window and "Open with" dialog
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHObjectProperties(IntPtr hwnd, uint type, string name, string page);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OPENASINFO { public string pcszFile, pcszClass; public uint oaifInFlags; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHOpenWithDialog(IntPtr hwnd, ref OPENASINFO info);
        public static string Properties(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return "It isn't there any more.";
            return SHObjectProperties(IntPtr.Zero, 0x2, path, null) ? null : "Windows couldn't show its properties.";   // SHOP_FILEPATH
        }
        public static string OpenWith(string path)
        {
            if (!File.Exists(path)) return "Open with works on files.";
            var info = new OPENASINFO { pcszFile = path, oaifInFlags = 0x4 | 0x20 };   // OAIF_EXEC | OAIF_HIDE_REGISTRATION (never changes your defaults)
            int hr = SHOpenWithDialog(IntPtr.Zero, ref info);
            return hr >= 0 || hr == unchecked((int)0x800704C7) ? null : "Windows couldn't show Open with.";   // cancelled is fine
        }

        // ---- Hallow Files (when installed): open the folder there
        public static string FilesExe()
        {
            if (Paths.TestMode) return Path.Combine(Paths.TestDir, "HallowFiles.exe");   // tests drop a stand-in there (never started)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Hallow Files", "HallowFiles.exe");
        }
        public static bool FilesInstalled() { try { return File.Exists(FilesExe()); } catch { return false; } }
    }

    // ---- the first lines of a text file, for the preview pane. Reads at most `maxBytes`; null = not text (or not readable).
    public static class PreviewText
    {
        public static readonly HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".txt", ".md", ".log", ".ini", ".cfg", ".conf", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".toml", ".html", ".htm", ".css", ".scss",
            ".js", ".ts", ".tsx", ".jsx", ".cs", ".c", ".h", ".cpp", ".hpp", ".java", ".kt", ".go", ".rs", ".py", ".rb", ".php", ".lua", ".sql", ".sh",
            ".ps1", ".psm1", ".bat", ".cmd", ".reg", ".xaml", ".csproj", ".sln", ".gitignore", ".editorconfig", ".srt", ".nfo", ".properties", ".env" };
        public static bool IsText(string path) { var e = Path.GetExtension(path ?? ""); return e.Length > 0 && Exts.Contains(e); }

        public static List<string> Read(string path, int maxLines, int maxBytes, int maxLineChars)
        {
            try
            {
                byte[] buf; int n;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
                {
                    buf = new byte[Math.Max(1, maxBytes)]; n = 0;
                    while (n < buf.Length) { int got = f.Read(buf, n, buf.Length - n); if (got <= 0) break; n += got; }
                }
                return Decode(buf, n, maxLines, maxLineChars);
            }
            catch { return null; }
        }
        public static List<string> Decode(byte[] buf, int n, int maxLines, int maxLineChars)
        {
            string text; int start = 0;
            if (n >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) text = Encoding.Unicode.GetString(buf, 2, (n - 2) & ~1);
            else if (n >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) text = Encoding.BigEndianUnicode.GetString(buf, 2, (n - 2) & ~1);
            else
            {
                if (n >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) start = 3;
                for (int i = start; i < n; i++) if (buf[i] == 0) return null;   // a NUL byte: binary, not text
                try { text = new UTF8Encoding(false, true).GetString(buf, start, n - start); }
                catch (DecoderFallbackException)
                {
                    // cut in the middle of a character at the end, or not UTF-8 at all (then the PC's ANSI code page)
                    int cut = n; while (cut > start && cut > n - 4 && (buf[cut - 1] & 0xC0) == 0x80) cut--;
                    if (cut > start && buf[cut - 1] >= 0xC0) cut--;
                    try { text = new UTF8Encoding(false, true).GetString(buf, start, cut - start); }
                    catch (DecoderFallbackException) { text = Encoding.Default.GetString(buf, start, n - start); }
                }
            }
            var lines = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (lines.Count >= maxLines) break;
                var l = raw.Replace("\t", "    ");
                var clean = new StringBuilder(l.Length);
                foreach (var ch in l) clean.Append(char.IsControl(ch) ? ' ' : ch);
                l = clean.ToString();
                lines.Add(l.Length > maxLineChars ? l.Substring(0, maxLineChars) + "…" : l);
            }
            return lines;
        }
    }

    // what the preview pane shows for one result
    public class PreviewInfo
    {
        public string Path, Name; public bool IsDir, Missing;
        public long Size = -1; public DateTime? Modified, Created;
        public int Items = -1;                 // folders: entries in the index
        public List<string> Lines;             // text files
        public ImageSource Image;              // thumbnail (frozen)
    }

    // loads previews on one background STA thread (the shell's thumbnail factory likes STA); the newest request wins
    public class PreviewLoader : IDisposable
    {
        public Func<string, bool, PreviewInfo> Source = Preview.FromDisk;
        readonly object gate = new object(); Thread worker; bool stopping;
        string wantPath; bool wantDir; Action<PreviewInfo> wantDone; int seq;
        public void Request(string path, bool dir, Action<PreviewInfo> done)
        {
            lock (gate)
            {
                wantPath = path; wantDir = dir; wantDone = done; seq++;
                if (worker == null)
                {
                    worker = new Thread(Loop) { IsBackground = true, Name = "preview", Priority = ThreadPriority.BelowNormal };
                    worker.SetApartmentState(ApartmentState.STA); worker.Start();
                }
                Monitor.PulseAll(gate);
            }
        }
        void Loop()
        {
            int done = 0;
            for (; ; )
            {
                string p; bool d; Action<PreviewInfo> cb; int my;
                lock (gate)
                {
                    while (!stopping && seq == done) Monitor.Wait(gate);
                    if (stopping) return;
                    p = wantPath; d = wantDir; cb = wantDone; my = seq;
                }
                PreviewInfo info = null;
                try { info = Source(p, d); } catch { }
                done = my;
                bool newest; lock (gate) newest = seq == my;
                if (newest && cb != null) try { cb(info); } catch { }
            }
        }
        public void Dispose() { lock (gate) { stopping = true; Monitor.PulseAll(gate); } }
    }

    public static class Preview
    {
        public static readonly HashSet<string> ImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".tif", ".tiff", ".ico", ".svg", ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".pdf", ".psd" };
        public static PreviewInfo FromDisk(string path, bool dir)
        {
            var p = new PreviewInfo { Path = path, Name = System.IO.Path.GetFileName(path.TrimEnd('\\')), IsDir = dir };
            try
            {
                if (dir)
                {
                    var di = new DirectoryInfo(path); if (!di.Exists) { p.Missing = true; return p; }
                    p.Modified = di.LastWriteTime; p.Created = di.CreationTime;
                    return p;
                }
                var fi = new FileInfo(path); if (!fi.Exists) { p.Missing = true; return p; }
                p.Size = fi.Length; p.Modified = fi.LastWriteTime; p.Created = fi.CreationTime;
                var ext = fi.Extension;
                if (PreviewText.IsText(path)) p.Lines = PreviewText.Read(path, 40, 16 * 1024, 2000);   // 1.2: long lines wrap in the pane (1.1: cut at 160 and clipped)
                else if (ImageExts.Contains(ext)) p.Image = Shell.Thumbnail(path, 256);
            }
            catch { }
            return p;
        }
    }
}
