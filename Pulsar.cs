using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Linq;

using Microsoft.Win32.SafeHandles;

internal static class Pulsar
{
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buffer, int size);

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

    internal static Reading Query(string path, bool wireless)
    {
        using (var h = Hid.Open(path, true))
        {
            if (h.IsInvalid) throw new IOException("Cannot access the mouse");
            using (var stream = new FileStream(h, FileAccess.ReadWrite, 17, true))
            {
                if (wireless && Ask(stream, 3)[6] != 1) throw new IOException("Mouse is offline or asleep");
                return Parse(Ask(stream, 4), wireless ? "Wireless" : "USB");
            }
        }
    }
}
