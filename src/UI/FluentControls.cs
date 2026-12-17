using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Shared WinForms controls, appearance, and responsive layout.
partial class RobRunDesk : Form
{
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
    Label DashLabel(string title, int x, int y, int width, int height, int size, Color color)
    {
        var label = BoardLabel(title,x,y,width,height);
        label.Font = new Font(Font.FontFamily,size,size >= 12 ? FontStyle.Bold : FontStyle.Regular);
        label.ForeColor = color;
        label.BackColor = Color.Transparent;
        return label;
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
}
