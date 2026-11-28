// Hallow Find - which drives exist. Fixed drives are indexed unless switched off; removable drives (USB sticks, SD cards) only
// when you switch one on in Settings - it's remembered by its volume serial number, so it's indexed whenever it's plugged in
// (whatever letter it gets) and dropped from the index when it's pulled out; network shares only when you add them (\\server\share
// or a mapped drive letter) - they're walked again every so often (30 minutes by default) and watched only if the server
// supports change notifications. Optical drives and RAM disks are never indexed.
// IDriveSource is the seam: RealDrives asks Windows, FakeDrives (tests, --snap, test mode) is a list the tests change.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace HallowFind
{
    public class DriveDesc
    {
        public string Root;     // "E:" (or a test folder)
        public string Kind;     // fixed | removable | network | other
        public string Id;       // removable: "vol:1A2B3C4D" (volume serial number); otherwise the root
        public string Label;    // "USB stick"
        public string Format;   // "exFAT"
        public long Total;      // bytes
        public bool Ready;
        public string Describe() { return Root + "   " + (string.IsNullOrWhiteSpace(Label) ? (Kind == "removable" ? "USB drive" : "Local disk") : Label) + (Ready && Format != null ? "   (" + Format + ", " + Searcher.Size(Total) + ")" : ""); }
    }

    // a removable drive you switched on (remembered while it's unplugged)
    [DataContract]
    public class KnownDrive
    {
        [DataMember] public string Id;
        [DataMember] public string Label;
    }

    public interface IDriveSource
    {
        List<DriveDesc> List();
        bool Reachable(string path);   // a network share answers (may take a few seconds - never called on the UI thread)
    }

    public class RealDrives : IDriveSource
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformation(string root, StringBuilder name, int nameSize, out uint serial, out uint maxComp, out uint flags, StringBuilder fs, int fsSize);
        public List<DriveDesc> List()
        {
            var l = new List<DriveDesc>();
            DriveInfo[] all; try { all = DriveInfo.GetDrives(); } catch { return l; }
            foreach (var d in all)
            {
                try
                {
                    var root = d.Name.TrimEnd('\\'); if (root.Length != 2) continue;
                    var kind = d.DriveType == DriveType.Fixed ? "fixed" : d.DriveType == DriveType.Removable ? "removable" : d.DriveType == DriveType.Network ? "network" : "other";
                    var dd = new DriveDesc { Root = root, Kind = kind, Id = root };
                    if (kind == "network") { l.Add(dd); continue; }   // never touched here: a dead server would make this slow
                    dd.Ready = d.IsReady;
                    if (dd.Ready)
                    {
                        dd.Label = d.VolumeLabel; dd.Format = d.DriveFormat; dd.Total = d.TotalSize;
                        uint serial, mc, fl;
                        if (kind == "removable" && GetVolumeInformation(root + "\\", null, 0, out serial, out mc, out fl, null, 0)) dd.Id = "vol:" + serial.ToString("X8");
                    }
                    l.Add(dd);
                }
                catch { }
            }
            return l;
        }
        public bool Reachable(string path)
        {
            bool ok = false;
            var t = new Thread(() => { try { ok = Directory.Exists(path.Length == 2 ? path + "\\" : path); } catch { } }) { IsBackground = true, Name = "share check" };
            t.Start();
            return t.Join(5000) && ok;
        }
    }

    // tests, test mode and --snap: drives are whatever the list says (roots are folders inside the test folder)
    public class FakeDrives : IDriveSource
    {
        public readonly List<DriveDesc> Items = new List<DriveDesc>();
        public readonly HashSet<string> Down = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // shares that don't answer
        public List<DriveDesc> List() { lock (Items) return Items.Select(d => new DriveDesc { Root = d.Root, Kind = d.Kind, Id = d.Id, Label = d.Label, Format = d.Format, Total = d.Total, Ready = d.Ready }).ToList(); }
        public bool Reachable(string path)
        {
            lock (Items) if (Down.Contains(path.TrimEnd('\\'))) return false;
            if (Snap.On) return true;
            try { return Directory.Exists(path); } catch { return false; }
        }
        public static FakeDrives Sample()
        {
            var f = new FakeDrives();
            f.Items.Add(new DriveDesc { Root = "C:", Kind = "fixed", Id = "C:", Label = "Windows", Format = "NTFS", Total = 999653638144, Ready = true });
            f.Items.Add(new DriveDesc { Root = "D:", Kind = "fixed", Id = "D:", Label = "Games", Format = "NTFS", Total = 2000263577600, Ready = true });
            f.Items.Add(new DriveDesc { Root = "E:", Kind = "removable", Id = "vol:5EED1234", Label = "Holiday stick", Format = "exFAT", Total = 62109253632, Ready = true });
            return f;
        }
    }
}
