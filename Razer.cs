using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal static class Razer
{
    [DllImport("hid.dll")] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] data, int length);
    [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, [In, Out] byte[] data, int length);

    // Windows prefixes the 90-byte report with a zero report ID.
    const byte Level = 0x80, Charging = 0x84;
    static byte Checksum(byte[] data)
    {
        byte sum = 0;
        for (int i = 3; i < 89; i++) sum ^= data[i];
        return sum;
    }

    internal static byte Parse(byte[] data, byte command)
    {
        if (data == null || data.Length != 91 || data[0] != 0 || data[1] != 2 ||
            data[2] != 0x1f || data[3] != 0 || data[4] != 0 || data[5] != 0 ||
            data[6] != 2 || data[7] != 7 || data[8] != command || data[89] != Checksum(data))
            throw new IOException("Invalid Razer battery report");
        return data[10];
    }

    static byte Ask(SafeFileHandle h, byte command)
    {
        var request = new byte[91];
        request[2] = 0x1f;
        request[6] = 2;
        request[7] = 7;
        request[8] = command;
        request[89] = Checksum(request);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!HidD_SetFeature(h, request, request.Length)) break;
            Thread.Sleep(65);
            var reply = new byte[91];
            if (!HidD_GetFeature(h, reply, reply.Length)) break;
            if (reply[1] == 1 || reply[1] == 4) continue; // Busy or asleep, never report 0%.
            return Parse(reply, command);
        }
        throw new IOException("Razer mouse unavailable");
    }

    internal static int Percent(byte level)
    {
        return (level * 100 + 127) / 255;
    }

    internal static Reading Query(SafeFileHandle h, bool wireless)
    {
        return new Reading {
            Percent = Percent(Ask(h, Level)),
            Power = !wireless || Ask(h, Charging) != 0,
            Connection = wireless ? "Wireless" : "USB"
        };
    }
}
