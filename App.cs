using System;
using System.IO;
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
[assembly: AssemblyVersion("0.1.0.0")]

internal sealed class Reading
{
    internal int Percent, Millivolts;
    internal bool Power;
    internal string Connection;
    public override string ToString()
    {
        return Percent + "% | " + Millivolts + " mV | " +
            (Power ? "External power" : "On battery") + " | " + Connection;
    }
}

// The tray keeps the shared memory alive. There is no file on disk.
internal static class MonitorData
{
    // Keep hardware-specific requests out of the tray and command-line code.
    static Reading ReadMouse()
    {
        return Pulsar.Query();
    }

    internal static MemoryMappedFile Open()
    {
        return MemoryMappedFile.CreateOrOpen(@"Local\PeripheralBattery.Battery.v1", 64);
    }
    internal static Reading Get(bool force)
    {
        using (var gate = new Mutex(false, @"Local\PeripheralBattery.Read.v1"))
        {
            try
            {
                if (!gate.WaitOne(2300)) throw new IOException("Another battery check is in progress");
            }
            catch (AbandonedMutexException) { }
            try
            {
                using (var shared = Open())
                using (var m = shared.CreateViewAccessor())
                {
                    long age = DateTime.UtcNow.Ticks - m.ReadInt64(0);
                    if (!force && age >= 0 && age < TimeSpan.FromSeconds(60).Ticks)
                    {
                        return new Reading { Percent = m.ReadInt32(8), Millivolts = m.ReadInt32(12), Power = m.ReadBoolean(16), Connection = m.ReadBoolean(17) ? "USB" : "Wireless" };
                    }
                    m.Write(0, 0L);
                    var r = ReadMouse();
                    m.Write(8, r.Percent); m.Write(12, r.Millivolts);
                    m.Write(16, r.Power); m.Write(17, r.Connection == "USB");
                    m.Write(0, DateTime.UtcNow.Ticks);
                    return r;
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
    readonly ToolStripItem state, detail;
    bool running, closed, low;
    Icon current;
    string last;
    internal Tray()
    {
        menu.Items.Add("PeripheralBattery  ·  Mouse").Enabled = false;
        state = menu.Items.Add("Checking battery…");
        detail = menu.Items.Add("Looking for a mouse…");
        state.Enabled = detail.Enabled = false;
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
    async void Refresh(bool force)
    {
        if (running || closed) return;
        running = true;
        try
        {
            var r = await Task.Run(() => MonitorData.Get(force));
            if (closed) return;
            last = r.Percent + "% at " + DateTime.Now.ToString("HH:mm");
            state.Text = r.Percent + "%  ·  " + (r.Power ? "External power" : "On battery");
            detail.Text = r.Connection + "  ·  " + r.Millivolts + " mV  ·  " + DateTime.Now.ToString("HH:mm");
            icon.Text = "PeripheralBattery | " + state.Text;
            SetIcon(r.Percent.ToString(), r.Power ? Color.FromArgb(0, 92, 160) :
                r.Percent <= 15 ? Color.Firebrick : r.Percent <= 30 ? Color.FromArgb(162, 81, 0) : Color.FromArgb(0, 104, 86));
            if (r.Power || r.Percent > 20) low = false;
            if (!low && !r.Power && r.Percent <= 15)
            {
                low = true;
                icon.ShowBalloonTip(7000, "PeripheralBattery", r.Percent + "% remaining. Please charge your mouse.", ToolTipIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            if (closed) return;
            string msg = ex.GetBaseException().Message;
            state.Text = msg.Length > 54 ? msg.Substring(0, 51) + "…" : msg;
            detail.Text = last == null ? "Move the mouse and click Refresh now" : "Last reading " + last;
            SetIcon("?", Color.SlateGray);
            icon.Text = "PeripheralBattery | Unavailable" + (last == null ? "" : " | Last reading " + last);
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
            if (args.Length != 1 || Array.IndexOf(new[] { "--percent", "--power", "--status", "--info" }, args[0]) < 0) return 2;
            try
            {
                var r = MonitorData.Get(false);
                switch (args[0])
                {
                    case "--percent": Console.WriteLine(r.Percent); break;
                    case "--power": Console.WriteLine(r.Power ? 1 : 0); break;
                    case "--status": Console.WriteLine(r.Power ? "external_power" : "battery"); break;
                    default: Console.WriteLine(r); break;
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (args[0] == "--status") { Console.WriteLine("unavailable"); return 0; }
                Console.Error.WriteLine(ex.GetBaseException().Message); return 1;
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
