using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed class Hid
{
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid g, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] buffer, int count, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint mode, int share, IntPtr security, int disposition, uint flags, IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);

    static string[] Paths()
    {
        Guid g; HidD_GetHidGuid(out g);
        int n;
        if (CM_Get_Device_Interface_List_SizeW(out n, ref g, null, 0) != 0) throw new IOException("Could not list HID devices");
        var paths = new char[n];
        if (CM_Get_Device_Interface_ListW(ref g, null, paths, n, 0) != 0) throw new IOException("USB devices changed. Please refresh.");
        return new string(paths).ToLowerInvariant().Split('\0');
    }

    internal static SafeFileHandle Open(string path, bool readWrite)
    {
        return CreateFileW(path, readWrite ? 0xc0000000u : 0u, 3, IntPtr.Zero, 3,
            readWrite ? 0x40000000u : 0u, IntPtr.Zero);
    }

    // Only keep the two relevant USB interfaces. Never print a Windows device path.
    static readonly Regex UsbId = new Regex(
        @"^\\\\\?\\hid#vid_(3710|1532)&pid_([a-f0-9]{4})&mi_(00|01)(?:&col[a-f0-9]{2})?#",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal readonly Mouse Model;
    readonly string path;
    readonly int number;
    readonly ushort[] caps;

    Hid(string path, Match id, ushort[] caps)
    {
        this.path = path;
        this.caps = caps;
        number = Convert.ToInt32(id.Groups[3].Value, 16);
        Model = Mouse.Find(Convert.ToInt32(id.Groups[1].Value, 16), Convert.ToInt32(id.Groups[2].Value, 16));
    }

    static ushort[] Caps(string path)
    {
        using (var h = Open(path, false))
        {
            IntPtr data;
            if (h.IsInvalid || !HidD_GetPreparsedData(h, out data)) return null;
            try
            {
                var values = new ushort[32];
                return HidP_GetCaps(data, values) == 0x110000 ? values : null;
            }
            finally { HidD_FreePreparsedData(data); }
        }
    }

    internal static Hid[] Scan(string[] paths, bool? razer, Func<string, ushort[]> inspect)
    {
        var devices = new List<Hid>();
        foreach (var path in paths)
        {
            var id = UsbId.Match(path);
            if (!id.Success || (razer.HasValue && razer.Value != (id.Groups[1].Value == "1532"))) continue;
            devices.Add(new Hid(path, id, inspect(path)));
        }
        return devices.ToArray();
    }

    internal static Hid[] Scan(bool? razer)
    {
        return Scan(Paths(), razer, Caps);
    }

    // HIDP_CAPS starts with usage, usage page, and input, output and feature lengths.
    bool IsMouse { get { return caps != null && caps[1] == 1 && caps[0] == 2; } }

    bool Compatible(Hid[] devices)
    {
        if (caps == null) return false;
        if (Model.IsRazer)
            return number == 0 && IsMouse && caps[4] == 91 &&
                (!Model.Auto || (caps[2] > 0 && caps[3] == 0));
        if (number != 1 || caps[1] != 0xff02 || caps[2] != 17 || caps[3] != 17) return false;
        if (!Model.Auto) return true;
        return caps[0] == 2 && caps[4] == 0 &&
            devices.Any(d => d.Model.Id == Model.Id && d.number == 0 && d.IsMouse);
    }

    internal static IEnumerable<Hid> Candidates(Hid[] devices)
    {
        return devices.Where(d => d.Compatible(devices))
            .OrderBy(d => d.Model.IsRazer).ThenBy(d => d.Model.Auto).ThenBy(d => d.Model.Wireless);
    }

    internal static string Diagnostics(Hid[] devices)
    {
        if (devices.Length == 0) return "No Pulsar or Razer USB interfaces found.";
        var lines = new List<string>();
        foreach (var group in devices.GroupBy(d => d.Model.Id))
        {
            var device = group.First().Model;
            var match = group.FirstOrDefault(d => d.Compatible(devices));
            var port = match ?? group.FirstOrDefault(d => d.caps != null && d.caps[1] == 0xff02)
                ?? group.FirstOrDefault(d => d.IsMouse) ?? group.First();
            var c = port.caps;
            string info = c == null ? "HID details unavailable" :
                string.Format("MI_{0:00} usage={1:X4}/{2:X4} in={3} out={4} feature={5}",
                    port.number, c[1], c[0], c[2], c[3], c[4]);
            string result = match == null ? "skipped" : device.Auto ? "auto candidate" : "known";
            lines.Add(device.Id + " | " + device.Name + " | " + result + " | " + info);
        }
        return string.Join(Environment.NewLine, lines);
    }

    internal Reading Read()
    {
        if (!Model.IsRazer) return Pulsar.Query(path, Model.Wireless);
        using (var h = Open(path, false))
        {
            if (h.IsInvalid) throw new IOException("Cannot access the mouse");
            return Razer.Query(h, Model.Wireless);
        }
    }
}

// A receiver identifies its family, not necessarily the mouse paired with it.
internal sealed class Mouse
{
    internal readonly string Name, Id;
    internal readonly bool Wireless, IsRazer, Auto;
    internal readonly int Pid;
    internal string Connection { get { return Auto ? "USB HID" : Wireless ? "Wireless" : "USB"; } }

    Mouse(int vendor, int pid, string name, bool wireless)
    {
        Pid = pid;
        IsRazer = vendor == 0x1532;
        Id = vendor.ToString("X4") + ":" + pid.ToString("X4");
        Wireless = wireless;
        Auto = name == null;
        Name = name ?? (IsRazer ? "Razer " : "Pulsar ") + pid.ToString("X4");
    }

    internal static Mouse Find(int vendor, int pid)
    {
        // Unlisted devices must report their own power state. Never assume a cable.
        return Known.FirstOrDefault(m => m.Pid == pid && m.IsRazer == (vendor == 0x1532))
            ?? new Mouse(vendor, pid, null, true);
    }

    static readonly Mouse[] Known = {
        new Mouse(0x3710, 0x7507, "Pulsar Feinmann F01 Noctua", false),
        new Mouse(0x3710, 0x3414, "Pulsar X2 CrazyLight", false),
        new Mouse(0x3710, 0x3527, "Pulsar X3 LHD CrazyLight", false),
        new Mouse(0x3710, 0x5504, "Pulsar LINK 2", true),
        new Mouse(0x3710, 0x5406, "Pulsar 8K", true),
        new Mouse(0x1532, 0x00c2, "Razer DeathAdder V3 Pro", false),
        new Mouse(0x1532, 0x00b6, "Razer DeathAdder V3 Pro", false),
        new Mouse(0x1532, 0x00c0, "Razer Viper V3 Pro", false),
        new Mouse(0x1532, 0x00aa, "Razer Basilisk V3 Pro", false),
        new Mouse(0x1532, 0x00c3, "Razer DeathAdder V3 Pro", true),
        new Mouse(0x1532, 0x00b7, "Razer DeathAdder V3 Pro", true),
        new Mouse(0x1532, 0x00c1, "Razer Viper V3 Pro", true),
        new Mouse(0x1532, 0x00ab, "Razer Basilisk V3 Pro", true)
    };
}
