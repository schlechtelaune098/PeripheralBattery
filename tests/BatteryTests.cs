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

    static void Main()
    {
        var report = new byte[17];
        report[0] = 8;
        report[1] = 4;
        report[6] = 70;
        report[8] = 0x0F;
        report[9] = 0xA0;
        var reading = Pulsar.Parse(report, "Wireless");
        Check(reading.Percent == 70 && reading.Millivolts == 4000 &&
              !reading.Power && reading.Connection == "Wireless", "wireless reading");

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
