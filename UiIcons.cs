using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace FLImageScanner
{
    internal static class UiIcons
    {
        // All glyphs share the same 24-unit grid, independent of the control's DPI.
        public static void Draw(Graphics g, string name, Rectangle bounds, Color color)
        {
            int size = Math.Min(bounds.Width, bounds.Height);
            if (size <= 0 || color.A == 0) return;

            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(bounds.X + (bounds.Width - size) / 2f, bounds.Y + (bounds.Height - size) / 2f);
                g.ScaleTransform(size / 24f, size / 24f);
                // Keep standard toolbar sizes above GDI+'s thin-line threshold.
                float stroke = size < 16 ? 2f : Math.Max(1.9f, 36.3f / size);
                using (var pen = new Pen(color, stroke))
                using (var fill = new SolidBrush(color))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    Paint(g, name, pen, fill);
                }
            }
            finally { g.Restore(state); }
        }

        public static void Instrument(Graphics g, string name, Rectangle bounds)
        {
            int size = Math.Min(bounds.Width, bounds.Height);
            if (size <= 0) return;
            bool harmor = string.Equals(name, "harmor", StringComparison.OrdinalIgnoreCase);
            if (!harmor && !string.Equals(name, "beepmap", StringComparison.OrdinalIgnoreCase))
            {
                Draw(g, "plugin", bounds, Color.FromArgb(189, 178, 250));
                return;
            }

            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(bounds.X + (bounds.Width - size) / 2f, bounds.Y + (bounds.Height - size) / 2f);
                g.ScaleTransform(size / 46f, size / 46f);
                Color start = harmor ? Color.FromArgb(83, 54, 43) : Color.FromArgb(36, 62, 84);
                Color end = harmor ? Color.FromArgb(48, 34, 35) : Color.FromArgb(29, 37, 58);
                Color edge = harmor ? Color.FromArgb(255, 177, 116) : Color.FromArgb(102, 192, 254);
                using (var tile = new GraphicsPath())
                using (var surface = new LinearGradientBrush(new Point(0, 0), new Point(28, 56), start, end))
                using (var rim = new Pen(Color.FromArgb(51, edge), 1))
                {
                    RoundRect(tile, 0.5f, 0.5f, 45, 45, 11.5f);
                    g.FillPath(surface, tile);
                    g.DrawPath(rim, tile);
                }
                if (harmor) Spectrum(g);
                else Pixels(g);
            }
            finally { g.Restore(state); }
        }

        private static readonly float[] SpectrumHeights = { 3, 8, 17, 10, 6, 14, 26, 19, 10, 6, 2 };

        private static void Spectrum(Graphics g)
        {
            using (var ramp = new LinearGradientBrush(new Point(12, 11), new Point(34, 35),
                Color.FromArgb(255, 217, 163), Color.FromArgb(255, 117, 67)))
            using (var pen = new Pen(ramp, 2.1f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                for (int i = 0; i < SpectrumHeights.Length; ++i)
                {
                    float half = SpectrumHeights[i] / 2f;
                    int x = 8 + 3 * i;
                    g.DrawLine(pen, x, 23 - half, x, 23 + half);
                }
            }
        }

        private static readonly byte[] PixelMap = {
            0, 1, 0, 0, 2, 4,
            0, 0, 1, 3, 5, 3,
            1, 0, 3, 5, 3, 0,
            0, 2, 5, 4, 1, 1,
            2, 4, 3, 1, 0, 2,
            4, 2, 1, 0, 1, 0
        };

        private static readonly Color[] PixelColors = {
            Color.FromArgb(48, 68, 95), Color.FromArgb(49, 85, 132), Color.FromArgb(53, 121, 204),
            Color.FromArgb(69, 157, 249), Color.FromArgb(92, 194, 255), Color.FromArgb(154, 232, 255)
        };

        private static void Pixels(Graphics g)
        {
            using (var square = new GraphicsPath())
            using (var pixel = new SolidBrush(PixelColors[0]))
            {
                for (int i = 0; i < PixelMap.Length; ++i)
                {
                    square.Reset();
                    RoundRect(square, 8.6f + 5 * (i % 6), 8.6f + 5 * (i / 6), 3.8f, 3.8f, 0.7f);
                    pixel.Color = PixelColors[PixelMap[i]];
                    g.FillPath(pixel, square);
                }
            }
        }

        private static void Paint(Graphics g, string name, Pen pen, Brush fill)
        {
            switch (name)
            {
                case "plus":
                    g.DrawLine(pen, 4, 12, 20, 12);
                    g.DrawLine(pen, 12, 4, 12, 20);
                    break;
                case "save":
                    using (var tray = new GraphicsPath())
                    {
                        tray.AddLine(3, 15, 3, 18);
                        tray.AddArc(3, 16, 4, 4, 180, -90);
                        tray.AddArc(17, 16, 4, 4, 90, -90);
                        tray.AddLine(21, 18, 21, 15);
                        g.DrawPath(pen, tray);
                    }
                    g.DrawLine(pen, 12, 3, 12, 15);
                    Lines(g, pen, 7, 10, 12, 15, 17, 10);
                    break;
                case "folder":
                    using (var folder = new GraphicsPath())
                    {
                        folder.AddArc(2, 4, 4, 4, 180, 90);
                        folder.AddLine(9, 4, 12, 7);
                        folder.AddArc(18, 7, 4, 4, 270, 90);
                        folder.AddArc(18, 15.5f, 4, 4, 0, 90);
                        folder.AddArc(2, 15.5f, 4, 4, 90, 90);
                        folder.CloseFigure();
                        g.DrawPath(pen, folder);
                    }
                    break;
                case "music":
                    Lines(g, pen, 9, 17.5f, 9, 5.5f, 20, 3, 20, 15);
                    g.DrawLine(pen, 9, 9, 20, 6.5f);
                    g.FillEllipse(fill, 2.5f, 14.75f, 7.5f, 6.5f);
                    g.FillEllipse(fill, 13.5f, 12.25f, 7.5f, 6.5f);
                    break;
                case "archive":
                    using (var page = new GraphicsPath())
                    {
                        page.AddArc(4, 2, 4, 4, 180, 90);
                        page.AddLine(14, 2, 20, 8);
                        page.AddArc(16, 18, 4, 4, 0, 90);
                        page.AddArc(4, 18, 4, 4, 90, 90);
                        page.CloseFigure();
                        g.DrawPath(pen, page);
                    }
                    Lines(g, pen, 14, 2, 14, 8, 20, 8);
                    for (int i = 0; i < 5; ++i)
                        g.FillRectangle(fill, 8 + 2 * (i % 2), 3 + 2 * i, 2, 2);
                    Box(g, pen, 8.5f, 14, 3, 4, 1);
                    break;
                case "image":
                    Box(g, pen, 3, 3, 18, 18, 3);
                    g.DrawEllipse(pen, 7, 7, 3.5f, 3.5f);
                    Lines(g, pen, 6, 21, 16.5f, 10.5f, 21, 15);
                    break;
                case "plugin":
                    g.DrawLine(pen, 12, 7, 16, 3);
                    g.DrawLine(pen, 17, 12, 21, 8);
                    g.DrawLine(pen, 9, 4, 20, 15);
                    using (var plug = new GraphicsPath())
                    {
                        plug.AddLine(10, 5, 6.5f, 8.5f);
                        plug.AddBezier(6.5f, 8.5f, 0.5f, 14.5f, 9.5f, 23.5f, 15.5f, 17.5f);
                        plug.AddLine(15.5f, 17.5f, 19, 14);
                        g.DrawPath(pen, plug);
                    }
                    g.DrawLine(pen, 6.5f, 17.5f, 3, 21);
                    break;
                case "trash":
                    g.DrawLine(pen, 3, 6, 21, 6);
                    Lines(g, pen, 9, 6, 9, 3, 15, 3, 15, 6);
                    Lines(g, pen, 5.5f, 6, 6.5f, 21, 17.5f, 21, 18.5f, 6);
                    g.DrawLine(pen, 10, 10, 10, 17);
                    g.DrawLine(pen, 14, 10, 14, 17);
                    break;
                case "copy":
                    Box(g, pen, 8.5f, 8.5f, 12.5f, 12.5f, 2.5f);
                    using (var back = new GraphicsPath())
                    {
                        back.AddArc(3, 11, 5, 5, 90, 90);
                        back.AddArc(3, 3, 5, 5, 180, 90);
                        back.AddArc(11, 3, 5, 5, 270, 90);
                        g.DrawPath(pen, back);
                    }
                    break;
                case "check":
                    pen.Width = 2.45f;
                    Lines(g, pen, 4, 12, 9.5f, 17.5f, 20, 6.5f);
                    break;
                case "alert":
                    using (var triangle = new GraphicsPath())
                    {
                        triangle.AddBezier(10.3f, 4.4f, 11, 3, 13, 3, 13.7f, 4.4f);
                        triangle.AddLine(13.7f, 4.4f, 21.5f, 18);
                        triangle.AddBezier(21.5f, 18, 22.3f, 19.5f, 21.5f, 21, 19.8f, 21);
                        triangle.AddLine(19.8f, 21, 4.2f, 21);
                        triangle.AddBezier(4.2f, 21, 2.5f, 21, 1.7f, 19.5f, 2.5f, 18);
                        triangle.CloseFigure();
                        g.DrawPath(pen, triangle);
                    }
                    g.DrawLine(pen, 12, 9.5f, 12, 13);
                    Dot(g, fill, 12, 17);
                    break;
                case "info":
                    g.DrawEllipse(pen, 2.5f, 2.5f, 19, 19);
                    Dot(g, fill, 12, 7.5f);
                    g.DrawLine(pen, 12, 11.5f, 12, 16.5f);
                    break;
                case "close":
                    g.DrawLine(pen, 5, 5, 19, 19);
                    g.DrawLine(pen, 5, 19, 19, 5);
                    break;
                case "right": Lines(g, pen, 9, 5, 16, 12, 9, 19); break;
                case "left": Lines(g, pen, 15, 5, 8, 12, 15, 19); break;
                case "list":
                    for (int y = 6; y <= 18; y += 6)
                    {
                        Dot(g, fill, 4, y);
                        g.DrawLine(pen, 9, y, 21, y);
                    }
                    break;
                case "shield":
                    using (var shield = new GraphicsPath())
                    {
                        shield.AddBezier(12, 2, 14, 3.5f, 17, 5, 20, 5.5f);
                        shield.AddLine(20, 5.5f, 20, 11);
                        shield.AddBezier(20, 11, 20, 16, 17, 20, 12, 22);
                        shield.AddBezier(12, 22, 7, 20, 4, 16, 4, 11);
                        shield.AddLine(4, 11, 4, 5.5f);
                        shield.AddBezier(4, 5.5f, 7, 5, 10, 3.5f, 12, 2);
                        shield.CloseFigure();
                        g.DrawPath(pen, shield);
                    }
                    Lines(g, pen, 8.5f, 12, 11, 14.5f, 15.5f, 10);
                    break;
                case "clock":
                    g.DrawEllipse(pen, 2.5f, 2.5f, 19, 19);
                    Lines(g, pen, 12, 6.5f, 12, 12, 16, 14.5f);
                    break;
            }
        }

        private static void Dot(Graphics g, Brush fill, float x, float y)
        {
            g.FillEllipse(fill, x - 1.3f, y - 1.3f, 2.6f, 2.6f);
        }

        private static void Lines(Graphics g, Pen pen, params float[] xy)
        {
            var points = new PointF[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new PointF(xy[i * 2], xy[i * 2 + 1]);
            g.DrawLines(pen, points);
        }

        private static void Box(Graphics g, Pen pen, float x, float y, float w, float h, float radius)
        {
            using (var path = new GraphicsPath())
            {
                RoundRect(path, x, y, w, h, radius);
                g.DrawPath(pen, path);
            }
        }

        private static void RoundRect(GraphicsPath path, float x, float y, float w, float h, float radius)
        {
            float d = radius * 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
        }
    }
}
