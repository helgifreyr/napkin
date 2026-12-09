using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Napkin
{
    /// All colours in one place, so they can be retuned to match the app icon.
    static class Theme
    {
        public static readonly Color Paper = ColorTranslator.FromHtml("#181818");
        public static readonly Color Field = ColorTranslator.FromHtml("#242424");
        public static readonly Color Text = ColorTranslator.FromHtml("#E8E8E8");
        public static readonly Color Dim = ColorTranslator.FromHtml("#7C7C7C");
        public static readonly Color Rule = ColorTranslator.FromHtml("#3A3A3A");
        public static readonly Color Ink = ColorTranslator.FromHtml("#7AA7FF");      // ballpoint blue
        public static readonly Color InkHover = ColorTranslator.FromHtml("#B4CCFF");
        public static readonly Color Warn = ColorTranslator.FromHtml("#FF8A80");
        public static readonly Color Fold = ColorTranslator.FromHtml("#3A3A3A");

        /// Window TransparencyKey: pixels of exactly this colour are see-through. Text drawn on
        /// Paper never gets this dark, so it can't punch holes by accident.
        public static readonly Color SeeThrough = Color.FromArgb(1, 2, 3);

        public static Font UiFont(float size) { return new Font("Consolas", size); }
    }

    /// Clickable text in ballpoint-ink blue.
    class InkLink : Label
    {
        public InkLink(string text, EventHandler onClick)
        {
            Text = text;
            AutoSize = true;
            ForeColor = Theme.Ink;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 4, 10, 4);
            Click += onClick;
        }
        protected override void OnMouseEnter(EventArgs e) { ForeColor = Theme.InkHover; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { ForeColor = Theme.Ink; base.OnMouseLeave(e); }
    }

    /// A hand-drawn-looking slider: an ink line with a dot, value printed at the end.
    class InkSlider : Control
    {
        const int Min = 30, Max = 100, Step = 5;
        int value = 90;
        bool dragging;

        public event EventHandler ValueChanged;

        public InkSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            BackColor = Theme.Paper;
            ForeColor = Theme.Text;
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(Min, Math.Min(Max, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override Size DefaultSize { get { return new Size(240, 24); } }

        int LabelWidth { get { return TextRenderer.MeasureText("100%", Font).Width; } }
        int TrackLeft { get { return 8; } }
        int TrackRight { get { return Math.Max(TrackLeft + 10, Width - LabelWidth - 16); } }
        int XFor(int v) { return TrackLeft + (int)((v - Min) * (double)(TrackRight - TrackLeft) / (Max - Min)); }

        void SetFromX(int x)
        {
            double f = (x - TrackLeft) / (double)(TrackRight - TrackLeft);
            Value = (int)Math.Round(Min + f * (Max - Min));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int y = Height / 2, kx = XFor(value), r = 6;
            using (var rule = new Pen(Theme.Rule, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(rule, TrackLeft, y, TrackRight, y);
            using (var ink = new Pen(Theme.Ink, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(ink, TrackLeft, y, kx, y);
            using (var dot = new SolidBrush(Focused ? Theme.InkHover : Theme.Ink))
                g.FillEllipse(dot, kx - r, y - r, 2 * r, 2 * r);
            TextRenderer.DrawText(g, value + "%", Font, new Point(TrackRight + 12, (Height - Font.Height) / 2), ForeColor);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left) { dragging = true; Capture = true; SetFromX(e.X); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) SetFromX(e.X);
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false; Capture = false;
            base.OnMouseUp(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Value += Math.Sign(e.Delta) * Step;
            base.OnMouseWheel(e);
        }
        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value -= Step; e.Handled = true; }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value += Step; e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    /// Covers the window during a flip: squeezes a snapshot of the old side to nothing, then
    /// grows the new side back out. Its background is the see-through key colour, so the desktop
    /// shows around the turning napkin.
    class FlipOverlay : Control
    {
        public const int DurationMs = 260;

        Bitmap from, to;
        readonly Stopwatch clock = new Stopwatch();
        readonly Timer timer = new Timer { Interval = 15 };

        public event EventHandler Finished;

        public FlipOverlay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.SeeThrough;
            Visible = false;
            timer.Tick += delegate
            {
                if (clock.ElapsedMilliseconds >= DurationMs) Stop();
                else Invalidate();
            };
        }

        public bool Running { get { return timer.Enabled; } }

        /// Shows the first frame immediately so whatever changes underneath stays hidden.
        public void Cover(Bitmap fromImage)
        {
            Reset();
            from = fromImage;
            clock.Reset();
            Visible = true;
            BringToFront();
            Update();
        }

        public void Play(Bitmap toImage)
        {
            to = toImage;
            clock.Restart();
            timer.Start();
        }

        public void Stop()
        {
            timer.Stop();
            Visible = false;
            Reset();
            EventHandler h = Finished;
            if (h != null) h(this, EventArgs.Empty);
        }

        void Reset()
        {
            if (from != null) from.Dispose();
            if (to != null) to.Dispose();
            from = to = null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            double p = Math.Min(1.0, clock.ElapsedMilliseconds / (double)DurationMs);
            bool firstHalf = p < 0.5;
            Bitmap img = firstHalf ? from : to;
            if (img == null) return;

            double x = firstHalf ? p * 2 : (p - 0.5) * 2;
            float k = (float)(firstHalf ? Math.Cos(x * Math.PI / 2) : Math.Sin(x * Math.PI / 2)); // 1 = flat, 0 = edge-on
            int w = Math.Max(1, (int)(Width * k));
            int h = (int)(Height * (0.92 + 0.08 * k)); // a hint of perspective
            var dest = new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);

            // Nearest-neighbour: no blending with the see-through colour at the edges.
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, dest);
            using (var shade = new SolidBrush(Color.FromArgb((int)(140 * (1 - k)), 0, 0, 0)))
                g.FillRectangle(shade, dest);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); Reset(); }
            base.Dispose(disposing);
        }
    }
}
