using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace FLImageScanner
{
    internal static class ImportArt
    {
        // The sheets share one outline. Position and scale them in a 220 x 156 view.
        public static void Draw(Graphics g, Rectangle bounds)
        {
            float scale = Math.Min(bounds.Width / 220f, bounds.Height / 156f);
            if (scale <= 0) return;
            GraphicsState original = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
                g.ScaleTransform(scale, scale);
                Sheet(g, -50, 3, -18, .85f, false);
                Sheet(g, 50, 3, 18, .85f, false);
                Sheet(g, 0, -5, -5, 1f, true);
            }
            finally { g.Restore(original); }
        }

        private static void Sheet(Graphics g, int x, int y, int angle, float size, bool front)
        {
            GraphicsState saved = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angle);
            g.ScaleTransform(size, size);
            g.TranslateTransform(-45, -57);

            using (var outline = new GraphicsPath())
            {
                outline.AddArc(0, 0, 20, 20, 180, 90);
                float fold = front ? 28 : 17;
                outline.AddBezier(87 - fold, 0, 90 - fold, 0, 91 - fold, .5f, 93 - fold, 2.5f);
                outline.AddLine(93 - fold, 2.5f, 87.5f, fold - 3);
                outline.AddBezier(87.5f, fold - 3, 89.5f, fold - 1, 90, fold, 90, fold + 3);
                outline.AddArc(70, 94, 20, 20, 0, 90);
                outline.AddArc(0, 94, 20, 20, 90, 90);
                outline.CloseFigure();
                Shadow(g, outline, 6, front ? 18 : 10);
                g.TranslateTransform(0, 2);
                using (var edge = new SolidBrush(front ? Color.FromArgb(103, 90, 170) : Color.FromArgb(35, 35, 50)))
                    g.FillPath(edge, outline);
                g.TranslateTransform(0, -2);

                Color top = front ? Color.FromArgb(233, 228, 255) : Color.FromArgb(100, 100, 119);
                Color bottom = front ? Color.FromArgb(155, 136, 244) : Color.FromArgb(43, 42, 59);
                using (var fill = new LinearGradientBrush(new Point(10, -10), new Point(64, 126), top, bottom))
                using (var rim = new LinearGradientBrush(new Point(10, -10), new Point(64, 126),
                    Color.FromArgb(front ? 225 : 98, Color.White), Color.FromArgb(35, Color.White)))
                using (var stroke = new Pen(rim, 1))
                {
                    g.FillPath(fill, outline);
                    g.DrawPath(stroke, outline);
                }
                g.SetClip(outline, CombineMode.Intersect);
                GraphicsState corner = g.Save();
                g.TranslateTransform(90 - fold, 0);
                g.ScaleTransform(fold / 28f, fold / 28f);
                Fold(g, front);
                g.Restore(corner);
                if (front) Waveform(g);
                else if (x < 0) Note(g);
                else Zipper(g);
            }
            g.Restore(saved);
        }

        private static void Shadow(Graphics g, GraphicsPath shape, float offset, int width)
        {
            g.TranslateTransform(0, offset);
            for (int i = 1; i <= 6; ++i)
            {
                using (var pen = new Pen(Color.FromArgb(29 - i * 4, 10, 8, 26), width * i / 6f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, shape);
                }
            }
            g.TranslateTransform(0, -offset);
        }

        private static void Fold(Graphics g, bool front)
        {
            using (var corner = new GraphicsPath())
            {
                corner.AddBezier(-4, 0, -1, 0, 0, 2, 0, 5);
                corner.AddArc(0, 8, 20, 20, 180, -90);
                corner.AddBezier(23, 28, 26, 28, 28, 29, 28, 32);
                corner.AddLine(28, 32, 28, 0);
                corner.CloseFigure();
                Shadow(g, corner, 1, 7);
                Color lower = front ? Color.FromArgb(255, 253, 255) : Color.FromArgb(151, 150, 177);
                Color upper = front ? Color.FromArgb(199, 187, 246) : Color.FromArgb(81, 81, 106);
                using (var fill = new LinearGradientBrush(new Point(2, 28), new Point(28, 0), lower, upper))
                    g.FillPath(fill, corner);
            }
        }

        private static void Waveform(Graphics g)
        {
            float[] heights = { 4, 12, 22, 10, 5 };
            using (var stroke = new Pen(Color.FromArgb(46, 40, 79), 5.5f))
            using (var gleam = new Pen(Color.FromArgb(96, Color.White), 5.5f))
            {
                stroke.StartCap = stroke.EndCap = LineCap.Round;
                gleam.StartCap = gleam.EndCap = LineCap.Round;
                for (int i = 0; i < heights.Length; i++)
                {
                    float x = 25 + 10 * i;
                    g.DrawLine(gleam, x, 63 - heights[i], x, 63 + heights[i]);
                    g.DrawLine(stroke, x, 62 - heights[i], x, 62 + heights[i]);
                }
            }
        }

        private static void Note(Graphics g)
        {
            using (var silver = new SolidBrush(Color.FromArgb(186, 185, 213)))
            using (var pen = new Pen(silver, 3))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] { new Point(21, 68), new Point(21, 47), new Point(39, 43), new Point(39, 64) });
                g.DrawLine(pen, 21, 52, 39, 48);
                g.FillEllipse(silver, 11, 64, 11.5f, 9);
                g.FillEllipse(silver, 29, 60, 11.5f, 9);
            }
        }

        private static void Zipper(Graphics g)
        {
            using (var silver = new SolidBrush(Color.FromArgb(183, 181, 208)))
            using (var pen = new Pen(silver, 3))
            {
                for (int i = 0; i < 10; i++)
                    g.FillRectangle(silver, 56 + 5 * (i % 2), i * 5, 5, 5);
                pen.LineJoin = LineJoin.Round;
                g.DrawPolygon(pen, new[] { new Point(57, 54), new Point(65, 54), new Point(67, 69), new Point(55, 69) });
                g.DrawLine(pen, 56, 63, 66, 63);
            }
        }
    }
}
