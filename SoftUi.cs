using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FLImageScanner
{
    // Sizes in the layout and paint routines are specified at 96 DPI.
    internal static class Studio
    {
        internal static readonly Color Canvas = Hex(0x151619);
        internal static readonly Color Panel = Hex(0x202126);
        internal static readonly Color Line = Hex(0x35363d);
        internal static readonly Color Ink = Hex(0xf3f3f7);
        internal static readonly Color Muted = Hex(0xb1b2bf);
        internal static readonly Color Violet = Hex(0xbbaaff);
        internal static readonly Color Red = Hex(0xff818b);
        internal static readonly Color Green = Hex(0x61dcac);
        internal static readonly Color Amber = Hex(0xffc67a);
        internal static readonly Font Body = Face(10.5f);
        internal static readonly Font BodyStrong = Face(10.5f, true);
        internal static readonly Font Small = Face(9.75f);
        internal static readonly Font SmallStrong = Face(9.75f, true);
        internal static readonly Font Title = Face(13f, true);
        internal static readonly Font Brand = Face(15f, true);
        internal static readonly Font Large = Face(21f, true);
        internal static readonly Font Medium = Face(17f, true);
        internal static readonly Font Mini = Face(9f, true);
        internal const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.PreserveGraphicsClipping;

        internal static Color Hex(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }
        internal static Font Face(float pt, bool strong = false)
        {
            return new Font(strong ? "Segoe UI Semibold" : "Segoe UI", pt, FontStyle.Regular, GraphicsUnit.Point);
        }
        internal static int Measure(string text, Font font)
        {
            using (var dc = Graphics.FromHwnd(IntPtr.Zero))
                return TextRenderer.MeasureText(dc, text, font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        internal static void Text(Graphics g, string text, Font font, Color ink, Rectangle area,
            TextFormatFlags align = TextFormatFlags.Left)
        {
            if (area.Width > 0 && area.Height > 0 && !string.IsNullOrEmpty(text))
                TextRenderer.DrawText(g, text, font, area, ink, Flags | align);
        }

        internal static GraphicsPath Shape(RectangleF b, float radius)
        {
            float d = Math.Max(1, Math.Min(2 * radius, Math.Min(b.Width, b.Height)));
            var p = new GraphicsPath();
            p.AddArc(b.Left, b.Top, d, d, 180, 90);
            p.AddArc(b.Right - d, b.Top, d, d, 270, 90);
            p.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
            p.AddArc(b.Left, b.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static void Box(Graphics g, Rectangle area, int r, Color fill, Color edge,
            Color bottom = default(Color), float weight = 1)
        {
            if (area.Width < 3 || area.Height < 3) return;
            SmoothingMode before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var inset = new RectangleF(area.X + weight / 2, area.Y + weight / 2, area.Width - weight - 1, area.Height - weight - 1);
            using (var path = Shape(inset, r))
            using (Brush brush = bottom.IsEmpty ? (Brush)new SolidBrush(fill) : new LinearGradientBrush(area, fill, bottom, 90f))
            {
                if (fill.A != 0) g.FillPath(brush, path);
                if (edge.A != 0)
                    using (var pen = new Pen(edge, weight)) g.DrawPath(pen, path);
            }
            g.SmoothingMode = before;
        }

        internal static void Divider(Graphics g, int left, int right, int y)
        {
            using (var p = new Pen(Line)) g.DrawLine(p, left, y, right, y);
        }

        internal static void Dot(Graphics g, int cx, int cy, int size, Color ink)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var s = new SolidBrush(ink)) g.FillEllipse(s, cx-size/2f, cy-size/2f, size, size);
            g.SmoothingMode = mode;
        }
    }

    internal enum CommandStyle { Primary, Secondary, Link, Tab }

    internal sealed class StudioButton : Button
    {
        public string Symbol;
        public CommandStyle Kind;
        public bool Active;
        private bool hot, pressed;
        private readonly float scale;
        private int P(int value) { return (int)Math.Round(value * scale); }

        public StudioButton(string text, string symbol, CommandStyle kind, float factor)
        {
            scale = factor;
            Text = text;
            AccessibleName = text;
            Symbol = symbol;
            Kind = kind;
            Cursor = Cursors.Hand;
            Font = Studio.BodyStrong;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Studio.Canvas;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; base.OnMouseCaptureChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            bool on = Enabled && hot;
            bool down = on && pressed;
            bool primary = Kind == CommandStyle.Primary;
            bool tab = Kind == CommandStyle.Tab;
            Color ink = Studio.Ink;
            var b = ClientRectangle;
            if (primary && Enabled)
            {
                Color top = Studio.Hex(down ? 0x9f8ae9 : on ? 0xd4caff : 0xc5b6ff);
                Color bottom = Studio.Hex(down ? 0xb39efa : on ? 0xb7a4ff : 0xab95fa);
                Studio.Box(g, b, P(11), top, Studio.Hex(0xd0c4ff), bottom);
                ink = Studio.Hex(0x211a38);
            }
            else if (Kind == CommandStyle.Secondary || primary)
            {
                Studio.Box(g, b, P(10), Studio.Hex(down ? 0x24242d : on ? 0x3e3e4b : 0x303137),
                    Studio.Hex(on ? 0x686877 : 0x484951), Studio.Hex(on ? 0x35353e : 0x28292f));
            }
            else
            {
                ink = tab && Active ? Studio.Violet : on ? Studio.Ink : Studio.Muted;
                if (on && !tab)
                    Studio.Box(g, b, P(9), Studio.Hex(down ? 0x30303b : 0x35353e), Color.Empty);
            }
            if (!Enabled) ink = Studio.Hex(0x888996);

            int glyph = string.IsNullOrEmpty(Symbol) ? 0 : P(primary ? 20 : 17);
            int gap = glyph > 0 && Text.Length > 0 ? P(8) : 0;
            int words = Studio.Measure(Text, Font);
            int x = Math.Max(P(2), (Width - words - gap - glyph) / 2);
            int mid = Height / 2 + (down ? P(1) : 0);
            if (glyph > 0) UiIcons.Draw(g, Symbol, new Rectangle(x, mid - glyph / 2, glyph, glyph), ink);
            if (Text.Length > 0)
            {
                int start = x + glyph + gap;
                Studio.Text(g, Text, Font, ink, new Rectangle(start, mid - Height / 2, Width - start, Height));
            }
            if (tab) Studio.Divider(g, 0, Width, Height-1);
            if (tab && Active)
            {
                using (var brush = new SolidBrush(Studio.Violet))
                    g.FillRectangle(brush, Math.Max(0, x - P(3)), Height - P(3), Width - 2 * x + P(6), P(3));
            }
            if (Focused && ShowFocusCues)
                Studio.Box(g, Rectangle.Inflate(b, -P(3), -P(3)), P(8), Color.Empty, primary ? ink : Studio.Violet);
        }
    }

    internal sealed class ModeCard : RadioButton
    {
        private readonly string icon;
        private readonly float scale;
        private bool hot;
        public string Note;
        private int P(int value) { return (int)Math.Round(value * scale); }

        public ModeCard(string title, string symbol, string note, string description, float factor)
        {
            scale = factor;
            Text = title;
            Note = note;
            icon = symbol;
            AccessibleName = title;
            AccessibleDescription = description;
            Cursor = Cursors.Hand;
            Font = Studio.BodyStrong;
            BackColor = Studio.Panel;
            AutoSize = false;
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            bool over = hot && Enabled;
            Color fill = Studio.Hex(Checked ? (over ? 0x39344f : 0x302d42) : (over ? 0x303138 : 0x26272d));
            Color border = Checked ? Studio.Hex(over ? 0xccbeff : 0xa690fb) : Studio.Hex(over ? 0x62636b : 0x414249);
            Color accent = Checked ? Studio.Violet : Studio.Muted;
            Studio.Box(g, ClientRectangle, P(12), fill, border, Color.Empty, Math.Max(1, scale * (Checked ? 1.3f : 1f)));
            bool small = Width < P(287);
            int mid = Height / 2;
            int left = P(small ? 13 : 16);
            int x = left + P(small ? 30 : 36);
            int ty = mid - P(12);
            UiIcons.Draw(g, icon, new Rectangle(left, mid - P(11), P(22), P(22)), accent);
            Studio.Text(g, Text, Font, Enabled ? Studio.Ink : Studio.Muted, new Rectangle(x, ty - P(12), Width - x - P(34), P(24)));
            Studio.Text(g, Note, Studio.Small, Studio.Muted, new Rectangle(x, ty + P(12), Width - x - P(30), P(22)));
            int cx = Width - left - P(8);
            Studio.Dot(g, cx, mid, P(17), Checked ? accent : Studio.Hex(0x737481));
            Studio.Dot(g, cx, mid, P(14), fill);
            if (Checked) Studio.Dot(g, cx, mid, P(9), accent);
            if (Focused && ShowFocusCues)
                Studio.Box(g, Rectangle.Inflate(ClientRectangle, -P(4), -P(4)), P(8), Color.Empty, Studio.Violet);
        }
    }
}
