using System;
using System.IO;
using System.Linq;

// Synthetic replies only. No mouse or test framework required.
internal static class BatteryTests
{
    static int checks;

    static void Check(bool success, string test)
    {
        if (!success) throw new Exception("Failed: " + test);
        checks++;
    }

    static void Reject(byte[] report, string test)
    {
        try { Pulsar.Parse(report, "USB"); }
        catch (IOException) { checks++; return; }
        throw new Exception("Accepted invalid report: " + test);
    }

    static void TestRazer()
    {
        var report = new byte[91];
        report[1] = 2;
        report[2] = 0x1f;
        report[6] = 2;
        report[7] = 7;
        report[8] = 0x80;
        report[10] = 128;
        report[89] = 5;
        Check(Razer.Percent(Razer.Parse(report, 0x80)) == 50, "Razer battery");
        Check(Razer.Percent(0) == 0 && Razer.Percent(255) == 100, "Razer range");
        Check(Razer.Percent(64) == 25 && Razer.Percent(66) == 26, "Razer resolution");
        report[8] = 0x84;
        report[10] = 1;
        report[89] = 0x80;
        Check(Razer.Parse(report, 0x84) == 1, "Razer charging");
        RejectRazer(report, 0x80, "different command");
        report[1] = 1;
        RejectRazer(report, 0x84, "busy");
        report[1] = 4;
        RejectRazer(report, 0x84, "asleep");
        report[1] = 2;
        report[10] ^= 1;
        RejectRazer(report, 0x84, "checksum");
        RejectRazer(new byte[90], 0x84, "length");
    }

    static void RejectRazer(byte[] report, byte command, string test)
    {
        try { Razer.Parse(report, command); }
        catch (IOException) { checks++; return; }
        throw new Exception("Accepted invalid Razer report: " + test);
    }

    // Synthetic USB paths include private-looking suffixes to catch accidental disclosure.
    static void TestDiscovery()
    {
        const string pulsar = @"\\?\hid#vid_3710&pid_5678&mi_";
        const string razer = @"\\?\hid#vid_1532&pid_00ee&mi_";
        const string tail = "#private-serial#device-instance";
        string[] paths = { pulsar + "00" + tail, pulsar + "01&col05" + tail, razer + "00" + tail };
        var mouse = new ushort[] { 2, 1, 8, 0, 0 };
        var control = new ushort[] { 2, 0xff02, 17, 17, 0 };
        var feature = new ushort[] { 2, 1, 9, 0, 91 };
        Func<string, ushort[]> inspect = p => p.Contains("1532") ? feature : p.Contains("mi_01") ? control : mouse;
        var devices = Hid.Scan(paths, null, inspect);
        var matches = Hid.Candidates(devices).ToArray();
        Check(matches.Length == 2 && matches.All(d => d.Model.Auto), "unlisted USB devices");
        Check(!matches[0].Model.IsRazer && matches[1].Model.IsRazer, "brand order");
        Check(matches[0].Model.Connection == "USB HID", "unknown connection");
        string info = Hid.Diagnostics(devices);
        Check(info.Contains("3710:5678") && info.Contains("1532:00EE") &&
              info.Contains("auto candidate") && !info.Contains("private") &&
              !info.Contains("instance") && !info.Contains(@"\") && !info.Contains("#"), "diagnostic privacy");
        Check(Hid.Scan(paths, true, inspect).Length == 1, "Razer filter");
        Check(Hid.Scan(paths, false, inspect).Length == 2, "Pulsar filter");

        var wrong = new[] { paths[0].Replace("5678", "5679"), paths[1] };
        Check(!Hid.Candidates(Hid.Scan(wrong, null, inspect)).Any(), "unrelated mouse");
        Check(!Hid.Candidates(Hid.Scan(paths, null, p => null)).Any(), "inaccessible HID");
        Check(!Hid.Candidates(Hid.Scan(paths, null, p => new ushort[] { 6, 1, 9, 0, 91 })).Any(), "keyboard");
        Check(Hid.Scan(new[] { paths[2].Replace("1532", "9999"), paths[1].Replace("5678", "56789") },
            null, p => { throw new Exception("Unexpected access"); }).Length == 0, "other vendors and bad IDs");

        var known = paths.Concat(paths.Select(p => p.Replace("5678", "5504").Replace("00ee", "00c3"))).ToArray();
        var ordered = Hid.Candidates(Hid.Scan(known, null, inspect)).ToArray();
        Check(ordered.Length == 4 && !ordered[0].Model.Auto && !ordered[2].Model.Auto, "known first");
        feature[4] = 90;
        control[2] = 16;
        var invalid = Hid.Scan(paths, null, inspect);
        Check(!Hid.Candidates(invalid).Any() && Hid.Diagnostics(invalid).Contains("skipped"), "wrong report sizes");
    }

    static void Main()
    {
        TestDiscovery();
        TestRazer();
        var report = new byte[17];
        report[0] = 8;
        report[1] = 4;
        report[6] = 70;
        report[8] = 0x0F;
        report[9] = 0xA0;
        var reading = Pulsar.Parse(report, "Wireless");
        Check(reading.Percent == 70 && reading.Millivolts == 4000 &&
              !reading.Power && reading.Connection == "Wireless", "wireless reading");
        report[6] = 73;
        Check(Pulsar.Parse(report, "Wireless").Percent == 73, "no rounding of Pulsar data");

        report[6] = 0;
        Check(Pulsar.Parse(report, "Wireless").Percent == 0, "empty battery");
        report[6] = 100;
        report[7] = 1;
        reading = Pulsar.Parse(report, "USB");
        Check(reading.Percent == 100 && reading.Power && reading.Connection == "USB", "USB power");

        report[6] = 101;
        Reject(report, "percentage");
        report[6] = 50;
        report[7] = 2;
        Reject(report, "power flag");
        report[7] = 0;
        report[8] = 0;
        Reject(report, "low voltage");
        report[8] = 20;
        Reject(report, "high voltage");
        report[8] = 15;
        report[0] = 7;
        Reject(report, "report ID");
        report[0] = 8;
        report[1] = 3;
        Reject(report, "command");
        Reject(null, "missing data");
        Reject(new byte[16], "short report");
        Reject(new byte[18], "long report");
        Console.WriteLine("Passed {0} battery tests.", checks);
    }
}
