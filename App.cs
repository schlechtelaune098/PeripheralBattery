using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Reflection;

[assembly: AssemblyTitle("PeripheralBattery")]
[assembly: AssemblyDescription("Battery monitor for wireless mice")]
[assembly: AssemblyVersion("0.3.0.0")]

internal sealed class Reading
{
    internal Mouse Mouse;
    internal int Percent, Millivolts;
    internal bool Power;
    internal string Connection;
    internal string State { get { return Percent + "%  ·  " + (Power ? "External power" : "On battery"); } }
    internal string Detail { get { return Connection + (Millivolts > 0 ? "  ·  " + Millivolts + " mV" : ""); } }

    public override string ToString()
    {
        return Mouse.Name + " | " + (State + " | " + Detail).Replace("  ·  ", " | ");
    }
}

// One cache slot per brand for the tray and HASS.Agent. No files on disk.
internal static class MonitorData
{
    internal static MemoryMappedFile Open()
    {
        return MemoryMappedFile.CreateOrOpen(@"Local\PeripheralBattery.Battery.v2", 64);
    }

    internal static Reading[] Get(bool force, bool? razer = null, bool firstOnly = false)
    {
        using (var gate = new Mutex(false, @"Local\PeripheralBattery.Read.v1"))
        {
            try
            {
                if (!gate.WaitOne(3500)) throw new IOException("Another battery check is in progress");
            }
            catch (AbandonedMutexException) { }
            try
            {
                using (var shared = Open())
                using (var m = shared.CreateViewAccessor())
                {
                    var results = new List<Reading>(2);
                    string error = "No supported mouse found";
                    foreach (var device in Hid.Candidates(Hid.Scan(razer)))
                    {
                        if (firstOnly && results.Count != 0) break;
                        var mouse = device.Model;
                        if (results.Any(r => r.Mouse.IsRazer == mouse.IsRazer)) continue;

                        int slot = mouse.IsRazer ? 32 : 0;
                        long age = DateTime.UtcNow.Ticks - m.ReadInt64(slot);
                        if (!force && age >= 0 && age < TimeSpan.FromSeconds(60).Ticks && m.ReadInt32(slot + 8) == mouse.Pid)
                        {
                            results.Add(new Reading { Mouse = mouse, Percent = m.ReadInt32(slot + 12),
                                Millivolts = m.ReadInt32(slot + 16), Power = m.ReadBoolean(slot + 20),
                                Connection = mouse.Connection });
                            continue;
                        }
                        m.Write(slot, 0L);
                        Reading reading;
                        try { reading = device.Read(); }
                        catch (Exception ex) { error = ex.GetBaseException().Message; continue; }
                        reading.Mouse = mouse;
                        reading.Connection = mouse.Connection;
                        results.Add(reading);
                        m.Write(slot + 8, mouse.Pid);
                        m.Write(slot + 12, reading.Percent);
                        m.Write(slot + 16, reading.Millivolts);
                        m.Write(slot + 20, reading.Power);
                        m.Write(slot, DateTime.UtcNow.Ticks);
                    }
                    if (results.Count == 0) throw new IOException(error);
                    return results.ToArray();
                }
            }
            finally { gate.ReleaseMutex(); }
        }
    }
}

internal sealed class Tray : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    readonly NotifyIcon icon = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    readonly ToolStripItem title, state, detail, other;
    bool running, closed, preferRazer;
    readonly HashSet<string> warned = new HashSet<string>();
    Reading[] readings = new Reading[0];
    Icon current;
    string last;
    internal Tray()
    {
        title = menu.Items.Add("PeripheralBattery  ·  Mouse");
        title.Enabled = false;
        state = menu.Items.Add("Checking battery…");
        detail = menu.Items.Add("Looking for a mouse…");
        state.Enabled = detail.Enabled = false;
        other = menu.Items.Add("Switch mouse", null, delegate {
            if (readings.Length == 2) { preferRazer = !preferRazer; Display(); }
        });
        other.Available = false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Refresh now", null, delegate { Refresh(true); });
        menu.Items.Add("Exit", null, delegate { ExitThread(); });
        icon.ContextMenuStrip = menu;
        icon.MouseClick += delegate (object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) menu.Show(Cursor.Position);
        };
        SetIcon("?", Color.SlateGray);
        icon.Text = "PeripheralBattery | Checking battery";
        icon.Visible = true;
        tick.Interval = 100;
        tick.Tick += delegate { tick.Interval = 60000; Refresh(false); };
        tick.Start();
    }

    void SetIcon(string number, Color back)
    {
        using (var bmp = new Bitmap(64, 64))
        using (var g = Graphics.FromImage(bmp))
        using (var brush = new SolidBrush(back))
        using (var font = new Font("Segoe UI", number.Length == 3 ? 32f : 44f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fmt = new StringFormat(StringFormat.GenericTypographic))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(brush, 0, 0, 64, 64);
            fmt.Alignment = fmt.LineAlignment = StringAlignment.Center;
            fmt.FormatFlags |= StringFormatFlags.NoWrap;
            g.DrawString(number, font, Brushes.White, new PointF(32, 31), fmt);
            IntPtr h = bmp.GetHicon();
            try
            {
                var old = current;
                current = (Icon)Icon.FromHandle(h).Clone();
                icon.Icon = current;
                if (old != null) old.Dispose();
            }
            finally { DestroyIcon(h); }
        }
    }
    void Display()
    {
        var r = readings.FirstOrDefault(x => x.Mouse.IsRazer == preferRazer) ?? readings[0];
        var second = readings.FirstOrDefault(x => x != r);
        other.Available = second != null;
        if (second != null) other.Text = "Show " + second.Mouse.Name + " (" + second.Percent + "%)";
        last = r.Mouse.Name + " " + r.Percent + "% at " + DateTime.Now.ToString("HH:mm");
        title.Text = r.Mouse.Name;
        state.Text = r.State;
        detail.Text = r.Detail;
        icon.Text = r.Mouse.Name + " | " + r.State;
        SetIcon(r.Percent.ToString(), r.Power ? Color.FromArgb(0, 92, 160) :
            r.Percent <= 15 ? Color.Firebrick : r.Percent <= 30 ? Color.FromArgb(162, 81, 0) : Color.FromArgb(0, 104, 86));
    }

    async void Refresh(bool force)
    {
        if (running || closed) return;
        running = true;
        try
        {
            readings = await Task.Run(() => MonitorData.Get(force));
            if (closed) return;
            Display();
            foreach (var r in readings)
            {
                if (r.Power || r.Percent > 20) warned.Remove(r.Mouse.Id);
                if (!r.Power && r.Percent <= 15 && warned.Add(r.Mouse.Id))
                    icon.ShowBalloonTip(7000, r.Mouse.Name, r.Percent + "% remaining. Please charge your mouse.", ToolTipIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            if (closed) return;
            other.Available = false;
            title.Text = "PeripheralBattery";
            string msg = ex.GetBaseException().Message;
            state.Text = msg.Length > 54 ? msg.Substring(0, 51) + "…" : msg;
            detail.Text = last == null ? "Move the mouse and click Refresh now" : "Last reading " + last;
            SetIcon("?", Color.SlateGray);
            icon.Text = last == null ? "PeripheralBattery | Unavailable" : "Unavailable | " + last;
        }
        finally { running = false; }
    }
    protected override void ExitThreadCore()
    {
        closed = true; tick.Stop(); tick.Dispose(); icon.Visible = false;
        icon.Dispose(); menu.Dispose(); if (current != null) current.Dispose();
        base.ExitThreadCore();
    }
}

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        if (args.Length != 0)
        {
            if (args.Length > 2 || Array.IndexOf(new[] { "--percent", "--power", "--status", "--info", "--diagnostics" }, args[0]) < 0) return 2;
            bool? razer = null;
            if (args.Length == 2)
            {
                if (args[1] != "--razer" && args[1] != "--pulsar") return 2;
                razer = args[1] == "--razer";
            }
            try
            {
                if (args[0] == "--diagnostics")
                {
                    var report = Hid.Diagnostics(Hid.Scan(razer));
                    if (Console.OpenStandardOutput() == Stream.Null)
                        MessageBox.Show(report, "PeripheralBattery diagnostics");
                    else
                        Console.WriteLine(report);
                    return 0;
                }
                var readings = MonitorData.Get(false, razer, args[0] != "--info");
                var r = readings[0];
                switch (args[0])
                {
                    case "--percent": Console.WriteLine(r.Percent); break;
                    case "--power": Console.WriteLine(r.Power ? 1 : 0); break;
                    case "--status": Console.WriteLine(r.Power ? "external_power" : "battery"); break;
                    default: foreach (var item in readings) Console.WriteLine(item); break;
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (args[0] == "--status") { Console.WriteLine("unavailable"); return 0; }
                Console.Error.WriteLine(args[0] == "--diagnostics" ? "HID scan failed." : ex.GetBaseException().Message);
                return 1;
            }
        }
        bool first;
        using (var instance = new Mutex(true, @"Local\PeripheralBattery.Tray.v1", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var cache = MonitorData.Open())
            using (var tray = new Tray()) Application.Run(tray);
        }
        return 0;
    }
}
