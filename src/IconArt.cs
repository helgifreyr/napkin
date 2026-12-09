using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Napkin
{
    /// A paper napkin with blue scribbles, a folded corner and a coffee ring.
    /// Drawn in code so the tray icon is crisp at any DPI; exported to an .ico at build time.
    static class IconArt
    {
        static readonly Color Paper = Color.FromArgb(0xFB, 0xFA, 0xF5);
        static readonly Color PaperFold = Color.FromArgb(0xDD, 0xDB, 0xD0);
        static readonly Color PaperEdge = Color.FromArgb(0x7A, 0x7A, 0x72);
        static readonly Color Coffee = Color.FromArgb(140, 0x9C, 0x6B, 0x3D);
        static readonly Color Ink = Color.FromArgb(0x2F, 0x5F, 0xD0);

        /// Draws on a 32x32 grid, scaled to the requested size.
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
                float lw = Math.Max(1.2f / s, 1.4f); // outline width in grid units, never under ~1px

                var sheet = new GraphicsPath();
                sheet.AddLines(new[] { new PointF(3, 3), new PointF(29, 3), new PointF(29, 21), new PointF(21, 29), new PointF(3, 29) });
                sheet.CloseFigure();
                using (var fill = new SolidBrush(Paper)) g.FillPath(fill, sheet);

                // Coffee ring, kept on the paper.
                g.SetClip(sheet);
                using (var ring = new Pen(Coffee, lw * 1.6f)) g.DrawArc(ring, 13, 1.5f, 17, 17, 100, 250);
                g.ResetClip();

                using (var edge = new Pen(PaperEdge, lw))
                {
                    g.DrawPath(edge, sheet);
                    var fold = new GraphicsPath();
                    fold.AddLines(new[] { new PointF(29, 21), new PointF(21, 21), new PointF(21, 29) });
                    fold.CloseFigure();
                    using (var ff = new SolidBrush(PaperFold)) g.FillPath(ff, fold);
                    g.DrawPath(edge, fold);
                }

                using (var ink = new Pen(Ink, lw * 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawBezier(ink, 7, 11, 9, 7, 11, 15, 13, 10);
                    g.DrawBezier(ink, 13, 10, 14.5f, 7, 16, 13, 18, 10);
                    g.DrawLine(ink, 7, 17, 17, 17);
                    g.DrawLine(ink, 7, 22.5f, 14, 22.5f);
                }
            }
            return bmp;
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
