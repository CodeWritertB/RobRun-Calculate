using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

class RobRunDesk : Form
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

    static int Grow(decimal bonus, bool reduction)
    {
        return (int)Math.Ceiling(reduction ? 3600 * (1 - bonus / 100) : 3600 / (1 + bonus / 100));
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

    static FlowLayoutPanel Row()
    {
        return new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 3, 0, 3) };
    }

    static FlowLayoutPanel Body(TabControl tabs, string title)
    {
        var page = new TabPage(title) { BackColor = Color.FromArgb(242,246,250) };
        tabs.TabPages.Add(page);
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18) };
        page.Controls.Add(body);
        return body;
    }

    static Label Caption(string value, int width = 0)
    {
        return new Label { Text = value, AutoSize = width == 0, Width = width, Height = 31, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(3, 6, 3, 3) };
    }

    static Button Action(string title, Action run)
    {
        var button = new Button { Text = title, AutoSize = true, Height = 33, Padding = new Padding(6,0,6,0) };
        button.Click += (s,e) => run();
        return button;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    class ContentTabs : TabControl
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x1328 && !DesignMode) { message.Result = (IntPtr)1; return; }
            base.WndProc(ref message);
        }
    }

    static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
        path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
        path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
        path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }

    static void PaintSurface(Control surface, PaintEventArgs e, Action<Control,PaintEventArgs> paint)
    {
        if (surface.Parent == null) { e.Graphics.Clear(Ink); return; }
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-surface.Left,-surface.Top);
        paint(surface.Parent,new PaintEventArgs(e.Graphics,surface.Bounds));
        e.Graphics.Restore(state);
    }

    class FluentButton : Button
    {
        bool hovering;
        int glow;
        System.Windows.Forms.Timer motion;
        public int Glyph { get; set; }
        public bool IsSwitch { get; set; }
        public bool SwitchedOn { get; set; }
        public bool ShowChevron { get; set; }
        public Color Outline { get; set; }
        public Color ResultDot { get; set; }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        public Color Accent { get; set; }
        public FluentButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
            motion = new System.Windows.Forms.Timer { Interval = 16 };
            motion.Tick += (s,e) => {
                glow = Math.Max(0, Math.Min(6, glow + (hovering ? 1 : -1)));
                Invalidate();
                if (glow == 0 || glow == 6) motion.Stop();
            };
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering=true; motion.Start(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering=false; motion.Start(); }
        protected override void Dispose(bool disposing) { if (disposing) motion.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            // ButtonBase skips background painting in some states. Paint the full surface in this frame.
            PaintSurface(this,e,InvokePaintBackground);
            if (Width < 12 || Height < 12) return;
            e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool selected = FlatAppearance.BorderColor == Gold || FlatAppearance.BorderColor == Violet;
            Color baseFill = selected && BackColor == Slate ? Color.FromArgb(71,58,100) : BackColor;
            using (var shape = Rounded(new Rectangle(2,2,Width-4,Height-4),6))
            using (var fill = new SolidBrush(Color.FromArgb(Math.Min(255,baseFill.R+glow*2), Math.Min(255,baseFill.G+glow*2), Math.Min(255,baseFill.B+glow*2))))
                e.Graphics.FillPath(fill,shape);
            if (!Outline.IsEmpty)
                using (var outline = new Pen(Outline))
                using (var edge = Rounded(new Rectangle(2,2,Width-4,Height-4),6)) e.Graphics.DrawPath(outline,edge);
            if (!ResultDot.IsEmpty)
                using (var dot = new SolidBrush(ResultDot)) e.Graphics.FillEllipse(dot,Width-11,4,7,7);
            if (selected && !IsSwitch)
                using (var marker = new SolidBrush(FlatAppearance.BorderColor))
                    e.Graphics.FillEllipse(marker,Width-9,5,4,4);
            if (Focused && ShowFocusCues)
                using (var focus = new Pen(Muted)) e.Graphics.DrawLine(focus,8,Height-4,Width-9,Height-4);
            if (IsSwitch)
            {
                using (var track = Rounded(new Rectangle(8,Height/2-7,29,14),7))
                using (var tint = new SolidBrush(SwitchedOn ? Color.FromArgb(55,125,94) : Color.FromArgb(69,73,90)))
                using (var thumb = new SolidBrush(SwitchedOn ? Mint : Color.Gainsboro))
                {
                    e.Graphics.FillPath(tint,track);
                    e.Graphics.FillEllipse(thumb,SwitchedOn ? 24 : 10,Height/2-5,10,10);
                }
                TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(45,0,Width-49,Height),ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            else if (Glyph > 0) DrawGlyph(e.Graphics,Glyph,Accent,Width/2-10,Height/2-10);
            else
            {
                var bounds = ShowChevron ? new Rectangle(8,0,Width-31,Height) : ClientRectangle;
                TextRenderer.DrawText(e.Graphics,Text,Font,bounds,ForeColor,
                    (ShowChevron ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (ShowChevron)
                    using (var chevron = new Pen(Muted,1.4f))
                        e.Graphics.DrawLines(chevron,new[] {new Point(Width-17,Height/2-2),new Point(Width-13,Height/2+2),new Point(Width-9,Height/2-2)});
            }
        }
    }

    static void DrawGlyph(Graphics g, int glyph, Color color, int x, int y)
    {
        var state = g.Save();
        g.TranslateTransform(x,y);
        using (var fill = new SolidBrush(color))
        using (var stroke = new Pen(color,1.5f))
        {
            stroke.StartCap = stroke.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            if (glyph == 1)
            {
                g.FillPolygon(fill,new[] {new Point(5,13),new Point(15,13),new Point(13,20),new Point(7,20)});
                g.DrawLine(stroke,10,14,10,3);
                g.FillEllipse(fill,7,0,6,7);
                g.FillEllipse(fill,2,4,7,5); g.FillEllipse(fill,11,4,7,5);
                g.FillEllipse(fill,4,8,6,4); g.FillEllipse(fill,10,8,6,4);
            }
            else if (glyph == 2)
            {
                g.DrawEllipse(stroke,3,1,14,14);
                g.FillEllipse(fill,8,5,4,6); g.FillEllipse(fill,10,8,5,4); g.FillEllipse(fill,5,8,5,4);
                g.DrawLine(stroke,10,15,10,19); g.DrawLine(stroke,5,19,15,19);
            }
            else if (glyph == 3)
            {
                g.DrawLine(stroke,3,6,3,3); g.DrawLine(stroke,3,3,11,3);
                g.DrawRectangle(stroke,4,7,12,8); g.DrawEllipse(stroke,1,8,6,6);
                g.DrawLine(stroke,16,10,19,10); g.DrawLine(stroke,6,18,16,18);
                g.DrawLine(stroke,10,9,10,13); g.DrawLine(stroke,13,9,13,13);
            }
            else
            {
                g.DrawRectangle(stroke,2,4,16,12);
                g.DrawLine(stroke,5,2,15,2);
                for (int line = 5; line <= 15; line += 3) g.DrawLine(stroke,line,7,line,13);
                g.DrawLine(stroke,5,18,3,20); g.DrawLine(stroke,15,18,17,20);
            }
        }
        g.Restore(state);
    }


    static readonly Color Ink = Color.FromArgb(21,22,28);
    static readonly Color Muted = Color.FromArgb(168,175,194);
    static readonly Color Violet = Color.FromArgb(151,112,235);
    static readonly Color Mint = Color.FromArgb(103,206,157);
    static readonly Color Gold = Color.FromArgb(232,190,103);
    static readonly Color Slate = Color.FromArgb(43,45,54);
    static readonly int[] PackagePrices = {4000,6000,8000};
    readonly int[,,] plants = new int[2,6,6];
    readonly int[,] modules = new int[2,6];
    readonly bool[] farmBonus = {true,true};
    
    readonly int[] brush = {1,1};
    readonly decimal[] businessRates = new decimal[5];
    readonly string[] businessNames = new string[5];
    readonly ToolTip dashboardTips = new ToolTip();

    static decimal[] HarvestRevenue(int[] bushes, bool bonus)
    {
        int value = bushes.Select((count, i) => count * PackagePrices[i]).Sum();
        return new[] {2m * value, (bonus ? 6m : 4m) * value, (bonus ? 3.75m : 3m) * value};
    }

    class GlassPanel : Panel
    {
        public GlassPanel() { DoubleBuffered = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width < 24 || Height < 24) return;
            PaintSurface(this,e,InvokePaintBackground);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var shape = Rounded(new Rectangle(0,0,Width-1,Height-1),12))
            using (var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,
                Width < 200 ? Color.FromArgb(49,45,61) : Color.FromArgb(37,36,47),
                Color.FromArgb(27,29,39), 65f))
                e.Graphics.FillPath(gradient,shape);
        }
    }

    void FitPage(TabPage page, Control content, Size design, double maximumScale)
    {
        var items = new List<Tuple<Control,Rectangle,Font>>();
        Action<Control> capture = null;
        capture = parent => {
            foreach (Control child in parent.Controls)
            {
                items.Add(Tuple.Create(child,child.Bounds,child.Font));
                capture(child);
            }
        };
        capture(content);
        var scaledFonts = new Dictionary<Control,Font>();
        bool resizing = false;
        Action resize = () => {
            if (resizing || content.IsDisposed || page.ClientSize.Width < 1) return;
            resizing = true;
            page.SuspendLayout();
            content.SuspendLayout();
            try
            {
                int width = Math.Max(1,Math.Min(page.ClientSize.Width-32,(int)(design.Width*maximumScale)));
                int height = Math.Max(1,Math.Min(page.ClientSize.Height-20,(int)(design.Height*maximumScale)));
                double horizontal = width/(double)design.Width;
                double vertical = height/(double)design.Height;
                double fontScale = Math.Min(horizontal,vertical);
                content.Bounds = new Rectangle(Math.Max(0,(page.ClientSize.Width-width)/2),10,width,height);
                foreach (var item in items)
                {
                    var child = item.Item1;
                    var bounds = item.Item2;
                    child.Bounds = Rectangle.FromLTRB((int)Math.Round(bounds.Left*horizontal),(int)Math.Round(bounds.Top*vertical),
                        (int)Math.Round(bounds.Right*horizontal),(int)Math.Round(bounds.Bottom*vertical));
                    float size = (float)Math.Round(item.Item3.Size * fontScale * 2)/2;
                    if (Math.Abs(child.Font.Size-size) < 0.1) continue;
                    Font prior;
                    scaledFonts.TryGetValue(child,out prior);
                    var font = new Font(item.Item3.FontFamily,size,item.Item3.Style);
                    scaledFonts[child]=font;
                    child.Font=font;
                    if (prior != null) prior.Dispose();
                }
            }
            finally
            {
                content.ResumeLayout();
                page.ResumeLayout();
                resizing=false;
            }
        };
        page.ClientSizeChanged += (s,e) => resize();
        page.VisibleChanged += (s,e) => { if (page.Visible) resize(); };
        page.Disposed += (s,e) => { foreach (var font in scaledFonts.Values) font.Dispose(); };
        resize();
    }

    readonly decimal[,] farmTotals = new decimal[2,4];
    MotionLabel combined;
    void UpdateCombined()
    {
        if (combined == null) return;
        combined.Text = string.Format("Диапазон {0:N0}–{1:N0} $    ·    Среднее {2:N0} $ за сбор    ·    {3:N0} $/ч",
            farmTotals[0,0]+farmTotals[1,0],farmTotals[0,1]+farmTotals[1,1],
            farmTotals[0,2]+farmTotals[1,2],farmTotals[0,3]+farmTotals[1,3]);
    }


    void BuildTimers(TabControl tabs)
    {
        var page = new TabPage("Фермы и налоги") { BackColor = Ink };
        tabs.TabPages.Add(page);
        var content = new Panel { BackColor = Ink };
        page.Controls.Add(content);
        content.Controls.Add(DashLabel("Урожай и сбор налогов", 0, 0, 460, 28, 12, Muted));
        var sound = BoardButton("Звук уведомлений",Slate,957,0,225,32);
        sound.Click += (s,e) => ChooseSound();
        content.Controls.Add(sound);
        for (int farm = 0; farm < 2; farm++)
        {
            var card = new GlassPanel { Bounds = new Rectangle(452 * farm, 40, 440, 626) };
            content.Controls.Add(card);
            BuildFarmCard(card, farm);
        }
        var tax = new GlassPanel { Bounds = new Rectangle(904,40,282,626) };
        content.Controls.Add(tax);
        BuildTaxCard(tax);

        var totals = new GlassPanel { Bounds = new Rectangle(0,680,1186,70) };
        totals.Controls.Add(DashLabel("Обе фермы · один сбор с каждой",14,5,700,25,11,Muted));
        combined = new MotionLabel { Bounds = new Rectangle(14,32,1158,30), ForeColor = Gold,
            BackColor = Color.Transparent, Font = new Font(Font.FontFamily,12,FontStyle.Bold) };
        totals.Controls.Add(combined);
        content.Controls.Add(totals);
        UpdateCombined();
        FitPage(page,content,new Size(1186,750),1.65);
    }

    Label DashLabel(string title, int x, int y, int width, int height, int size, Color color)
    {
        var label = BoardLabel(title,x,y,width,height);
        label.Font = new Font(Font.FontFamily,size,size >= 12 ? FontStyle.Bold : FontStyle.Regular);
        label.ForeColor = color;
        label.BackColor = Color.Transparent;
        return label;
    }

    void StartCountdown(int id, decimal duration)
    {
        if (deadlines[id] > DateTime.UtcNow.Ticks &&
            MessageBox.Show(this, "Запустить отсчёт заново?", names[id], MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        deadlines[id] = DateTime.UtcNow.AddSeconds((double)duration * 60).Ticks;
        notified[id] = false;
        Save();
        RefreshTimers();
    }

    class DarkMenu : ContextMenuStrip
    {
        public DarkMenu()
        {
            BackColor = Slate;
            ForeColor = Color.Gainsboro;
            ShowImageMargin = false;
            Padding = new Padding(6);
            Renderer = new MenuRenderer();
        }
        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            using (var shape = Rounded(ClientRectangle,9))
            {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
        }
    }

    class MenuRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Slate); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || e.Item.Width < 12 || e.Item.Height < 12) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var shape = Rounded(new Rectangle(2,1,e.Item.Width-4,e.Item.Height-2),5))
            using (var fill = new SolidBrush(Color.FromArgb(74,58,101))) e.Graphics.FillPath(fill,shape);
        }
    }

    class MotionLabel : Label
    {
        readonly System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer { Interval = 16 };
        int frame = 10;
        string previous = "";
        string displayed = "";
        public bool AnimateDigits { get; set; }
        public MotionLabel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            pulse.Tick += (s,e) => { frame++; Invalidate(); if (frame >= 10) pulse.Stop(); };
        }
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            previous = displayed;
            displayed = Text;
            frame = !AnimateDigits || (IsClock(previous) && IsClock(displayed)) ? 0 : 10;
            if (frame == 0 && IsHandleCreated) pulse.Start();
            else pulse.Stop();
        }
        static bool IsClock(string value)
        {
            return value.Length >= 8 && value[value.Length-3] == ':' && value[value.Length-6] == ':';
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (AnimateDigits)
            {
                if (!IsClock(Text))
                {
                    TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    return;
                }
                var flags = TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
                int digitWidth = TextRenderer.MeasureText(e.Graphics,"0",Font,Size.Empty,TextFormatFlags.NoPadding).Width + 2;
                int colonWidth = Math.Max(5,digitWidth/2);
                for (int i = 0, x = 0; i < Text.Length; i++)
                {
                    int width = Text[i] == ':' ? colonWidth : digitWidth;
                    int fromRight = Text.Length-i;
                    bool changed = frame < 10 && previous.Length >= fromRight && previous[previous.Length-fromRight] != Text[i];
                    int offset = changed ? Math.Max(0,4-frame/2) : 0;
                    TextRenderer.DrawText(e.Graphics,Text[i].ToString(),Font,new Rectangle(x,offset,width,Height),ForeColor,flags);
                    x += width;
                }
                return;
            }
            int lift = Math.Max(0, 4 - frame / 2);
            var color = Color.FromArgb(ForeColor.R * (65 + Math.Min(frame,10)*3)/100,
                ForeColor.G * (65 + Math.Min(frame,10)*3)/100, ForeColor.B * (65 + Math.Min(frame,10)*3)/100);
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(0,lift,Width,Height),color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
        protected override void Dispose(bool disposing) { if (disposing) pulse.Dispose(); base.Dispose(disposing); }
    }

    void AnimatePage(TabControl tabs)
    {
        var page = tabs.SelectedTab;
        if (page == null) return;
        var banner = new Panel { Dock = DockStyle.Top, Height = 2, BackColor = Violet };
        page.Controls.Add(banner); banner.BringToFront();
        var motion = new System.Windows.Forms.Timer { Interval = 16 };
        int frame = 0;
        motion.Tick += (s,e) => {
            frame++;
            banner.BackColor = Color.FromArgb(151-(frame*10),112-(frame*7),235-(frame*16));
            if (frame >= 12 || page.IsDisposed) { motion.Dispose(); banner.Dispose(); }
        };
        motion.Start();
    }

    void StartFromProgress(int id, Func<decimal> duration, string[] tableLabels, Func<int,decimal> tableDuration)
    {
        using (var prompt = new Form { Text = "Остаток роста", StartPosition = FormStartPosition.CenterParent,
            BackColor = Ink, ClientSize = new Size(365,214), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, Font = Font })
        {
            int selected = -1;
            var table = BoardButton("Все столы",Slate,14,14,225,32);
            using (var menu = new DarkMenu())
            {
                menu.Items.Add("Все столы",null,(s,e) => { selected = -1; table.Text = "Все столы"; });
                for (int i = 0; i < tableLabels.Length; i++)
                {
                    int index = i;
                    menu.Items.Add(tableLabels[i],null,(s,e) => { selected = index; table.Text = tableLabels[index]; });
                }
                table.Click += (s,e) => menu.Show(table,new Point(0,table.Height));
                var progress = new TextBox { Bounds = new Rectangle(14,62,90,25), BackColor = Slate, ForeColor = Color.White, Text = "0" };
                var result = DashLabel("",14,97,337,32,12,Mint);
                var start = BoardButton("Запустить остаток",Slate,14,144,184,34);
                EventHandler update = (s,e) => {
                    decimal percent;
                    bool valid = decimal.TryParse(progress.Text.Replace(',','.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture,out percent) && percent >= 0 && percent <= 100;
                    int seconds = valid ? (int)Math.Ceiling((selected < 0 ? duration() : tableDuration(selected))*60*(100-percent)/100) : 0;
                    start.Enabled = valid && seconds > 0;
                    result.Text = valid ? seconds == 0 ? "Урожай готов" : "До сбора  " + TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss") :
                        "Введи процент от 0 до 100.";
                };
                menu.Closed += (s,e) => update(null,EventArgs.Empty);
                progress.TextChanged += update;
                start.Click += (s,e) => {
                    decimal percent = decimal.Parse(progress.Text.Replace(',','.'), System.Globalization.CultureInfo.InvariantCulture);
                    StartCountdown(id,(selected < 0 ? duration() : tableDuration(selected))*(100-percent)/100);
                    prompt.Close();
                };
                prompt.Controls.Add(table);
                prompt.Controls.Add(progress);
                prompt.Controls.Add(DashLabel("% текущего роста",114,60,205,27,10,Muted));
                prompt.Controls.Add(result); prompt.Controls.Add(start);
                update(null,EventArgs.Empty);
                prompt.ShowDialog(this);
            }
        }
    }


    void AddCountdown(Panel card, int id, int y, Func<decimal> duration)
    {
        countdown[id] = new MotionLabel { Bounds = new Rectangle(13,y,255,34), Font = new Font(Font.FontFamily,17,FontStyle.Bold),
            ForeColor = Mint, BackColor = Color.Transparent, AnimateDigits = true };
        card.Controls.Add(countdown[id]);
        var start = BoardButton("Запустить", Slate, 13,y+37,111,30);
        start.Click += (s,e) => StartCountdown(id,duration());
        var reset = BoardButton("Сброс", Slate, 132,y+37,75,30);
        reset.Click += (s,e) => { deadlines[id]=0; notified[id]=false; Save(); RefreshTimers(); };
        card.Controls.Add(start);
        card.Controls.Add(reset);
    }

    void BuildFarmCard(Panel card, int farm)
    {
        int id = farm + 1;
        card.Controls.Add(DashLabel(names[id], 13,8,252,31,16,Violet));
        var palette = new Button[4];
        string[] labels = {"Пусто","Зел.","Фиол.","Зол."};
        string[] fullNames = {"Пустой слот","Зелёный куст","Фиолетовый куст","Золотой куст"};
        Color[] colors = {Slate,Color.FromArgb(37,111,79),Color.FromArgb(103,66,156),Color.FromArgb(123,91,36)};
        var summary = new MotionLabel { Bounds = new Rectangle(13,450,400,72), Font = Font, ForeColor = Gold, BackColor = Color.Transparent };
        var slots = new Button[6,6];
        var times = new Button[6];
        var styles = new List<Action>();
        Func<int,int> seconds = table => {
            int mask = modules[farm,table];
            return Grow(((mask & 1) != 0 ? 12 : 0) + ((mask & 2) != 0 ? 14 : 0) + ((mask & 4) != 0 ? 24 : 0), true);
        };
        Func<int,bool> occupied = table => Enumerable.Range(0,6).Any(slot => plants[farm,table,slot] != 0);
        Func<decimal> duration = () => Enumerable.Range(0,6).Where(occupied).Select(table => seconds(table)/60m)
            .DefaultIfEmpty(minutes[id]).Max();
        Action refresh = () => {
            int[] counts = new int[3];
            for (int i = 0; i < palette.Length; i++)
                palette[i].FlatAppearance.BorderColor = brush[farm] == i ? Gold : Slate;
            decimal hourly = 0;
            for (int table = 0; table < 6; table++)
            {
                int[] tableCounts = new int[3];
                if (benchDue[farm,table] == 0) times[table].Text = TimeSpan.FromSeconds(seconds(table)).ToString(seconds(table)>=3600 ? @"h\:mm\:ss" : @"mm\:ss");
                for (int slot = 0; slot < 6; slot++)
                {
                    int plant = plants[farm,table,slot];
                    slots[table,slot].BackColor = colors[plant];
                    var tile = (FluentButton)slots[table,slot];
                    tile.Glyph = plant == 0 ? 0 : 1;
                    tile.Accent = new[] {Muted,Mint,Violet,Gold}[plant];
                    tile.Text = plant == 0 ? "+" : "";
                    tile.Invalidate();
                    dashboardTips.SetToolTip(slots[table,slot], fullNames[plant]);
                    if (plant != 0) { counts[plant-1]++; tableCounts[plant-1]++; }
                }
                hourly += HarvestRevenue(tableCounts,farmBonus[farm])[2]*3600/seconds(table);
            }
            var revenue = HarvestRevenue(counts,farmBonus[farm]);
            for (int i = 0; i < revenue.Length; i++) farmTotals[farm,i]=revenue[i];
            farmTotals[farm,3]=hourly;
            UpdateCombined();
            summary.Text = string.Format("{0}/36 кустов   ·   {1:N0}–{2:N0} $ за сбор\nВ среднем {3:N0} $ за сбор   ·   {4:N0} $/ч",counts.Sum(),revenue[0],revenue[1],revenue[2],hourly);
        };
        for (int i = 0; i < 4; i++)
        {
            int choice = i;
            palette[i] = BoardButton(labels[i],colors[i],13+i*64,46,61,28);
            palette[i].Click += (s,e) => { brush[farm]=choice; refresh(); };
            card.Controls.Add(palette[i]);
        }
        card.Controls.Add(DashLabel("Выбери цвет и нажми ячейку",13,77,253,23,9,Muted));
        for (int table = 0; table < 6; table++)
        {
            int t = table;
            int x = 12 + table % 3 * 140;
            int y = 108 + table / 3 * 143;
            var bench = new GlassPanel { Bounds = new Rectangle(x,y,134,131) };
            card.Controls.Add(bench);
            bench.Controls.Add(DashLabel("Стол " + (table+1),8,5,62,23,10,Color.Gainsboro));
            times[table] = BoardButton("",Slate,68,4,62,24);
            times[table].Font = new Font(Font.FontFamily,8);
            benchClock[farm,table] = times[table];
            dashboardTips.SetToolTip(times[table],"Запустить или перезапустить таймер этого стола");
            times[table].Click += (s,e) => {
                if (benchDue[farm,t] > DateTime.UtcNow.Ticks && MessageBox.Show(this,"Перезапустить таймер стола?","Ферма",MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
                benchDue[farm,t]=DateTime.UtcNow.AddSeconds(seconds(t)).Ticks;
                Save(); RefreshTimers();
            };
            bench.Controls.Add(times[table]);
            string[] upgrades = {"Вентилятор +12%","Насос +14%","УФ-лампа +24%"};
            for (int module = 0; module < 3; module++)
            {
                int bit = 1 << module;
                var toggle = BoardButton(new[] {"I","II","III"}[module],(modules[farm,t] & bit) != 0 ? colors[2] : Slate,8+module*40,96,36,26);
                var icon = (FluentButton)toggle;
                icon.Glyph = module + 2;
                icon.Text = "";
                icon.AccessibleName = upgrades[module];
                Color tier = new[] {Mint,Violet,Gold}[module];
                Action style = () => {
                    bool installed = (modules[farm,t] & bit) != 0;
                    icon.Accent = installed ? tier : Color.FromArgb(126,130,148);
                    icon.FlatAppearance.BorderColor = installed ? tier : Slate;
                    icon.BackColor = installed ? colors[(int)Math.Log(bit,2)+1] : Slate;
                    icon.Invalidate();
                };
                styles.Add(style);
                style();
                dashboardTips.SetToolTip(toggle,upgrades[module]);
                toggle.Click += (s,e) => {
                    modules[farm,t] ^= bit;
                    style();
                    refresh(); Save();
                };
                bench.Controls.Add(toggle);
            }
            for (int slot = 0; slot < 6; slot++)
            {
                int index = slot;
                var cell = BoardButton("",Slate,8+(slot%3)*40,31+(slot/3)*31,36,27);
                cell.Click += (s,e) => {
                    plants[farm,t,index] = plants[farm,t,index] == brush[farm] ? 0 : brush[farm];
                    refresh(); Save();
                };
                slots[table,slot] = cell;
                bench.Controls.Add(cell);
            }
        }
        var wipe=BoardButton("Очистить ферму",Slate,274,46,153,28);
        wipe.Click+=(s,e)=>{
            if(MessageBox.Show(this,"Удалить кусты, улучшения и таймеры этой фермы?","Очистка фермы",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            for(int t=0;t<6;t++){modules[farm,t]=0;benchDue[farm,t]=0;for(int slot=0;slot<6;slot++)plants[farm,t,slot]=0;}
            deadlines[id]=0;notified[id]=false;
            foreach(var style in styles)style();
            refresh(); Save(); RefreshTimers();
        };
        card.Controls.Add(wipe);
        var bonus = (FluentButton)BoardButton("Район III · бонус сбора 50%",Slate,13,403,260,26);
        bonus.IsSwitch = true;
        bonus.SwitchedOn = farmBonus[farm];
        bonus.AccessibleRole = AccessibleRole.CheckButton;
        card.Controls.Add(DashLabel("Все три улучшения · 30 мин",13,427,255,24,9,Muted));
        bonus.Click += (s,e) => {
            farmBonus[farm] = !farmBonus[farm];
            bonus.SwitchedOn = farmBonus[farm];
            bonus.Invalidate(); refresh(); Save();
        };
        card.Controls.Add(bonus);
        card.Controls.Add(summary);
        card.Controls.Add(DashLabel("Таймер по самому медленному столу",13,522,255,23,9,Muted));
        AddCountdown(card,id,548,duration);
        var remaining = BoardButton("По проценту роста",Slate,218,585,187,30);
        remaining.Click += (s,e) => StartFromProgress(id,duration,Enumerable.Range(1,6).Select(n => "Стол " + n).ToArray(),n => seconds(n)/60m);
        card.Controls.Add(remaining);
        refresh();
    }

    void BuildTaxCard(Panel card)
    {
        card.Controls.Add(DashLabel("Налоги",13,8,255,31,16,Gold));
        card.Controls.Add(DashLabel("С локации · 60 мин",13,50,255,27,12,Color.Gainsboro));
        AddCountdown(card,0,81,() => 60);
        card.Controls.Add(DashLabel("С бизнеса · 180 мин",13,172,255,27,12,Color.Gainsboro));
        AddCountdown(card,4,202,() => 180);
        card.Controls.Add(DashLabel("Бизнес / территория",13,284,145,24,9,Muted));
        card.Controls.Add(DashLabel("Ставка $/час",163,284,105,24,9,Muted));
        var total = DashLabel("",13,483,255,58,12,Gold);
        card.Controls.Add(DashLabel("Оценка выплаты",13,470,250,20,9,Muted));
        Action refresh = () => total.Text = string.Format("{0:N0} $ за 3 часа\n{1:N0} $ за сутки", businessRates.Sum()*3,businessRates.Sum()*24);
        for (int i = 0; i < 5; i++)
        {
            int slot = i;
            int y = 314 + i * 32;
            var name = (FluentButton)BoardButton(string.IsNullOrWhiteSpace(businessNames[i]) ? "Выбрать бизнес" : businessNames[i],Slate,13,y,142,26);
            name.ShowChevron = true;
            string[] options = {
                "Аптека", "Аптека 2", "Ocean Breeze Café", "Rusty Burgers Café",
                "Магазин продуктов 1", "Магазин продуктов 2", "Магазин продуктов 3",
                "Оружейный · Восток", "Оружейный · Запад", "Снаряжение · Восток", "Снаряжение · Запад",
                "Отель Seasons", "Отель Reef", "Электроника 1", "Электроника 2",
                "Заправка", "Стрип-клуб", "Ювелирный · Восток", "Ювелирный · Запад",
                "Банк Looty Bay", "Галерея", "Гранд-отель" };
            var rate = new TextBox { Bounds = new Rectangle(162,y,105,26), BackColor = Slate,
                ForeColor = Color.White, BorderStyle = BorderStyle.None, MaxLength = 10,
                Text = businessRates[i].ToString() };
            var menu = new DarkMenu();
            var empty = menu.Items.Add("Очистить слот");
            empty.ForeColor = Color.White;
            empty.Click += (s,e) => { businessNames[slot] = ""; name.Text = "Выбрать бизнес"; rate.Text = "0"; Save(); };
            for (int j = 0; j < options.Length; j++)
            {
                int index = j;
                var entry = menu.Items.Add(options[j]);
                entry.ForeColor = Color.White;
                entry.Click += (s,e) => {
                    businessNames[slot] = options[index];
                    name.Text = options[index];
                    rate.Text = (index < 15 ? 83333 : index < 19 ? 166667 : 300000).ToString();
                    Save();
                };
            }
            var custom = menu.Items.Add("Свой объект…");
            custom.ForeColor = Color.White;
            custom.Click += (s,e) => {
                using (var prompt = new Form { Text = "Название объекта", StartPosition = FormStartPosition.CenterParent,
                    BackColor = Ink, ClientSize = new Size(330,95), FormBorderStyle = FormBorderStyle.FixedDialog,
                    MinimizeBox = false, MaximizeBox = false })
                {
                    var input = new TextBox { Bounds = new Rectangle(12,13,306,25), BackColor = Slate, ForeColor = Color.White,
                        MaxLength = 70, Text = businessNames[slot] ?? "" };
                    var accept = BoardButton("Сохранить",Slate,12,48,105,30);
                    accept.DialogResult = DialogResult.OK;
                    prompt.Controls.Add(input); prompt.Controls.Add(accept); prompt.AcceptButton = accept;
                    if (prompt.ShowDialog(this) != DialogResult.OK) return;
                    businessNames[slot] = input.Text.Trim();
                    name.Text = businessNames[slot].Length > 0 ? businessNames[slot] : "Выбрать бизнес";
                    Save();
                }
            };
            name.ContextMenuStrip = menu;
            name.Disposed += (s,e) => menu.Dispose();
            name.Click += (s,e) => menu.Show(name,new Point(0,name.Height));
            rate.TextChanged += (s,e) => {
                decimal value;
                bool valid = decimal.TryParse(rate.Text,out value) && value >= 0 && value <= 1000000000;
                rate.ForeColor = valid || rate.Text.Length == 0 ? Color.White : Gold;
                businessRates[slot] = valid ? value : 0;
                refresh(); Save();
            };
            card.Controls.Add(name);
            card.Controls.Add(rate);
        }
        card.Controls.Add(total);
        card.Controls.Add(DashLabel("Ставки из списка — оценки по тиру.\nУточни фактическую ставку в игре.",13,550,254,51,9,Muted));
        refresh();
    }

    decimal ReadDuration(int i)
    {
        return storedMinutes[i] > 0 ? storedMinutes[i] : minutes[i];
    }

    readonly Dictionary<Button, int[]> bets = new Dictionary<Button, int[]>();
    readonly Button[] pockets = new Button[37];
    readonly ToolTip rouletteTips = new ToolTip();
    FlowLayoutPanel history;
    Label analysis;
    Label pick;
    Label pickDetail;
    Label verification;
    Button selectedBet;

    readonly List<string> forecastChecks = new List<string>();
    string RoulettePreferences { get { return Path.Combine(Folder,"roulette-settings.txt"); } }
    void LoadRoulettePreferences()
    {
        try
        {
            if (!File.Exists(RoulettePreferences)) return;
            var fields = File.ReadAllText(RoulettePreferences).Split('|');
            dozenMode = fields[0] == "dozen";
            standardMode = fields[0] == "standard";
            for (int i = 0; i < planCorners.Length && i+1 < fields.Length; i++)
            {
                int chips;
                if (int.TryParse(fields[i+1],out chips) && chips >= 0 && chips <= 40) planCorners[i]=chips;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    bool dozenMode;
    bool standardMode;
    string ModeName { get { return standardMode ? "standard" : dozenMode ? "dozen" : "series"; } }
    Button LeadingGroup(double[] estimates, string mode)
    {
        return bets.Where(pair => mode == "dozen" ? pair.Key.Text.Contains("дюжина") : pair.Value.Length == 18)
            .OrderByDescending(pair => pair.Value.Sum(n => estimates[n])).First().Key;
    }

    int LayoutNet(int pocket, int chosenDozen)
    {
        bool single = pocket > 0 && (pocket-1)/12 == chosenDozen;
        int corners = Enumerable.Range(0,cornerFields.Length).Where(i => cornerFields[i].Contains(pocket)).Sum(i => planCorners[i]);
        return 5000*((single ? 36 : 0)+9*corners-12-planCorners.Sum());
    }

    static string ModeCheck(string record, string mode)
    {
        foreach (string entry in record.Split('	'))
        {
            var fields = entry.Split('|');
            if (fields.Length == 6 && fields[5] == mode) return entry;
        }
        return "";
    }

    string BuildCheck(IList<int> prior, int number, IList<string> checks, string mode)
    {
        int matches;
        var estimates = Forecast(prior,out matches);
        if (matches == 0 && mode != "standard") return "";
        Calibrate(estimates,checks,mode);
        var leader = mode == "standard" ? selectedBet : LeadingGroup(estimates,mode);
        var numbers = bets[leader];
        double estimate = numbers.Sum(n => estimates[n]);
        return (numbers.Contains(number) ? "1" : "0") + "|" + numbers.Length + "|" +
            (mode == "standard" ? Chance(numbers.Length,37) : Estimate(estimate)) + "|" + leader.Text + "|" + number + "|" + mode;
    }

    void ReplayForecastChecks()
    {
        var prior = new List<int>();
        var checks = new List<string>();
        for (int i = 0; i < spins.Count; i++)
        {
            string record = forecastChecks[i];
            foreach (string mode in new[] {"series","dozen"})
            {
                if (ModeCheck(record,mode).Length > 0) continue;
                string result = BuildCheck(prior,spins[i],checks,mode);
                if (result.Length == 0) continue;
                record = record.Length == 0 ? result : record + "\t" + result;
                replayNeedsSave = true;
            }
            forecastChecks[i] = record;
            checks.Add(record);
            prior.Add(spins[i]);
        }
    }

    bool replayNeedsSave;
    static void Calibrate(double[] estimates, IList<string> checks, string mode)
    {
        const double basis = 1.0/37;
        double baselineLoss = 0, modelLoss = 0;
        int valid = 0;
        for (int i = checks.Count-1; i >= 0 && valid < 100; i--)
        {
            var fields = ModeCheck(checks[i],mode).Split('|');
            int coverage;
            double chance;
            if (fields.Length < 5 || fields.Length == 6 && fields[5] == "standard" || !int.TryParse(fields[1],out coverage) ||
                !double.TryParse(fields[2].Replace("%","").Trim(),System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),out chance)) continue;
            double result = fields[0] == "1" ? 1 : 0;
            baselineLoss += Math.Pow(result-coverage*basis,2);
            modelLoss += Math.Pow(result-chance/100,2);
            valid++;
        }
        // Keep early estimates close to baseline and further shrink them when checked forecasts perform worse.
        double strength = (valid+4.0)/(valid+16.0);
        if (modelLoss > baselineLoss) strength *= (baselineLoss+2)/(modelLoss+2);
        for (int i = 0; i < estimates.Length; i++) estimates[i] = basis + strength*(estimates[i]-basis);
    }

    void RecordSpin(int number)
    {
        var modes = standardMode ? new[] {"series","dozen","standard"} : new[] {"series","dozen"};
        forecastChecks.Add(string.Join("\t",modes.Select(mode => BuildCheck(spins,number,forecastChecks,mode)).Where(record => record.Length > 0)));
        spins.Add(number);
        Save();
        RefreshSpins();
    }

    string CheckSummary()
    {
        string mode = ModeName;
        var records = forecastChecks.Select(value => ModeCheck(value,mode)).Where(value => value.Length > 0)
            .Select(value => value.Split('|')).ToArray();
        if (records.Length == 0) return "Проверка появится после спина с зафиксированной группой.";
        int hits = records.Count(fields => fields[0] == "1");
        var last = records[records.Length-1];
        int covered = records.Sum(fields => int.Parse(fields[1]));
        string comparison = hits * 37L < covered ? " · ниже базы" : hits * 37L > covered ? " · выше базы" : " · на уровне базы";
        return (standardMode ? "Выбранные ставки: " : "Проверка модели: ") + hits + "/" + records.Length +
            " (" + Chance(hits,records.Length) + ")  ·  База " + Chance(covered,37*records.Length) + comparison +
            "\nПоследняя проверка: " + last[3] + " → " + last[4] + " · " + (last[0] == "1" ? "попадание" : "промах");
    }


    readonly int[][] cornerFields = {
        new[] {26,27,29,30}, new[] {25,26,28,29}, new[] {32,33,35,36},
        new[] {31,32,34,35}, new[] {29,30,32,33}, new[] {28,29,31,32}
    };
    int planDozen = 2;
    readonly int[] planCorners = {1,1,1,1,1,1};
    int planStep;

    void BettingPlan()
    {
        const int chip = 5000, cap = 200000;
        using (var dialog = new Form { Text = "ROB RUN • Режимы ставок", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(720,550), BackColor = Ink, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false })
        {
            var tabs = new ContentTabs { Bounds = new Rectangle(12,55,696,480) };
            dialog.Controls.Add(tabs);
            var customTab = new TabPage { BackColor = Ink };
            var sequenceTab = new TabPage { BackColor = Ink };
            tabs.TabPages.Add(customTab); tabs.TabPages.Add(sequenceTab);
            var customButton = BoardButton("Моя раскладка",Slate,15,12,175,33);
            var sequenceButton = BoardButton("Серия 1 → 3 → 7",Slate,198,12,175,33);
            customButton.Click += (s,e) => tabs.SelectedIndex = 0;
            sequenceButton.Click += (s,e) => tabs.SelectedIndex = 1;
            dialog.Controls.Add(customButton); dialog.Controls.Add(sequenceButton);
            tabs.SelectedIndex = 0;

            customTab.Controls.Add(DashLabel("Дюжина · одна фишка на каждое число",4,1,670,28,12,Violet));
            var dozen = new Button[3];
            var corners = new NumericUpDown[cornerFields.Length];
            var amounts = new Label[37];
            var output = DashLabel("",4,364,680,72,10,Gold);
            var basis = DashLabel("Чистый результат за спин · условные выплаты 35:1 на число и 8:1 на перекрёсток",4,220,680,30,9,Muted);
            customTab.Controls.Add(basis);
            customTab.Controls.Add(output);
            Action recalc = () => {
                for (int i = 0; i < dozen.Length; i++)
                {
                    dozen[i].FlatAppearance.BorderColor = planDozen == i ? Violet : Slate;
                    dozen[i].Invalidate();
                }
                int stake = chip*(12+planCorners.Sum());
                var profits = new int[37];
                int covered = 0;
                for (int n = 0; n <= 36; n++)
                {
                    bool single = n >= 1 && (n-1)/12 == planDozen;
                    int cornerChips = Enumerable.Range(0,cornerFields.Length)
                        .Where(i => cornerFields[i].Contains(n)).Sum(i => planCorners[i]);
                    if (single || cornerChips > 0) covered++;
                    int net = chip*((single ? 36 : 0)+9*cornerChips)-stake;
                    profits[n] = net;
                    amounts[n].ForeColor = net > 0 ? Mint : net < 0 ? Color.FromArgb(245,139,145) : Muted;
                    amounts[n].Text = n + ": " + net.ToString("+#,0;-#,0;0");
                }
                int green = profits.Count(result => result > 0);
                int neutral = profits.Count(result => result == 0);
                output.Text = string.Format("Ставка {0:N0} $ · {1} фишек · покрытие {2}/37\nПрибыль {3}/37 ({4}) · в ноль {5}/37 · убыток {6}/37\nПосле раскладки из 86 фишек: {7} {8}",
                    stake,stake/chip,covered,green,Chance(green,37),neutral,37-green-neutral,
                    Math.Abs(86-stake/chip),stake/chip > 86 ? "фишек не хватает" : "фишек останется");
            };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                dozen[i] = BoardButton((i+1) + "-я · " + (i*12+1) + "–" + (i*12+12),Slate,4+i*148,34,140,31);
                dozen[i].Click += (s,e) => { planDozen=index; recalc(); };
                customTab.Controls.Add(dozen[i]);
            }
            customTab.Controls.Add(DashLabel("Перекрёстки · число фишек на каждом поле",4,76,670,26,11,Muted));
            for (int i = 0; i < corners.Length; i++)
            {
                int index = i, x = 4+(i%3)*224, y = 110+(i/3)*45;
                customTab.Controls.Add(DashLabel(string.Join(" / ",cornerFields[i]),x,y,138,29,10,Color.Gainsboro));
                corners[i] = new NumericUpDown { Bounds = new Rectangle(x+142,y+2,57,25), BackColor = Slate, ForeColor = Color.White,
                    Minimum = 0, Maximum = cap/chip, Value = planCorners[i] };
                corners[i].ValueChanged += (s,e) => { planCorners[index]=(int)corners[index].Value; recalc(); };
                customTab.Controls.Add(corners[i]);
            }
            for (int n = 0; n <= 36; n++)
            {
                amounts[n] = DashLabel("",4+(n%10)*68,250+(n/10)*26,68,25,8,Muted);
                customTab.Controls.Add(amounts[n]);
            }
            recalc();

            sequenceTab.Controls.Add(DashLabel("Серия после проигрышей",4,1,670,32,14,Violet));
            sequenceTab.Controls.Add(DashLabel("Размер следующей ставки на одном поле при выплате 1:1",4,38,675,30,10,Muted));
            var sequence = DashLabel("",4,108,680,268,12,Gold);
            sequenceTab.Controls.Add(sequence);
            var losses = new NumericUpDown { Bounds = new Rectangle(247,73,60,27), BackColor = Slate, ForeColor = Color.White,
                Minimum = 0, Maximum = 12, Value = planStep };
            sequenceTab.Controls.Add(DashLabel("Проигрышей подряд",4,71,235,30,11,Color.Gainsboro));
            sequenceTab.Controls.Add(losses);
            Action updateSequence = () => {
                planStep = (int)losses.Value;
                int required = ((1 << (planStep+1))-1)*chip;
                int spent = 0;
                for (int i = 0; i < planStep; i++) spent += Math.Min(cap,((1 << (i+1))-1)*chip);
                int bankroll = Math.Max(0,86*chip-spent);
                int allowed = Math.Min(bankroll,Math.Min(cap,required));
                sequence.Text = string.Format("По схеме: {0:N0} $ · {1} фишек\nМаксимум с учётом лимита и остатка: {2:N0} $\nУже проиграно в серии: {3:N0} $\nОстаток от 86 фишек: {4:N0} $\n{5}",
                    required,required/chip,allowed,spent,bankroll,
                    required > cap ? "Лимит поля 200 000 $ достигнут. Полную ставку поставить нельзя." :
                    required > bankroll ? "Остатка не хватает для полной ставки." : "Лимит поля: 40 фишек.");
            };
            losses.ValueChanged += (s,e) => updateSequence();
            updateSequence();
            dialog.ShowDialog(this);
        }
    }


    void BuildRoulette(TabControl tabs)
    {
        var page = new TabPage("Рулетка") { BackColor = Color.FromArgb(21, 28, 38) };
        tabs.TabPages.Add(page);
        var board = new Panel { Location = new Point(16, 10), Size = new Size(800, 615) };
        page.Controls.Add(board);
        var ivory = Color.FromArgb(245, 239, 218);
        var slate = Color.FromArgb(50, 67, 82);
        var teal = Color.FromArgb(26, 105, 96);
        var red = Color.FromArgb(162, 46, 61);
        var black = Color.FromArgb(44, 49, 61);
        var title = BoardLabel("Стол рулетки", 0, 0, 200, 31);
        title.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
        board.Controls.Add(title);
        var plan = BoardButton("Режимы ставок",slate,337,0,145,31);
        plan.Text = "Расклад и лимиты";
        plan.Click += (s,e) => { BettingPlan(); Save(); RefreshSpins(); };
        board.Controls.Add(plan);
        var ledger=BoardButton("Банк и системы",Slate,204,0,127,31);
        var ledgerPanel=new Panel { BackColor=Ink, ForeColor=Color.White, Font=Font, Visible=false };
        page.Controls.Add(ledgerPanel);


        ledger.Click+=(s,e)=>{board.Hide();ledgerPanel.Show();ledgerPanel.BringToFront();};
        board.Controls.Add(ledger);
        var clear = BoardButton("Очистить стол", slate, 494, 0, 145, 31);
        clear.Click += (s,e) => {
            if (spins.Count == 0 || MessageBox.Show(this,"Очистить спины и проверки текущего стола?", "Новый стол",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            spins.Clear();
            forecastChecks.Clear();
            Save();
            RefreshSpins();
        };
        board.Controls.Add(clear);
        var undo = BoardButton("Отменить ввод", slate, 651, 0, 145, 31);
        undo.Click += (s,e) => { if (spins.Count > 0) { spins.RemoveAt(spins.Count - 1); forecastChecks.RemoveAt(forecastChecks.Count - 1); Save(); RefreshSpins(); } };
        board.Controls.Add(undo);
        board.Controls.Add(BoardLabel("Нажми выпавшее число, чтобы записать спин.",0,34,400,23));
        var standard = BoardButton("Стандартный",Slate,419,34,123,27);
        var seriesMode = BoardButton("Серия 1–3–7…",Slate,545,34,123,27);
        var dozensMode = BoardButton("Мои дюжины",Slate,673,34,123,27);
        Action markMode = () => {
            standard.FlatAppearance.BorderColor = standardMode ? Violet : Slate;
            seriesMode.FlatAppearance.BorderColor = !standardMode && !dozenMode ? Violet : Slate;
            dozensMode.FlatAppearance.BorderColor = dozenMode ? Violet : Slate;
            standard.Invalidate(); seriesMode.Invalidate(); dozensMode.Invalidate();
        };
        standard.Click += (s,e) => { standardMode=true; dozenMode=false; markMode(); Save(); RefreshSpins(); };
        seriesMode.Click += (s,e) => { standardMode=false; dozenMode=false; markMode(); Save(); RefreshSpins(); };
        dozensMode.Click += (s,e) => { standardMode=false; dozenMode=true; markMode(); Save(); RefreshSpins(); };
        board.Controls.Add(standard); board.Controls.Add(seriesMode); board.Controls.Add(dozensMode);
        markMode();

        for (int n = 0; n <= 36; n++)
        {
            int number = n;
            var button = n == 0 ? BoardButton("0", teal, 0, 65, 47, 106) :
                BoardButton(n.ToString(), Reds.Contains(n) ? red : black,
                    51 + ((n - 1) / 3) * 55, 65 + (2 - (n - 1) % 3) * 36, 52, 34);
            button.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
            button.Click += (s,e) => RecordSpin(number);
            pockets[n] = button;
            board.Controls.Add(button);
        }

        for (int row = 0; row < 3; row++)
            AddBet(board, "Ряд " + (3 - row), Enumerable.Range(0,12).Select(i => 3 - row + 3 * i), teal,
                713, 65 + row * 36, 83, 34);

        for (int column = 0; column < 12; column++)
        {
            int start = 1 + column * 3;
            AddBet(board, start + "–" + (start + 2), Enumerable.Range(start,3), slate,
                51 + column * 55, 176, 52, 31);
        }
        board.Controls.Add(BoardLabel("", 0, 176, 50, 30));

        for (int dozen = 0; dozen < 3; dozen++)
        {
            int start = 1 + dozen * 12;
            AddBet(board, (dozen + 1) + "-я дюжина · " + start + "–" + (start + 11), Enumerable.Range(start,12), teal,
                51 + dozen * 220, 211, 217, 34);
        }

        AddBet(board, "1–18", Enumerable.Range(1,18), slate, 51, 250, 107, 34);
        AddBet(board, "Чётное", Enumerable.Range(1,36).Where(n => n % 2 == 0), slate, 161, 250, 107, 34);
        AddBet(board, "Чёрное", Enumerable.Range(1,36).Except(Reds), black, 271, 250, 107, 34);
        AddBet(board, "Красное", Reds, red, 381, 250, 107, 34);
        AddBet(board, "Нечётное", Enumerable.Range(1,36).Where(n => n % 2 != 0), slate, 491, 250, 107, 34);
        AddBet(board, "19–36", Enumerable.Range(19,18), slate, 601, 250, 107, 34);
        AddBet(board, "Зелёное", new[] {0}, teal, 713, 250, 83, 34);
        selectedBet = bets.Keys.First(button => button.Text == "Красное");
        stats = BoardLabel("", 0, 295, 796, 43);
        stats.ForeColor = ivory;
        board.Controls.Add(stats);
        board.Controls.Add(BoardLabel("Последние выпадения",0,342,350,28));
        history = new FlowLayoutPanel { Bounds = new Rectangle(0,372,796,40), WrapContents = false };
        var prediction = new GlassPanel { Bounds = new Rectangle(0,421,796,68) };
        pick = DashLabel("",12,3,768,32,14,Gold);
        pickDetail = DashLabel("",12,35,768,27,9,Muted);
        prediction.Controls.Add(pick);
        prediction.Controls.Add(pickDetail);
        board.Controls.Add(prediction);
        analysis = BoardLabel("",0,494,796,65);
        history.SizeChanged += (s,e) => ResizeHistory();
        board.Controls.Add(history);
        board.Controls.Add(analysis);
        verification = BoardLabel("",0,560,796,50);
        verification.ForeColor = Gold;
        board.Controls.Add(verification);
        var walletPanel=new Panel { BackColor=Ink, ForeColor=Color.White, Font=Font, Visible=false };
        page.Controls.Add(walletPanel);
        BuildWallet(walletPanel,()=>{walletPanel.Hide();ledgerPanel.Show();ledgerPanel.BringToFront();});
        FitPage(page,walletPanel,new Size(680,490),1.6);
        BuildCasinoLedger(ledgerPanel,()=>{ledgerPanel.Hide();board.Show();},
            ()=>{ledgerPanel.Hide();walletPanel.Show();walletPanel.BringToFront();});
        FitPage(page,ledgerPanel,new Size(680,490),1.6);
        FitPage(page,board,new Size(800,615),1.85);
        ReplayForecastChecks();
        RefreshSpins();
    }

    Label BoardLabel(string text, int x, int y, int width, int height)
    {
        return new Label { Text = text, ForeColor = Color.FromArgb(217, 225, 233),
            Bounds = new Rectangle(x,y,width,height), TextAlign = ContentAlignment.MiddleLeft };
    }

    Button BoardButton(string title, Color fill, int x, int y, int width, int height)
    {
        var button = new FluentButton { Text = title, BackColor = fill, ForeColor = Color.White,
            Bounds = new Rectangle(x,y,width,height), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = Color.FromArgb(80, 94, 103);
        return button;
    }

    void AddBet(Panel board, string title, IEnumerable<int> numbers, Color fill, int x, int y, int width, int height)
    {
        var button = BoardButton(title, fill, x, y, width, height);
        if (width <= 52) button.Font = new Font(Font.FontFamily, 8, FontStyle.Regular);
        bets.Add(button, numbers.ToArray());
        button.Click += (s,e) => { selectedBet = button; RefreshSpins(); };
        board.Controls.Add(button);
    }
    static readonly int[] Reds = {1,3,5,7,9,12,14,16,18,19,21,23,25,27,30,32,34,36};
    static int CountRed() { return Reds.Distinct().Count(); }
    static string Chance(int numerator, int denominator)
    {
        return (100.0 * numerator / denominator).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + "%";
    }

    static string Estimate(double probability)
    {
        return probability.ToString("P2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    }

    static int PocketColor(int number) { return number == 0 ? 0 : Reds.Contains(number) ? 1 : 2; }

    static double[] Forecast(IList<int> results, out int matches)
    {
        var weights = Enumerable.Repeat(18.5 / 37,37).ToArray();
        matches = 0;
        int last = results.Count - 1;
        for (int i = Math.Max(0,last-500); i < last; i++)
        {
            double weight = 0;
            for (int depth = 0; depth < 3 && i >= depth && last >= depth; depth++)
            {
                int current = results[last-depth], past = results[i-depth];
                if (PocketColor(current) != PocketColor(past)) break;
                double resemblance = 0.3;
                if (current == past) resemblance = 1.6;
                else if (current > 0 && past > 0)
                {
                    if ((current-1)/12 == (past-1)/12) resemblance += 0.25;
                    if ((current-1)%3 == (past-1)%3) resemblance += 0.2;
                    if (current%2 == past%2) resemblance += 0.15;
                }
                weight += resemblance * (depth+1);
            }
            if (weight == 0) continue;
            weights[results[i+1]] += weight;
            matches++;
        }
        double total = weights.Sum();
        return weights.Select(weight => weight/total).ToArray();
    }


    string ForecastNote()
    {
        int matches;
        double[] estimates = Forecast(spins,out matches);
        if (matches == 0) return "Для оценки модели пока нет похожих фрагментов.";
        Calibrate(estimates,forecastChecks,ModeName);
        var leader = LeadingGroup(estimates,ModeName);
        var group = bets[leader];
        double estimate = group.Sum(n => estimates[n]);
        var records = forecastChecks.Select(record => ModeCheck(record,ModeName))
            .Where(record => record.Length > 0).Select(record => record.Split('|')).ToArray();
        int hits = records.Count(fields => fields[0] == "1");
        int covered = records.Sum(fields => int.Parse(fields[1]));
        string status = records.Length == 0 ? "без проверок" : hits*37L < covered ? "проверка ниже базы" :
            "преимущество не подтверждено";
        return "Модель: " + leader.Text + " " + Estimate(estimate) + " · " + status;
    }

    void RefreshSpins()
    {
        int last = spins.Count == 0 ? -1 : spins[spins.Count - 1];
        var selectedNumbers = bets[selectedBet];
        var counts = new int[37];
        foreach (int number in spins) counts[number]++;
        var accent = Color.FromArgb(249, 203, 117);
        var border = Color.FromArgb(80, 94, 103);
        foreach (var bet in bets)
        {
            int count = spins.Count(n => bet.Value.Contains(n));
            bet.Key.FlatAppearance.BorderColor = bet.Key == selectedBet ? accent : border;
            bet.Key.FlatAppearance.BorderSize = bet.Key == selectedBet ? 2 : 1;
            rouletteTips.SetToolTip(bet.Key, "Базовый шанс " + Chance(bet.Value.Length,37) + " · в журнале " + count + "/" + spins.Count);
        }
        for (int n = 0; n < pockets.Length; n++)
        {
            pockets[n].FlatAppearance.BorderColor = n == last ? accent : selectedNumbers.Contains(n) ? Color.FromArgb(121, 190, 173) : border;
            pockets[n].FlatAppearance.BorderSize = n == last ? 3 : 1;
            int number = n;
            rouletteTips.SetToolTip(pockets[n], "Базовый шанс " + Chance(1,37) + " · выпадений " + counts[number]);
        }
        int hits = spins.Count(n => selectedNumbers.Contains(n));
        stats.Text = selectedBet.Text + "  ·  Базовый шанс " + Chance(selectedNumbers.Length,37) +
            "  ·  Выпадений в журнале " + hits + "/" + spins.Count +
            "\nБазовые шансы рассчитаны для равномерного колеса 0–36.";
        UpdateHistory();
        if (standardMode)
        {
            pick.Text = "Выбранное поле: " + selectedBet.Text;
            pickDetail.Text = "Выбери поле и внеси следующее число, чтобы проверить ставку.";
            analysis.Text = "Золотая точка — попадание. Красная — промах.";
        }
        else if (dozenMode)
        {
            pick.Text = "Шанс каждой дюжины: " + Chance(12,37);
            pickDetail.Text = ForecastNote();
            var layouts = Enumerable.Range(0,3).Select(dozen => Enumerable.Range(0,37)
                .Select(pocket => LayoutNet(pocket,dozen)).ToArray()).ToArray();
            analysis.Text = "Расклад " + (12+planCorners.Sum()) + " фишек · шанс чистого плюса: " +
                string.Join("  ·  ",layouts.Select((net,i) => (i+1) + "-я " + Chance(net.Count(n => n > 0),37))) +
                "\nПо расчётным выплатам 35:1 и 8:1 средний итог " + layouts[0].Average().ToString("+#,0;-#,0;0") +
                " $ за спин для каждой раскладки.";
        }
        else
        {
            pick.Text = "Шанс ставки 1:1: " + Chance(18,37);
            pickDetail.Text = ForecastNote();
            analysis.Text = "Серию 1–3–7… и лимит поля можно проверить в «Расклад и лимиты»." +
                "\nПроверка модели ниже показывает только её результаты на журнале.";
        }
        verification.Text = CheckSummary();
    }

    int shownSpinCount;
    string shownMode;
    void UpdateHistory()
    {
        if (shownSpinCount == spins.Count && shownMode == ModeName) return;
        shownMode = ModeName;
        history.SuspendLayout();
        try
        {
            if (spins.Count == 0 || spins.Count < shownSpinCount && shownSpinCount > 20)
            {
                while (history.Controls.Count > 0) history.Controls[0].Dispose();
                shownSpinCount = Math.Max(0,spins.Count-20);
            }
            while (shownSpinCount > spins.Count)
            {
                history.Controls[history.Controls.Count-1].Dispose();
                shownSpinCount--;
            }
            shownSpinCount = Math.Max(shownSpinCount,spins.Count-20);
            while (shownSpinCount < spins.Count)
            {
                if (history.Controls.Count >= 20) history.Controls[0].Dispose();
                int index = shownSpinCount++;
                int number = spins[index];
                Color fill = number == 0 ? Color.FromArgb(26,105,96) : Reds.Contains(number) ? Color.FromArgb(162,46,61) : Slate;
                var badge = (FluentButton)BoardButton(number.ToString(),fill,0,0,32,29);
                badge.TabStop = false;
                badge.Tag = index;
                history.Controls.Add(badge);
            }
            for (int i = 0; i < history.Controls.Count; i++)
            {
                var badge = (FluentButton)history.Controls[i];
                badge.Outline = i == history.Controls.Count-1 ? Gold : Color.FromArgb(101,107,129);
                string outcome = ModeCheck(forecastChecks[(int)badge.Tag],ModeName);
                badge.ResultDot = outcome.Length == 0 ? Color.Empty : outcome[0] == '1' ? Gold : Color.FromArgb(244,99,111);
                badge.Invalidate();
            }
            ResizeHistory();
        }
        finally { history.ResumeLayout(); }
    }

    void ResizeHistory()
    {
        if (history == null || history.ClientSize.Width < 1) return;
        int gap = Math.Max(2,history.ClientSize.Width/200);
        int width = Math.Max(16,(history.ClientSize.Width-20*gap)/20);
        int height = Math.Max(18,history.ClientSize.Height-8);
        history.SuspendLayout();
        foreach (Control badge in history.Controls)
        {
            badge.Size = new Size(width,height);
            badge.Margin = new Padding(0,2,gap,0);
        }
        history.ResumeLayout();
    }

    readonly long[,] benchDue = new long[2,6];
    readonly Button[,] benchClock = new Button[2,6];
    int soundChoice;
    readonly SystemSound[] alertSounds = {SystemSounds.Exclamation,SystemSounds.Asterisk,SystemSounds.Hand,SystemSounds.Question};
    string ExtraState { get { return Path.Combine(Folder,"bench-timers.txt"); } }

    void LoadExtra()
    {
        try
        {
            if (!File.Exists(ExtraState)) return;
            var fields = File.ReadAllText(ExtraState).Split('|');
            int choice;
            if (int.TryParse(fields[0],out choice) && choice >= 0 && choice <= alertSounds.Length) soundChoice=choice;
            for (int i=0;i<12 && i+1<fields.Length;i++) long.TryParse(fields[i+1],out benchDue[i/6,i%6]);
            if (fields.Length < 15) return;
            decimal amount;
            if(decimal.TryParse(fields[13],out amount) && amount>=0 && amount<=1000000000)sessionBank=amount;
            if(decimal.TryParse(fields[14],out amount) && amount>=1 && amount<=1000000000)chipValue=amount;
            for(int i=15;i<fields.Length;i++){
                var entry=fields[i].Split('~');
                if(entry.Length==2 && decimal.TryParse(entry[0],out amount)){sessionNet.Add(amount);sessionWins.Add(entry[1]=="1");}
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void ChooseSound()
    {
        var menu = new DarkMenu();
        {
            string[] options = {"Восклицание","Системный сигнал","Ошибка","Вопрос","Без звука"};
            for (int i=0;i<options.Length;i++)
            {
                int choice=i;
                var entry = (ToolStripMenuItem)menu.Items.Add(options[i]);
                entry.Checked = choice == soundChoice;
                entry.Click += (s,e) => { soundChoice=choice; Save(); PlayAlert(); };
            }
            menu.Closed += (s,e) => menu.Dispose();
            menu.Show(Cursor.Position);

        }
    }

    void PlayAlert()
    {
        if (soundChoice < alertSounds.Length) alertSounds[soundChoice].Play();
    }

    readonly List<decimal> sessionNet = new List<decimal>();
    readonly List<bool> sessionWins = new List<bool>();
    decimal sessionBank = 86;
    decimal chipValue = 5000;

    static decimal NextUnits(int system, IList<bool> wins)
    {
        decimal units=1, prev=1;
        int streak=0;
        var line=new List<decimal>{1,2,3,4};
        foreach (bool win in wins)
        {
            switch (system)
            {
                case 1: units=win ? 1 : Math.Min(units*2,1000000000); break;
                case 2:
                    streak=win ? streak+1 : 0;
                    if (streak==3) streak=0;
                    units=1 << streak;
                    break;
                case 3: streak=win ? Math.Max(0,streak-2) : streak+1; break;
                case 4:
                    if (win) { line.RemoveAt(0); if (line.Count>0) line.RemoveAt(line.Count-1); }
                    else line.Add(Math.Min(1000000000,line.Count==1 ? line[0] : line[0]+line[line.Count-1]));
                    if (line.Count==0) line.AddRange(new decimal[]{1,2,3,4});
                    break;
                case 5: units=win ? 1 : Math.Min(units*2+1,1000000000); break;
                case 6: units=win ? Math.Max(1,units-1) : units+1; break;
            }
        }
        if (system==3) for(int i=1;i<streak;i++) { decimal sum=Math.Min(1000000000,units+prev); prev=units; units=sum; }
        if (system==4) return line.Count==1 ? line[0] : line[0]+line[line.Count-1];
        return units;
    }

    static readonly int[] WalletDenoms = {1000,5000,25000,50000,100000};
    readonly int[] wallet = new int[5];
    readonly List<string> walletHistory = new List<string>();
    readonly List<Tuple<int,int,int,int[],string,int>> walletBets = new List<Tuple<int,int,int,int[],string,int>>();
    long walletNet;
    long walletWon;
    string WalletPath { get { return Path.Combine(Folder,"roulette-wallet.txt"); } }

    void LoadWallet()
    {
        if (!File.Exists(WalletPath)) return;
        try
        {
            var lines=File.ReadAllLines(WalletPath);
            var header=lines[0].Split('|');
            if(header.Length!=7)return;
            for(int i=0;i<5;i++)int.TryParse(header[i],out wallet[i]);
            long.TryParse(header[5],out walletNet);
            long.TryParse(header[6],out walletWon);
            foreach(string line in lines.Skip(1))
            {
                if(!line.StartsWith("B|",StringComparison.Ordinal)){walletHistory.Add(line);continue;}
                var b=line.Split('|');
                if(b.Length!=7)continue;
                int index,count,pay;
                if(int.TryParse(b[1],out index)&&index>=0&&index<5&&int.TryParse(b[2],out count)&&count>0&&int.TryParse(b[3],out pay))
                    walletBets.Add(Tuple.Create(index,count,pay,b[4].Split(',').Select(int.Parse).ToArray(),b[5],WalletDenoms[index]));
            }
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
        catch(FormatException) { }
    }

    void SaveWallet()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var lines=new List<string>{string.Join("|",wallet)+"|"+walletNet+"|"+walletWon};
            lines.AddRange(walletHistory);
            lines.AddRange(walletBets.Select(b=>"B|"+b.Item1+"|"+b.Item2+"|"+b.Item3+"|"+string.Join(",",b.Item4)+"|"+b.Item5+"|1"));
            string temp=WalletPath+".tmp";
            File.WriteAllLines(temp,lines);
            if(File.Exists(WalletPath))File.Replace(temp,WalletPath,null);else File.Move(temp,WalletPath);
        }
        catch(IOException) { MessageBox.Show(this,"Не удалось сохранить банк рулетки."); }
        catch(UnauthorizedAccessException) { MessageBox.Show(this,"Не удалось сохранить банк рулетки."); }
    }

    void BuildWallet(Panel pane,Action back)
    {
        var pocketsList=Enumerable.Range(0,37).Select(n=>Tuple.Create(n.ToString(),new[]{n}))
            .Concat(bets.Select(pair=>Tuple.Create(pair.Key.Text,pair.Value)))
            .Concat(cornerFields.Select(numbers=>Tuple.Create(string.Join("/",numbers),numbers))).ToArray();
        pane.Controls.Add(DashLabel("Фишки и ставки раунда",12,5,630,33,16,Violet));
        var bins=new NumericUpDown[5];
        var total=DashLabel("",12,104,660,38,10,Gold);
        pane.Controls.Add(total);
        var log=new ListBox { Bounds=new Rectangle(12,265,652,155), BackColor=Slate, ForeColor=Color.White, HorizontalScrollbar=true };
        pane.Controls.Add(log);
        Action redraw=()=>{
            long balance=Enumerable.Range(0,5).Sum(i=>(long)wallet[i]*WalletDenoms[i]);
            long pending=walletBets.Sum(b=>(long)b.Item2*b.Item6);
            total.Text=string.Format("Банк {0:N0} $ · на столе {1:N0} $ · получено выплат {2:N0} $ · чистый итог {3:+#,0;-#,0;0} $",balance,pending,walletWon,walletNet);
            log.Items.Clear();
            foreach(var b in walletBets)log.Items.Add("На столе  "+b.Item5+" · "+b.Item2+" × "+b.Item6.ToString("N0"));
            foreach(var entry in Enumerable.Reverse(walletHistory).Take(100))log.Items.Add(entry);
        };
        bool filling=false;
        for(int i=0;i<5;i++)
        {
            int index=i;
            int x=12+i*130;
            pane.Controls.Add(DashLabel(WalletDenoms[i].ToString("N0")+" $",x,47,120,21,10,Muted));
            var field=new NumericUpDown { Bounds=new Rectangle(x,73,118,25), Maximum=1000000000, Value=Math.Max(0,wallet[i]), BackColor=Slate,ForeColor=Color.White };
            bins[i]=field; pane.Controls.Add(field);
            field.ValueChanged+=(s,e)=>{if(!filling){wallet[index]=(int)field.Value;SaveWallet();redraw();}};
        }
        var pick=new ComboBox { Bounds=new Rectangle(12,162,200,25), DropDownStyle=ComboBoxStyle.DropDownList };
        pick.Items.AddRange(pocketsList.Select(item=>(object)item.Item1).ToArray());pick.SelectedIndex=0;
        var denom=new ComboBox { Bounds=new Rectangle(220,162,100,25), DropDownStyle=ComboBoxStyle.DropDownList };
        denom.Items.AddRange(WalletDenoms.Select(n=>(object)n.ToString("N0")).ToArray());denom.SelectedIndex=0;
        var count=new NumericUpDown { Bounds=new Rectangle(328,162,80,25),Minimum=1,Maximum=200,Value=1 };
        var pay=new NumericUpDown { Bounds=new Rectangle(416,162,74,25),Maximum=1000,Value=35 };
        pick.SelectedIndexChanged+=(s,e)=>pay.Value=36/pocketsList[pick.SelectedIndex].Item2.Length-1;
        var add=BoardButton("Добавить",Slate,500,158,160,32);
        add.Click+=(s,e)=>{
            int index=denom.SelectedIndex, chips=(int)count.Value;
            var field=pocketsList[pick.SelectedIndex];
            long same=walletBets.Where(b=>b.Item5==field.Item1).Sum(b=>(long)b.Item2*b.Item6);
            if(walletBets.Where(b=>b.Item1==index).Sum(b=>b.Item2)+chips>wallet[index] || same+(long)chips*WalletDenoms[index]>200000)
            { MessageBox.Show(this,"Не хватает фишек этого номинала или превышен лимит поля.");return; }
            walletBets.Add(Tuple.Create(index,chips,(int)pay.Value,field.Item2,field.Item1,WalletDenoms[index]));
            SaveWallet();redraw();
        };
        pane.Controls.Add(DashLabel("Поле ставки                Номинал         Фишки      Чистый множитель",12,137,640,22,10,Muted));
        pane.Controls.Add(pick);pane.Controls.Add(denom);pane.Controls.Add(count);pane.Controls.Add(pay);pane.Controls.Add(add);
        var outcome=new NumericUpDown { Bounds=new Rectangle(12,219,75,25),Maximum=36 };
        var receipt=new NumericUpDown { Bounds=new Rectangle(128,219,112,25),Minimum=-1,Maximum=1000000000,Value=-1 };
        var close=BoardButton("Закрыть раунд",Slate,249,215,145,32);
        close.Click+=(s,e)=>{
            if(walletBets.Count==0)return;
            if(Enumerable.Range(0,5).Any(i=>walletBets.Where(b=>b.Item1==i).Sum(b=>b.Item2)>wallet[i]))
            {MessageBox.Show(this,"Запас фишек меньше уже внесённых ставок. Проверь банк.");return;}
            long stake=walletBets.Sum(b=>(long)b.Item2*b.Item6);
            long gross=receipt.Value>=0?(long)receipt.Value:walletBets.Where(b=>b.Item4.Contains((int)outcome.Value)).Sum(b=>(long)b.Item2*b.Item6*(b.Item3+1));
            if(gross%1000!=0){MessageBox.Show(this,"Введи выплату, кратную 1 000 $.");return;}
            foreach(var b in walletBets)wallet[b.Item1]-=b.Item2;
            long left=gross;
            for(int i=4;i>=0;i--){wallet[i]+=(int)(left/WalletDenoms[i]);left%=WalletDenoms[i];}
            walletHistory.Add(outcome.Value+" · "+string.Join(", ",walletBets.Select(b=>b.Item5+" × "+b.Item2))+
                " · ставка "+stake.ToString("N0")+" · выплата "+gross.ToString("N0")+" · итог "+(gross-stake).ToString("+#,0;-#,0;0")+(receipt.Value<0?" (расчёт)":""));
            walletNet+=gross-stake;walletWon+=gross;walletBets.Clear();
            filling=true;for(int i=0;i<5;i++)bins[i].Value=wallet[i];filling=false;
            SaveWallet();redraw();
        };
        var remove=BoardButton("Убрать последнюю",Slate,409,215,251,32);
        remove.Click+=(s,e)=>{if(walletBets.Count==0)return;walletBets.RemoveAt(walletBets.Count-1);SaveWallet();redraw();};
        pane.Controls.Add(DashLabel("Выпало          Выплата $ (−1 = расчёт)",12,195,640,22,9,Muted));
        pane.Controls.Add(outcome);pane.Controls.Add(receipt);pane.Controls.Add(close);pane.Controls.Add(remove);
        var ret=BoardButton("К банку и системам",Slate,12,439,220,35);ret.Click+=(s,e)=>back();pane.Controls.Add(ret);
        redraw();
    }


    void BuildCasinoLedger(Panel dialog, Action back, Action openWallet)
    {
            Func<string,int,int,ComboBox> list = (title,x,y) => {
                dialog.Controls.Add(DashLabel(title,x,y,205,23,10,Muted));
                var field=new ComboBox { Bounds=new Rectangle(x,y+24,205,26), DropDownStyle=ComboBoxStyle.DropDownList, BackColor=Slate, ForeColor=Color.White };
                dialog.Controls.Add(field); return field;
            };
            Func<string,int,int,decimal,decimal,NumericUpDown> number=(title,x,y,min,initial)=>{
                dialog.Controls.Add(DashLabel(title,x,y,205,23,10,Muted));
                var field=new NumericUpDown { Bounds=new Rectangle(x,y+24,205,26), Minimum=min, Maximum=1000000000, Value=initial,
                    BackColor=Slate, ForeColor=Color.White, ThousandsSeparator=true };
                dialog.Controls.Add(field); return field;
            };
            var system=list("Распределение ставок",15,12);
            system.Items.AddRange(new object[]{"Ровная ставка","Мартингейл","Парлай · три победы","Фибоначчи","Лабушер · 1, 2, 3, 4","Серия 1–3–7","Д’Аламбер"});
            var fields=list("Поле ставки",235,12);
            var choices=bets.OrderBy(pair=>pair.Value.Length==18 ? 0 : 1).ToArray();
            fields.Items.AddRange(choices.Select(pair=>(object)pair.Key.Text.Replace("Ряд","Столбец")).ToArray());
            var bank=number("Стартовый банк, фишек",455,12,0,sessionBank);
            var value=number("Стоимость фишки",15,78,1,chipValue);
            var units=number("Базовая ставка, фишек",235,78,1,1);
            var stake=number("Фактическая ставка, фишек",455,78,1,1);
            var result=number("Выпавшее число 0–36",15,144,0,0);
            result.Maximum=36;
            var payout=number("Чистая выплата за 1 фишку",235,144,0,1);
            var totals=DashLabel("",15,258,650,124,11,Gold);
            dialog.Controls.Add(totals);
            Action render=()=>{
                decimal balance=bank.Value+sessionNet.Sum();
                decimal next=units.Value*NextUnits(system.SelectedIndex,sessionWins);
                decimal max=Math.Max(0,Math.Min(balance,decimal.Floor(200000/value.Value)));
                bool compatible=system.SelectedIndex==0 || choices[fields.SelectedIndex].Value.Length==18;
                totals.Text=string.Format("Банк {0:N0} фишек  ·  Чистый итог {1:+#,0;-#,0;0} фишек ({2:+#,0;-#,0;0} $)\n" +
                    "{3}\nЛимит доступной ставки {4:N0} фишек · записано спинов {5}\nРазмер ставки меняет риск. Гарантированной прибыли нет.",
                    balance,sessionNet.Sum(),sessionNet.Sum()*value.Value,
                    compatible ? "Следующая по системе: "+next.ToString("N0")+(next>max ? " (выше лимита или банка)" : " фишек") :
                    "Для прогрессии выбери поле 1:1. По этому полю доступна ровная ставка.",
                    max,sessionNet.Count);
            };
            fields.SelectedIndexChanged+=(s,e)=>{ payout.Value=36/choices[fields.SelectedIndex].Value.Length-1; if(system.SelectedIndex>=0)render(); };
            fields.SelectedIndex=0;
            system.SelectedIndex=0;
            foreach(var field in new[]{bank,value,units,stake,payout}) field.ValueChanged+=(s,e)=>render();
            system.SelectedIndexChanged+=(s,e)=>render();
            var add=BoardButton("Записать ставку",Slate,455,167,205,28);
            add.Click+=(s,e)=>{
                if(stake.Value>bank.Value+sessionNet.Sum() || stake.Value*value.Value>200000) {
                    MessageBox.Show(this,"Ставка выше банка или лимита 200 000 $ на поле."); return;
                }
                bool hit=choices[fields.SelectedIndex].Value.Contains((int)result.Value);
                sessionNet.Add(hit ? stake.Value*payout.Value : -stake.Value);
                sessionWins.Add(hit);
                Save(); render();
            };
            var undo=BoardButton("Отменить запись",Slate,15,212,190,30);
            undo.Click+=(s,e)=>{if(sessionNet.Count>0){sessionNet.RemoveAt(sessionNet.Count-1);sessionWins.RemoveAt(sessionWins.Count-1);Save();render();}};
            var reset=BoardButton("Новая сессия",Slate,235,212,190,30);
            reset.Click+=(s,e)=>{if(MessageBox.Show(this,"Очистить итог текущей сессии?","Казино",MessageBoxButtons.YesNo)==DialogResult.Yes){sessionNet.Clear();sessionWins.Clear();Save();render();}};
            var apply=BoardButton("Взять размер по системе",Slate,455,212,205,30);
            apply.Click+=(s,e)=>{
                if(system.SelectedIndex!=0 && choices[fields.SelectedIndex].Value.Length!=18)return;
                decimal next=units.Value*NextUnits(system.SelectedIndex,sessionWins);
                if(next>bank.Value+sessionNet.Sum() || next*value.Value>200000){
                    MessageBox.Show(this,"Размер по системе выше банка или лимита поля.");return;
                }
                stake.Value=next;
            };
            dialog.Controls.Add(apply); dialog.Controls.Add(add); dialog.Controls.Add(undo); dialog.Controls.Add(reset);
            dialog.Controls.Add(DashLabel("Выплату можно сверить с игрой и поправить. Вноси фактически поставленные фишки.",15,385,655,35,10,Muted));
            var returnButton=BoardButton("К столу рулетки",Slate,15,440,185,34);
            returnButton.Click+=(s,e)=>back();
            dialog.Controls.Add(returnButton);
            var walletButton=BoardButton("Фишки и ставки раунда",Slate,230,440,230,34);
            walletButton.Click+=(s,e)=>openWallet();
            dialog.Controls.Add(walletButton);
            bank.ValueChanged+=(s,e)=>{sessionBank=bank.Value;Save();};
            value.ValueChanged+=(s,e)=>{chipValue=value.Value;Save();};
            render();
    }


    void RefreshTimers()
    {
        long now = DateTime.UtcNow.Ticks;
        var ready = new List<string>();
        for (int i = 0; i < names.Length; i++)
        {
            if (countdown[i] == null) continue;
            if (deadlines[i] == 0) { countdown[i].Text = "—"; continue; }
            if (deadlines[i] <= now)
            {
                countdown[i].Text = "Пора забрать";
                if (!notified[i]) { ready.Add(names[i]); notified[i] = true; }
                if (i == 4)
                {
                    long interval = TimeSpan.FromMinutes(minutes[i]).Ticks;
                    deadlines[i] = now + interval - (now - deadlines[i]) % interval;
                    notified[i] = false;
                }
                continue;
            }
            var left = TimeSpan.FromSeconds(Math.Ceiling((deadlines[i] - now) / (double)TimeSpan.TicksPerSecond));
            countdown[i].Text = string.Format("{0:00}:{1:00}:{2:00}", (int)left.TotalHours, left.Minutes, left.Seconds);
        }
        for(int farm=0;farm<2;farm++)
            for(int table=0;table<6;table++)
            {
                long due=benchDue[farm,table];
                var button=benchClock[farm,table];
                if(due==0 || button==null) continue;
                if(due>now) button.Text=TimeSpan.FromSeconds(Math.Ceiling((due-now)/(double)TimeSpan.TicksPerSecond)).ToString(due-now>=TimeSpan.TicksPerHour ? @"h\:mm\:ss" : @"mm\:ss");
                else
                {
                    button.Text="Готов";
                    if(due>0){ready.Add("Ферма "+(farm+1)+" · стол "+(table+1));benchDue[farm,table]=-due;}
                }
            }
        if (ready.Count == 0) return;
        Save();
        PlayAlert();
        tray.ShowBalloonTip(10000, "ROB RUN • Пора забирать!", string.Join("\n", ready), ToolTipIcon.Warning);
    }

    string[] saved = new string[0];
    void LoadState()
    {
        try
        {
            if (!File.Exists(State)) return;
            saved = File.ReadAllLines(State);
            for (int i = 0; i < names.Length && i < saved.Length; i++)
            {
                var fields = saved[i].Split('|');
                if (fields.Length != 3) continue;
                decimal duration;
                if (decimal.TryParse(fields[0], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out duration) && duration >= 0.02m && duration <= 1440)
                    storedMinutes[i] = duration;
                long.TryParse(fields[1], out deadlines[i]);
                if (deadlines[i] < 0 || deadlines[i] > DateTime.MaxValue.Ticks) deadlines[i] = 0;
                notified[i] = fields[2] == "1";
            }
            if (saved.Length <= 6 && deadlines[3] > deadlines[0])
            {
                deadlines[0] = deadlines[3];
                notified[0] = notified[3];
            }
            deadlines[3] = 0; notified[3] = false; storedMinutes[3] = 0;
            if (saved.Length > 5)
                foreach (string value in saved[5].Split(',')) { int n; if (int.TryParse(value, out n) && n >= 0 && n <= 36) spins.Add(n); }
            for (int farm = 0; farm < 2 && saved.Length > 6 + farm; farm++)
            {
                var layout = saved[6+farm];
                if (layout.Length != 44) continue;
                farmBonus[farm] = layout[0] == '1';
                for (int table = 0; table < 6; table++)
                {
                    int module = layout[2+table]-'0';
                    if (module >= 0 && module < 8) modules[farm,table] = module;
                    for (int slot = 0; slot < 6; slot++)
                    {
                        int plant = layout[8+table*6+slot]-'0';
                        if (plant >= 0 && plant < 4) plants[farm,table,slot] = plant;
                    }
                }
            }
            for (int slot = 0; slot < 5 && saved.Length > 9 + slot; slot++)
            {
                var fields = saved[9+slot].Split(new[] {'|'},2);
                decimal rate;
                if (decimal.TryParse(fields[0],out rate) && rate >= 0 && rate <= 1000000000) businessRates[slot]=rate;
                if (fields.Length == 2) businessNames[slot]=fields[1];
            }
            for (int i = 0; i < spins.Count && saved.Length > 14+i; i++)
            {
                var fields = saved[14+i].Split('|');
                int covered;
                forecastChecks.Add(fields.Length >= 5 && int.TryParse(fields[1],out covered) && covered >= 1 && covered <= 37
                    ? saved[14+i] : "");
            }
        }
        catch (IOException) { MessageBox.Show("Не удалось прочитать сохранённые таймеры."); }
        catch (UnauthorizedAccessException) { MessageBox.Show("Нет доступа к сохранённым таймерам."); }
    }

    void Save()
    {
        if (loading) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var lines = Enumerable.Range(0,5).Select(i => ReadDuration(i).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + deadlines[i] + "|" + (notified[i] ? "1" : "0")).ToList();
            lines.Add(string.Join(",", spins));
            for (int farm = 0; farm < 2; farm++)
            {
                var layout = new System.Text.StringBuilder();
                layout.Append(farmBonus[farm] ? '1' : '0').Append('1');
                for (int table = 0; table < 6; table++) layout.Append(modules[farm,table]);
                for (int table = 0; table < 6; table++)
                    for (int slot = 0; slot < 6; slot++) layout.Append(plants[farm,table,slot]);
                lines.Add(layout.ToString());
            }
            lines.Add("");
            for (int slot = 0; slot < 5; slot++) lines.Add(businessRates[slot].ToString() + "|" +
                (businessNames[slot] ?? "").Replace("\r"," ").Replace("\n"," "));
            lines.AddRange(forecastChecks);
            File.WriteAllText(ExtraState,soundChoice+"|"+string.Join("|",benchDue.Cast<long>())+"|"+sessionBank+"|"+chipValue+
                "|"+string.Join("|",sessionNet.Select((net,index)=>net+"~"+(sessionWins[index]?"1":"0"))));
            File.WriteAllText(RoulettePreferences,ModeName + "|" + string.Join("|",planCorners));
            string temp = State + ".tmp";
            File.WriteAllLines(temp, lines);
            if (File.Exists(State)) File.Replace(temp, State, null); else File.Move(temp, State);
        }
        catch (IOException) { MessageBox.Show("Не удалось сохранить данные ROB RUN."); }
        catch (UnauthorizedAccessException) { MessageBox.Show("Нет доступа к папке сохранений ROB RUN."); }
    }
}

