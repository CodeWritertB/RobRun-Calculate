using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Owns the application lifetime, navigation, and Windows tray integration.
partial class RobRunDesk : Form
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobRunDesk");
    static readonly string State = Path.Combine(Folder, "state.txt");
    readonly string[] names = { "Налог с локации", "Ферма 1", "Ферма 2", "Ферма 3", "Налог с бизнеса" };
    readonly int[] minutes = {60,30,30,30,180};
    readonly decimal[] storedMinutes = new decimal[5];
    readonly long[] deadlines = new long[5];
    readonly bool[] notified = new bool[5];
    readonly List<int> spins = new List<int>();
    readonly Label[] countdown = new Label[5];

    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer();
    Label stats;
    bool exiting;
    bool loading = true;

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--self-test"))
        {
            int matches;
            var forecast = Forecast(new[] {1,36,1,36,1},out matches);
            if (matches < 1 || forecast[36] <= forecast[1] || Math.Abs(forecast.Sum()-1) > 0.000001 ||
                Grow(50, false) != 2400 || Grow(50, true) != 1800 || Grow(0, false) != 3600 || CountRed() != 18 ||
                !HarvestRevenue(new[] {1,1,1}, true).SequenceEqual(new[] {36000m,108000m,67500m}) ||
                !HarvestRevenue(new[] {1,0,0}, false).SequenceEqual(new[] {8000m,16000m,12000m}))
                Environment.ExitCode = 1;
            return;
        }
        using (var mutex = new Mutex(false, "Local\\RobRunDesk"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) { MessageBox.Show("Приложение уже открыто. Найди его значок рядом с часами."); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new RobRunDesk());
            mutex.ReleaseMutex();
        }
    }
    RobRunDesk()
    {
        Text = "ROB RUN • Таймеры и рулетка";
        ClientSize = new Size(1230, 828);
        BackColor = Ink; Opacity = 1;
        MinimumSize = new Size(860, 545);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI Variable Text", 10);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        LoadState(); LoadExtra(); LoadWallet();
        LoadRoulettePreferences();
        while (forecastChecks.Count < spins.Count) forecastChecks.Add("");
        RestoreWindowPlacement();
        lastMaximized = WindowState == FormWindowState.Maximized;
        SizeChanged += (s,e) => { if (WindowState != FormWindowState.Minimized) lastMaximized = WindowState == FormWindowState.Maximized; };
        var tabs = new ContentTabs { Bounds = new Rectangle(0,50,ClientSize.Width,Math.Max(0,ClientSize.Height-50)),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(tabs);
        var nav = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Ink };
        Controls.Add(nav);
        var dashboard = BoardButton("Фермы и налоги", Slate, 16,9,155,33);
        var roulette = BoardButton("Рулетка", Slate, 180,9,106,33);
        nav.Controls.Add(dashboard); nav.Controls.Add(roulette);
        dashboard.Click += (s,e) => tabs.SelectedIndex = 0;
        roulette.Click += (s,e) => tabs.SelectedIndex = 1;
        EventHandler updateNav = (s,e) => {
            dashboard.FlatAppearance.BorderColor = tabs.SelectedIndex == 0 ? Violet : Slate;
            roulette.FlatAppearance.BorderColor = tabs.SelectedIndex == 1 ? Violet : Slate;
            dashboard.Invalidate(); roulette.Invalidate();
        };
        tabs.SelectedIndexChanged += updateNav;
        tabs.SelectedIndexChanged += (s,e) => AnimatePage(tabs);
        nav.BringToFront();
        Shown += (s,e) => {
            updateNav(null,EventArgs.Empty);
            int dark = 1, round = 2;
            DwmSetWindowAttribute(Handle,20,ref dark,4);
            DwmSetWindowAttribute(Handle,33,ref round,4);
            int caption = 0x201c1a, edge = unchecked((int)0xfffffffe);
            DwmSetWindowAttribute(Handle,35,ref caption,4);
            DwmSetWindowAttribute(Handle,34,ref edge,4);
        };
        BuildTimers(tabs);
        BuildRoulette(tabs);
        tray.Icon = Icon;
        tray.Text = "ROB RUN";
        tray.Visible = true;
        tray.DoubleClick += (s,e) => Restore();
        tray.BalloonTipClicked += (s,e) => Restore();
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Открыть", null, (s,e) => Restore());
        tray.ContextMenuStrip.Items.Add("Выход", null, (s,e) => { exiting = true; Close(); });
        FormClosing += (s,e) => {
            SaveWindowPlacement();
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
        FormClosed += (s,e) => { clock.Dispose(); rouletteTips.Dispose(); tray.ContextMenuStrip.Dispose(); tray.Dispose(); dashboardTips.Dispose(); };
        loading = false;
        if (replayNeedsSave) Save();
        clock.Interval = 250;
        clock.Tick += (s,e) => RefreshTimers();
        Shown += (s,e) => { RefreshTimers(); clock.Start(); };
    }
    string WindowFile { get { return Path.Combine(Folder,"window.txt"); } }

    void RestoreWindowPlacement()
    {
        try
        {
            if (!File.Exists(WindowFile)) return;
            var fields = File.ReadAllText(WindowFile).Split('|');
            int x,y,width,height;
            if (fields.Length != 6 || !int.TryParse(fields[0],out x) || !int.TryParse(fields[1],out y) ||
                !int.TryParse(fields[2],out width) || !int.TryParse(fields[3],out height) || width < 1 || height < 1) return;
            var bounds = new Rectangle(x,y,width,height);
            var screen = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == fields[4]) ?? Screen.FromRectangle(bounds);
            var work = screen.WorkingArea;
            width = Math.Min(Math.Max(MinimumSize.Width,width),work.Width);
            height = Math.Min(Math.Max(MinimumSize.Height,height),work.Height);
            x = Math.Max(work.Left,Math.Min(x,work.Right-width));
            y = Math.Max(work.Top,Math.Min(y,work.Bottom-height));
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(x,y,width,height);
            if (fields[5] == "1") WindowState = FormWindowState.Maximized;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void SaveWindowPlacement()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (bounds.Width < 1 || bounds.Height < 1) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var screen = Screen.FromHandle(Handle);
            string value = string.Join("|",bounds.X,bounds.Y,bounds.Width,bounds.Height,screen.DeviceName,
                (WindowState == FormWindowState.Maximized || WindowState == FormWindowState.Minimized && lastMaximized) ? "1" : "0");
            File.WriteAllText(WindowFile,value);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }


    bool lastMaximized;
    void Restore()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = lastMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
    }
}
