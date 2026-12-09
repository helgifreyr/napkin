using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Napkin
{
    /// A crumpled-then-flattened paper napkin with blue ballpoint doodles.
    /// Drawn in code so the tray icon is crisp at any DPI; exported to an .ico at build time.
    static class IconArt
    {
        static readonly Color Paper = Color.FromArgb(0xF4, 0xF2, 0xEA);
        static readonly Color PaperEdge = Color.FromArgb(0x6E, 0x6C, 0x64);
        static readonly Color Crease = Color.FromArgb(45, 0x60, 0x5C, 0x50);
        static readonly Color Ink = Color.FromArgb(0x2F, 0x5F, 0xD0);

        static PointF P(float x, float y) { return new PointF(x, y); }

        // Wavy outline (clockwise) and the interior crease points, on a 32x32 grid.
        static readonly PointF[] Outline = {
            P(3.5f,4), P(9,2.8f), P(15,4), P(21,2.6f), P(28.5f,4.2f), P(27.6f,10), P(29.2f,16), P(27.8f,22), P(28.6f,28.4f),
            P(22,27.4f), P(16,29.2f), P(10,27.8f), P(3.2f,28.8f), P(4.4f,22), P(2.8f,16), P(4.2f,10)
        };
        static readonly PointF[] Inner = { P(10,10), P(20,9), P(16,16), P(10,21), P(22,21) };

        /// Draws on a 32x32 grid, scaled to the requested size. Detail drops out as it shrinks.
        public static Bitmap Render(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float s = size / 32f;
                g.ScaleTransform(s, s);
                float px = 1f / s;
                bool small = size <= 24, detail = size >= 64;
                float edgeW = detail ? Math.Max(1.2f * px, 0.8f) : Math.Max(1.2f * px, 1.4f);

                var sheet = new GraphicsPath();
                sheet.AddPolygon(Outline);
                g.SetClip(sheet);
                using (var fill = new SolidBrush(Paper)) g.FillPath(fill, sheet);

                // Faceted shading: each outline edge fans to its nearest crease point, plus the inner triangles.
                var rnd = new Random(3); // fixed seed: same crumple every build
                for (int i = 0; i < Outline.Length; i++)
                {
                    PointF a = Outline[i], b = Outline[(i + 1) % Outline.Length];
                    Facet(g, rnd, a, b, Nearest(P((a.X + b.X) / 2, (a.Y + b.Y) / 2)));
                }
                for (int i = 0; i < Inner.Length; i++)
                    for (int j = i + 1; j < Inner.Length; j++)
                        for (int k = j + 1; k < Inner.Length; k++)
                            if (Near(Inner[i], Inner[j]) && Near(Inner[j], Inner[k]) && Near(Inner[i], Inner[k]))
                                Facet(g, rnd, Inner[i], Inner[j], Inner[k]);

                if (!small)
                    using (var crease = new Pen(Crease, Math.Max(px, 0.5f)))
                    {
                        foreach (PointF q in Inner)
                            for (int i = 0; i < Outline.Length; i += 2)
                                if (Dist(q, Outline[i]) < 9.5f) g.DrawLine(crease, q, Outline[i]);
                        for (int i = 0; i < Inner.Length; i++)
                            for (int j = i + 1; j < Inner.Length; j++)
                                if (Near(Inner[i], Inner[j])) g.DrawLine(crease, Inner[i], Inner[j]);
                    }

                float inkW = small ? Math.Max(1.1f * px, 1.3f) : detail ? Math.Max(px, 0.62f) : Math.Max(px, 0.95f);
                using (var ink = new Pen(Ink, inkW) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var dot = new SolidBrush(Ink))
                {
                    if (small)
                    {
                        g.DrawBezier(ink, 7, 11, 9.5f, 6.5f, 11.5f, 15, 14.5f, 10);
                        g.DrawEllipse(ink, 18.5f, 7.5f, 6, 6);
                        g.DrawLine(ink, 7.5f, 18, 24, 18);
                        g.DrawLine(ink, 7.5f, 23, 17, 23);
                    }
                    else
                    {
                        // wave
                        g.DrawBezier(ink, 6.5f, 10, 8, 6.5f, 9.5f, 13, 11, 9.5f);
                        g.DrawBezier(ink, 11, 9.5f, 12, 7, 13, 12, 14.5f, 9);
                        // circled dot with an arrow pointing at it
                        g.DrawEllipse(ink, 19, 6.5f, 5.5f, 5.5f);
                        g.FillEllipse(dot, 21, 8.5f, 1.6f, 1.6f);
                        g.DrawLine(ink, 16, 15, 19.3f, 11.8f);
                        g.DrawLines(ink, new[] { P(17.3f, 11.9f), P(19.3f, 11.8f), P(19.2f, 13.8f) });
                        // scribbled lines
                        g.DrawBezier(ink, 6.5f, 17, 9, 16.4f, 12, 17.6f, 14.5f, 16.8f);
                        if (detail) g.DrawBezier(ink, 6.5f, 20.5f, 8, 20, 10, 21, 11.5f, 20.4f);
                        Spiral(g, ink, 21.5f, 21.5f, 3.6f);
                        if (detail)
                        {
                            // tiny graph
                            g.DrawLines(ink, new[] { P(6.5f, 22.5f), P(6.5f, 25.5f), P(14, 25.5f) });
                            g.DrawBezier(ink, 7, 25, 9, 24.8f, 11, 23.2f, 13.5f, 22.6f);
                        }
                        else g.DrawBezier(ink, 6.5f, 22, 8.5f, 21.4f, 10.5f, 22.4f, 12.5f, 21.8f);
                    }
                }
                g.ResetClip();
                using (var edge = new Pen(PaperEdge, edgeW) { LineJoin = LineJoin.Round }) g.DrawPath(edge, sheet);
            }
            return bmp;
        }

        static void Facet(Graphics g, Random rnd, PointF a, PointF b, PointF c)
        {
            int d = (int)((rnd.NextDouble() * 2 - 1) * 16);
            using (var br = new SolidBrush(Color.FromArgb(Clamp(Paper.R + d), Clamp(Paper.G + d), Clamp(Paper.B + d - 2))))
                g.FillPolygon(br, new[] { a, b, c });
        }

        static void Spiral(Graphics g, Pen p, float cx, float cy, float r)
        {
            var pts = new PointF[40];
            for (int i = 0; i < pts.Length; i++)
            {
                double t = i / (double)(pts.Length - 1), a = t * Math.PI * 4.2, rr = r * (0.12 + 0.88 * t);
                pts[i] = P(cx + (float)(Math.Cos(a) * rr), cy + (float)(Math.Sin(a) * rr));
            }
            g.DrawCurve(p, pts, 0.4f);
        }

        static int Clamp(int x) { return Math.Max(0, Math.Min(255, x)); }
        static float Dist(PointF a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        static bool Near(PointF a, PointF b) { return Dist(a, b) < 12.5f; }
        static PointF Nearest(PointF m)
        {
            PointF best = Inner[0];
            foreach (PointF q in Inner) if (Dist(q, m) < Dist(best, m)) best = q;
            return best;
        }

        public static Icon CreateIcon(int size)
        {
            using (Bitmap b = Render(size))
                return Icon.FromHandle(b.GetHicon());
        }

        /// Multi-resolution .ico with PNG-compressed frames.
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
            var frames = new List<byte[]>();
            foreach (int sz in sizes)
                using (Bitmap b = Render(sz))
                using (var ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    frames.Add(ms.ToArray());
                }

            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(frames[i].Length); w.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (byte[] f in frames) w.Write(f);
            }
        }
    }
}
