// Hallow Find - the Hallow family link (v1): a named pipe other Hallow apps talk to ("HallowFamily.Find.<user>"),
// "HallowFind.exe --cmd <line>" for scripts, and status.json for apps that only read. Only this Windows user can open the pipe,
// never over the network. Nothing private goes over it: counts and states only - never a file name, path or search text.
// There is deliberately no "search" command: file names stay inside Hallow Find.
//   ping                       -> ok {"app":"Find","version":"1.1","look":"dark"}
//   status                     -> ok <the same JSON as status.json>
//   open [settings|index|tips] -> ok (no page = the search bar)
//   open-in <folder>           -> ok / error not a folder (the search bar scoped to that folder; --in adds "<TAB>text")
//   rebuild                    -> ok {"started":true}   (a full re-walk of every drive; search keeps working meanwhile)
//   menu / invoke <id>         -> Hallow Hub's one tray icon (same format as Mixer / Clips / Capture / Display)
//   quit                       -> ok (then saves the index and exits)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HallowFind
{
    public static class Family
    {
        // test mode: a pipe of its own (so a test copy runs next to the real one and Hub never sees it)
        public static string PipeName(string app)
        {
            var n = "HallowFamily." + app + "." + Environment.UserName;
            if (app == "Find" && Paths.TestMode) n += ".test" + (Paths.TestDir.ToLowerInvariant().GetHashCode() & 0x7FFFFFFF);
            return n;
        }

        public static volatile bool Stopping;
        public static void Serve(string app, Func<string, string> handler)
        {
            new Thread(() =>
            {
                var name = PipeName(app); int fails = 0;
                while (!Stopping)
                {
                    NamedPipeServerStream pipe = null;
                    try
                    {
                        var sec = new PipeSecurity();
                        sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
                        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
                        pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, sec);
                        pipe.WaitForConnection(); fails = 0;
                        var p = pipe; pipe = null;
                        new Thread(() => Handle(p, handler)) { IsBackground = true, Name = "family pipe" }.Start();
                    }
                    catch
                    {
                        if (pipe != null) try { pipe.Dispose(); } catch { }
                        Thread.Sleep(Math.Min(30000, 500 * ++fails));
                    }
                }
            }) { IsBackground = true, Name = "family server" }.Start();
        }
        static void Handle(NamedPipeServerStream p, Func<string, string> handler)
        {
            try
            {
                var line = ReadLine(p, 2000); string reply;
                if (line == null) reply = "error no command";
                else { try { reply = handler(line.Trim()) ?? "error unknown command"; } catch (Exception e) { reply = "error " + OneLine(e.Message); } }
                var b = new UTF8Encoding(false).GetBytes(OneLine(reply) + "\n");
                p.Write(b, 0, b.Length); p.Flush();
                try { p.WaitForPipeDrain(); } catch { }
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }
        public static string OneLine(string s) { return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); }

        static string ReadLine(Stream s, int ms)
        {
            string result = null;
            var t = new Thread(() =>
            {
                try
                {
                    var buf = new List<byte>(); var one = new byte[1];
                    while (buf.Count < 65536) { int n = s.Read(one, 0, 1); if (n <= 0 || one[0] == (byte)'\n') break; buf.Add(one[0]); }
                    result = Encoding.UTF8.GetString(buf.ToArray()).TrimEnd('\r');
                }
                catch { }
            }) { IsBackground = true };
            t.Start();
            if (!t.Join(ms)) { try { s.Dispose(); } catch { } return null; }
            return result;
        }

        // a line to another running Hallow app; null = not running (or no answer in time)
        public static string Send(string app, string line, int replyMs)
        {
            try
            {
                using (var c = new NamedPipeClientStream(".", PipeName(app), PipeDirection.InOut))
                {
                    c.Connect(1500);
                    var b = new UTF8Encoding(false).GetBytes(OneLine(line) + "\n"); c.Write(b, 0, b.Length); c.Flush();
                    return ReadLine(c, replyMs);
                }
            }
            catch { return null; }
        }

        // "HallowFind.exe --cmd <line>": prints the reply. 0 = ok, 1 = error, 2 = Hallow Find isn't running.
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
        // the console that started us
        public static TextWriter ConsoleOut()
        {
            var h = GetStdHandle(-11);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) AttachConsole(-1);
            try { return new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true }; } catch { return TextWriter.Null; }
        }
        public static int RunCmd(string line)
        {
            var h = GetStdHandle(-11);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) AttachConsole(-1);
            string reply = string.IsNullOrWhiteSpace(line) ? "error no command" : Send("Find", line.Trim(), 30000);
            int code = reply == null ? 2 : reply == "ok" || reply.StartsWith("ok ") ? 0 : 1;
            try { var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true }; o.WriteLine(reply ?? "error Hallow Find isn't running"); } catch { }
            return code;
        }

        public static string Json(object o) { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Serialize(o); }
        public static string Time(DateTime t) { return t.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture); }
        static readonly object fileLock = new object();
        public static void WriteStatus(string json)
        {
            lock (fileLock)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var f = Path.Combine(Paths.Dir, "status.json"); var tmp = f + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    for (int i = 0; ; i++)
                    {
                        try { if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); break; }
                        catch { if (i >= 5) throw; Thread.Sleep(50); }
                    }
                }
                catch { }
            }
        }
    }
}
