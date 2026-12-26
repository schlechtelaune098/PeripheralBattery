using System;
using System.IO;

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

    static void Main()
    {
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
