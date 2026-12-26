using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Linq;

using Microsoft.Win32.SafeHandles;

internal static class Pulsar
{
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid g, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] buffer, int count, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint mode, int share, IntPtr security, int disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buffer, int size);

    static bool IsBatteryInterface(SafeFileHandle handle)
    {
        IntPtr data;
        if (!HidD_GetPreparsedData(handle, out data)) return false;
        try
        {
            var caps = new ushort[32];
            return HidP_GetCaps(data, caps) == 0x110000 && caps[1] == 0xff02 && caps[2] == 17 && caps[3] == 17;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    // Only the status (03) and battery (04) requests are used. No configuration commands.
    static byte[] Ask(FileStream stream, byte command)
    {
        var request = new byte[17];
        request[0] = 8; request[1] = command; request[16] = (byte)(0x55 - 8 - command);
        var handle = stream.SafeFileHandle;
        var response = new byte[17];
        var timer = Stopwatch.StartNew();
        if (!HidD_SetOutputReport(handle, request, 17)) throw new IOException("HID request failed with error " + Marshal.GetLastWin32Error());
        while (timer.ElapsedMilliseconds < 650)
        {
            var read = stream.ReadAsync(response, 0, 17);
            if (!read.Wait(Math.Max(1, 650 - (int)timer.ElapsedMilliseconds)))
            {
                CancelIoEx(handle, IntPtr.Zero);
                try { read.Wait(100); } catch (AggregateException) { }
                break;
            }
            if (read.Result != 17) break;
            if (response[0] != 8 || response[1] != command) continue;
            if ((response.Sum(v => (int)v) & 255) != 0x55) throw new IOException("Invalid checksum");
            return response;
        }
        throw new IOException("No response from the mouse");
    }

    internal static Reading Parse(byte[] b, string connection)
    {
        if (b == null || b.Length != 17 || b[0] != 8 || b[1] != 4) throw new IOException("Invalid battery report");
        int mv = b[8] * 256 + b[9];
        if (b[6] > 100 || b[7] > 1 || mv < 2000 || mv > 5000) throw new IOException("Invalid battery reading");
        return new Reading { Percent = b[6], Power = b[7] == 1, Millivolts = mv, Connection = connection };
    }

    internal static Reading Query()
    {
        Guid g; HidD_GetHidGuid(out g);
        int n;
        if (CM_Get_Device_Interface_List_SizeW(out n, ref g, null, 0) != 0) throw new IOException("Could not list HID devices");
        var paths = new char[n];
        if (CM_Get_Device_Interface_ListW(ref g, null, paths, n, 0) != 0) throw new IOException("USB devices changed. Please refresh.");
        string error = "No supported mouse found";
        var devices = new string(paths).ToLowerInvariant().Split('\0');
        // Wired first. Only try known Pulsar IDs with the 17-byte battery protocol.
        foreach (var pid in new[] { "7507", "3414", "3527", "5504", "5406" })
        {
            bool wireless = pid == "5504" || pid == "5406";
            foreach (var path in devices.Where(x => x.Contains("vid_3710&pid_" + pid + "&mi_01&col")))
            {
                using (var h = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid || !IsBatteryInterface(h)) continue;
                }
                try
                {
                    using (var h = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
                    {
                        if (h.IsInvalid) throw new IOException("Cannot access the mouse");
                        using (var stream = new FileStream(h, FileAccess.ReadWrite, 17, true))
                        {
                            if (wireless && Ask(stream, 3)[6] != 1) throw new IOException("Mouse is offline or asleep");
                            return Parse(Ask(stream, 4), wireless ? "Wireless" : "USB");
                        }
                    }
                }
                catch (Exception ex) { error = ex.GetBaseException().Message; }
            }
        }
        throw new IOException(error);
    }
}
