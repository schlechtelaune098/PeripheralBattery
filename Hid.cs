using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class Hid
{
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid g, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] buffer, int count, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint mode, int share, IntPtr security, int disposition, uint flags, IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);

    internal static string[] Paths()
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

    internal static bool Matches(SafeFileHandle handle, bool razer)
    {
        IntPtr data;
        if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out data)) return false;
        try
        {
            var caps = new ushort[32];
            if (HidP_GetCaps(data, caps) != 0x110000) return false;
            // Windows HIDP_CAPS: usage, usage page, input, output, feature lengths.
            if (razer) return caps[0] == 2 && caps[1] == 1 && caps[4] == 91;
            return caps[1] == 0xff02 && caps[2] == 17 && caps[3] == 17;
        }
        finally { HidD_FreePreparsedData(data); }
    }
}

// A receiver identifies its family, not necessarily the mouse paired with it.
internal sealed class Mouse
{
    internal readonly string Name, Prefix;
    internal readonly bool Wireless, IsRazer;
    internal readonly int Pid;

    Mouse(int vendor, int pid, string name, bool wireless)
    {
        Name = name;
        Pid = pid;
        Wireless = wireless;
        IsRazer = vendor == 0x1532;
        Prefix = @"\\?\hid#vid_" + vendor.ToString("x4") + "&pid_" + pid.ToString("x4")
            + (IsRazer ? "&mi_00#" : "&mi_01&col");
    }

    // One result per brand. Prefer the cable when the receiver is also plugged in.
    internal static readonly Mouse[] Supported = {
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

    internal Reading Read(string[] paths)
    {
        foreach (var path in paths.Where(p => p.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using (var h = Hid.Open(path, false))
            {
                if (!Hid.Matches(h, IsRazer)) continue;
                if (IsRazer) return Razer.Query(h, Wireless);
            }
            return Pulsar.Query(path, Wireless);
        }
        return null;
    }
}
