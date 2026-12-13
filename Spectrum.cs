using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace FLImageScanner
{
    // Decorative waveforms are procedural. No project artwork is loaded for the preview.
    internal static class Spectrum
    {
        public static void Paint(Graphics g, Rectangle area, bool intro)
        {
            if (area.Width < 5 || area.Height < 5) return;
            var before = g.Save();
            g.SetClip(area, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float unit = g.DpiX / 96f;
            int w = area.Width, h = area.Height;
            g.TranslateTransform(area.X, area.Y);
            var glow = new RectangleF(w * (intro ? .025f : .06f), (intro ? .01f : -.44f) * h,
                w * (intro ? .95f : .94f), h * (intro ? .98f : 1.9f));
            using (var ellipse = new GraphicsPath())
            {
                ellipse.AddEllipse(glow);
                using (var gradient = new PathGradientBrush(ellipse))
                {
                    gradient.CenterColor = Color.FromArgb(intro ? 88 : 68, 121, 92, 225);
                    gradient.SurroundColors = new[] { Color.FromArgb(0, 97, 65, 219) };
                    g.FillPath(gradient, ellipse);
                }
            }
            for (int i = 1; i < 26; i++)
            {
                double t = i / 26.0;
                double fade = Math.Sin(Math.PI * t);
                int height = (int)(h * .36 * (1 - .34 * Math.Cos(t * 4 * Math.PI)));
                int step = Math.Max(6, (int)Math.Round(10 * unit));
                using (var brush = new SolidBrush(Color.FromArgb((int)(fade * (intro ? 38 : 44)), 192, 177, 255)))
                    for (int j = -height / step; j <= height / step; j++)
                        g.FillEllipse(brush, (float)(w * t), h / 2f + j * step, 1.4f * unit, 1.4f * unit);
            }

            // Two ribbons with independent phase and amplitude, tapering into the background.
            for (int band = 0; band < 2; band++)
            {
                int layers = band == 0 ? 27 : 16;
                for (int layer = 0; layer < layers; layer++)
                {
                    double u = layer / (layers - 1.0);
                    var points = new PointF[151];
                    for (int i = 0; i < points.Length; i++)
                    {
                        double t = i / (double)(points.Length-1);
                        double v = intro ? t * 1.48 : t;
                        double fade = Math.Pow(Math.Sin(Math.PI*t), .56);
                        double envelope = .36 + .64 * Math.Pow(Math.Sin((v + .075) * 2.28 * Math.PI), 2);
                        double phase = (v * 4.2 + u * .82 - .43) * Math.PI;
                        double y = band == 0
                            ? (.72 * Math.Sin(phase) + .26 * Math.Sin(phase * 1.48 + 1.8) + .40 * (u - .5))
                            : (.55 * Math.Cos(phase + 3 * u + .5) + .20 * Math.Sin(phase * 1.82));
                        points[i] = new PointF((float)(t*w), (float)(h * ((intro ? .5 : .46) + y*envelope*fade*(intro ? .32 : .39))));
                    }
                    int opacity = (int)((band == 0 ? 80 + 64 * u : 55 + 24 * u) * (intro ? .76 : 1));
                    var c = band == 0 ? Color.FromArgb(opacity, 137 + (int)(68 * u), 100 + (int)(89 * u), 255)
                        : Color.FromArgb(opacity, 113, 132, 255);
                    using (var glowBrush = new LinearGradientBrush(new Point(0,0), new Point(w,0), Color.Transparent, c))
                    {
                        var colors = new ColorBlend(5);
                        colors.Positions = new[] { 0f, .21f, .60f, .81f, 1f };
                        colors.Colors = new[] { Color.FromArgb(0,c), Color.FromArgb(intro ? opacity : opacity/3,c),
                            c, c, Color.FromArgb(0,c) };
                        glowBrush.InterpolationColors = colors;
                        using (var pen = new Pen(glowBrush, (layer == layers-1 ? 1.35f : .85f) * unit)) g.DrawLines(pen, points);
                    }
                }
            }
            g.Restore(before);
        }
    }
}
