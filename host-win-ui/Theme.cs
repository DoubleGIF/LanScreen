using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LanScreen
{
    /// <summary>全局配色与绘图小工具。</summary>
    internal static class T
    {
        public static readonly Color Bg      = Color.FromArgb(13, 15, 20);
        public static readonly Color CardBg  = Color.FromArgb(22, 25, 32);
        public static readonly Color CardHi  = Color.FromArgb(31, 36, 46);
        public static readonly Color Line    = Color.FromArgb(38, 43, 54);
        public static readonly Color Text    = Color.FromArgb(234, 238, 246);
        public static readonly Color Muted   = Color.FromArgb(140, 149, 168);
        public static readonly Color Faint   = Color.FromArgb(98, 107, 124);
        public static readonly Color Accent  = Color.FromArgb(74, 134, 255);
        public static readonly Color Accent2 = Color.FromArgb(120, 166, 255);
        public static readonly Color Green   = Color.FromArgb(52, 211, 153);
        public static readonly Color Red     = Color.FromArgb(248, 113, 113);
        public static readonly Color Amber   = Color.FromArgb(250, 191, 70);

        public static Font Sans(float pt, FontStyle st)
        {
            return new Font("Segoe UI", pt, st, GraphicsUnit.Point);
        }

        public static Font Mono(float pt)
        {
            return new Font("Consolas", pt, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, flags);
        }

        public const TextFormatFlags LeftMid = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                              TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                              TextFormatFlags.NoPadding;
    }

    /// <summary>圆角卡片容器。</summary>
    internal class Card : Panel
    {
        public int Radius = 14;

        public Card()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = T.Round(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(T.CardBg)) g.FillPath(b, path);
                using (Pen pen = new Pen(T.Line)) g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>状态胶囊：圆点 + 文字。</summary>
    internal class Pill : Control
    {
        private Color dot = T.Faint;
        private string caption = "未启动";

        public Pill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.Bg;
            Font = T.Sans(9f, FontStyle.Regular);
        }

        public Color Dot
        {
            get { return dot; }
            set { dot = value; Invalidate(); }
        }

        public string Caption
        {
            get { return caption; }
            set { caption = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = T.Round(r, Height / 2))
            {
                using (SolidBrush b = new SolidBrush(T.CardHi)) g.FillPath(b, p);
                using (Pen pen = new Pen(T.Line)) g.DrawPath(pen, p);
            }
            int cy = Height / 2;
            using (SolidBrush b = new SolidBrush(dot)) g.FillEllipse(b, 12, cy - 3, 6, 6);
            T.DrawText(g, caption, Font, new Rectangle(24, 0, Width - 32, Height), T.Text, T.LeftMid);
        }
    }

    internal enum BtnKind { Primary, Ghost }

    /// <summary>扁平圆角按钮。</summary>
    internal class RButton : Control
    {
        private bool hover, down;
        public BtnKind Kind = BtnKind.Primary;

        public RButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.Bg;
            Font = T.Sans(10.5f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            Height = 46;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill;
            Color border;
            Color fg;

            if (!Enabled)
            {
                fill = T.CardHi;
                border = T.Line;
                fg = T.Faint;
            }
            else if (Kind == BtnKind.Primary)
            {
                fill = down ? Color.FromArgb(58, 108, 210) : (hover ? T.Accent2 : T.Accent);
                border = fill;
                fg = Color.White;
            }
            else
            {
                fill = down ? Color.FromArgb(38, 44, 56) : (hover ? T.CardHi : T.CardBg);
                border = T.Line;
                fg = hover ? T.Text : T.Muted;
            }

            using (GraphicsPath p = T.Round(r, 11))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(border)) g.DrawPath(pen, p);
            }
            T.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg, T.Center);
        }
    }

    /// <summary>分段选择器（镜像 / 扩展）。</summary>
    internal class Segmented : Control
    {
        private string[] options = new string[0];
        private int selected;
        private int hoverIndex = -1;

        public event EventHandler Changed;

        public Segmented()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.CardBg;
            Font = T.Sans(9.75f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            Height = 42;
        }

        public string[] Options
        {
            get { return options; }
            set { options = value; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0) value = 0;
                if (value != selected)
                {
                    selected = value;
                    Invalidate();
                    if (Changed != null) Changed(this, EventArgs.Empty);
                }
            }
        }

        private int IndexAt(Point p)
        {
            if (options.Length == 0) return -1;
            int seg = Width / options.Length;
            int i = p.X / Math.Max(1, seg);
            if (i < 0) i = 0;
            if (i >= options.Length) i = options.Length - 1;
            return i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i != hoverIndex) { hoverIndex = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i >= 0) SelectedIndex = i;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = T.Round(track, 11))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(16, 18, 24))) g.FillPath(b, p);
                using (Pen pen = new Pen(T.Line)) g.DrawPath(pen, p);
            }
            if (options.Length == 0) return;
            int seg = Width / options.Length;
            for (int i = 0; i < options.Length; i++)
            {
                Rectangle cell = new Rectangle(i * seg + 3, 3, seg - 6, Height - 7);
                if (i == selected)
                {
                    using (GraphicsPath p = T.Round(cell, 9))
                    {
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(45, 66, 104))) g.FillPath(b, p);
                        using (Pen pen = new Pen(Color.FromArgb(74, 134, 255))) g.DrawPath(pen, p);
                    }
                }
                else if (i == hoverIndex)
                {
                    using (GraphicsPath p = T.Round(cell, 9))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 34, 43))) g.FillPath(b, p);
                }
                Color fg = i == selected ? Color.White : T.Muted;
                T.DrawText(g, options[i], Font, cell, fg, T.Center);
            }
        }
    }

    /// <summary>暗色下拉框。</summary>
    internal class Dropdown : Control
    {
        private string[] items = new string[0];
        private int selected;
        private bool hover;
        private bool open;

        public event EventHandler Changed;

        public Dropdown()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.CardBg;
            Font = T.Sans(9.5f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            Height = 38;
        }

        public string[] Items
        {
            get { return items; }
            set
            {
                items = value ?? new string[0];
                if (selected >= items.Length) selected = Math.Max(0, items.Length - 1);
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0) value = 0;
                if (value > items.Length - 1) value = Math.Max(0, items.Length - 1);
                if (value != selected) { selected = value; Invalidate(); }
            }
        }

        public string SelectedText
        {
            get { return selected >= 0 && selected < items.Length ? items[selected] : ""; }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!Enabled || items.Length == 0) return;
            ShowMenu();
        }

        private void ShowMenu()
        {
            open = true;
            Invalidate();
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Font = T.Sans(9.5f, FontStyle.Regular);
            menu.BackColor = T.CardHi;

            int old = selected;
            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                ToolStripMenuItem it = new ToolStripMenuItem(items[i]);
                it.ForeColor = i == selected ? T.Accent2 : T.Text;
                it.BackColor = T.CardHi;
                it.Click += delegate
                {
                    SelectedIndex = idx;
                    Invalidate();
                    if (Changed != null) Changed(this, EventArgs.Empty);
                };
                menu.Items.Add(it);
            }
            menu.Closed += delegate
            {
                open = false;
                Invalidate();
            };
            menu.Show(this, new Point(0, Height + 4));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = !Enabled ? T.CardBg : (hover || open ? T.CardHi : Color.FromArgb(18, 21, 28));
            using (GraphicsPath p = T.Round(r, 9))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(open ? T.Accent : T.Line)) g.DrawPath(pen, p);
            }
            Color fg = Enabled ? T.Text : T.Faint;
            T.DrawText(g, SelectedText, Font, new Rectangle(12, 0, Width - 36, Height), fg, T.LeftMid);

            // 右侧小箭头
            int cx = Width - 18, cy = Height / 2;
            using (Pen pen = new Pen(fg, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - 4, cy - 2, cx, cy + 2);
                g.DrawLine(pen, cx, cy + 2, cx + 4, cy - 2);
            }
        }
    }

    internal class DarkMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Color.FromArgb(45, 66, 104); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(45, 66, 104); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(45, 66, 104); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(45, 66, 104); } }
        public override Color ToolStripDropDownBackground { get { return T.CardHi; } }
        public override Color ImageMarginGradientBegin { get { return T.CardHi; } }
        public override Color ImageMarginGradientMiddle { get { return T.CardHi; } }
        public override Color ImageMarginGradientEnd { get { return T.CardHi; } }
        public override Color MenuBorder { get { return T.Line; } }
    }

    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { }
    }
}
