using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Scratchpad
{
    /// A small yellow note with three lines. Drawn in code so the tray icon is crisp at any
    /// DPI, and exported to an .ico at build time for the exe icon.
    static class IconArt
    {
        public static Bitmap Render(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                bool smooth = size >= 24;
                g.SmoothingMode = smooth ? SmoothingMode.AntiAlias : SmoothingMode.None;
                float s = size / 16f;

                var body = new RectangleF(2 * s, 1 * s, 12 * s - 1, 14 * s - 1);
                using (GraphicsPath path = RoundedRect(body, smooth ? 2.5f * s : 0))
                using (var fill = new SolidBrush(Color.FromArgb(0xF2, 0xC9, 0x4C)))
                using (var edge = new Pen(Color.FromArgb(0x8A, 0x66, 0x14), Math.Max(1f, 0.75f * s)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(edge, path);
                }
                // Lines snapped to whole pixels so they stay sharp at every size.
                g.SmoothingMode = SmoothingMode.None;
                using (var ink = new Pen(Color.FromArgb(0x3A, 0x3A, 0x3A), (float)Math.Max(1, Math.Round(s))))
                {
                    float x0 = (float)Math.Round(5 * s), x1 = (float)Math.Round(11 * s) - 1;
                    for (int i = 0; i < 3; i++)
                    {
                        float y = (float)Math.Round((5 + 3 * i) * s);
                        g.DrawLine(ink, x0, y, x1, y);
                    }
                }
            }
            return bmp;
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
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
