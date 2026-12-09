using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Scratchpad
{
    /// The floating, borderless, always-on-top note window.
    class PadForm : Form
    {
        const int HotkeyId = 1;
        const int ResizeBorder = 8;

        readonly Settings settings;
        readonly TextBox box;
        readonly Timer saveTimer;
        Font padFont;
        bool dirty, loading, quitting;
        bool saveBlocked; // set when the notes file exists but couldn't be read; avoids overwriting it
        bool dragging;
        Point dragStart, formStart;

        public event EventHandler QuitRequested;

        public PadForm(Settings settings)
        {
            this.settings = settings;

            Text = "Scratchpad";
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = ColorTranslator.FromHtml("#181818");
            Padding = new Padding(12); // margin + grab area for moving/resizing
            StartPosition = FormStartPosition.Manual;
            Bounds = InitialBounds();

            box = new TextBox
            {
                Multiline = true,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = BackColor,
                ForeColor = ColorTranslator.FromHtml("#E8E8E8"),
                AcceptsTab = true,
                WordWrap = true,
                MaxLength = 0, // default is 32767 chars, which silently stops input on long notes
            };
            Controls.Add(box);
            ApplyAppearance();

            saveTimer = new Timer { Interval = 500 };
            saveTimer.Tick += delegate { SaveNotes(); };
            box.TextChanged += delegate
            {
                if (loading) return;
                dirty = true;
                saveTimer.Stop();
                saveTimer.Start();
            };
            box.KeyDown += OnBoxKeyDown;
            foreach (Control c in new Control[] { this, box })
            {
                c.MouseDown += OnDragDown;
                c.MouseMove += OnDragMove;
                c.MouseUp += delegate { dragging = false; };
            }

            LoadNotes(settings.GetNotesPath());
        }

        Rectangle InitialBounds()
        {
            if (settings.WindowWidth > 0 && settings.WindowHeight > 0)
            {
                var saved = new Rectangle(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight);
                if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(saved))) return saved;
            }
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            var size = new Size(450, 320);
            return new Rectangle(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2, size.Width, size.Height);
        }

        public void EnsureHandle()
        {
            if (!IsHandleCreated) CreateHandle();
        }

        // ---- Appearance ------------------------------------------------------------

        public void ApplyAppearance()
        {
            Opacity = settings.Opacity;
            Font old = padFont;
            try { padFont = new Font(settings.FontName, settings.FontSize); }
            catch { padFont = new Font("Consolas", 12f); }
            box.Font = padFont;
            if (old != null) old.Dispose();
        }

        public void PreviewOpacity(double opacity) { Opacity = opacity; }

        // ---- Hotkey -------------------------------------------------------------------

        public bool RegisterHotkey(int mods, int key)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            if (Native.RegisterHotKey(Handle, HotkeyId, mods | Native.MOD_NOREPEAT, key)) return true;
            Log.Write("RegisterHotKey failed for " + Hotkeys.Describe(mods, key) +
                      " (Win32 error " + Marshal.GetLastWin32Error() + ")");
            return false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) { Toggle(); return; }
            if (m.Msg == Native.WM_NCHITTEST)
            {
                base.WndProc(ref m);
                Point pos = PointToClient(new Point(m.LParam.ToInt32()));
                int b = ResizeBorder, w = ClientSize.Width, h = ClientSize.Height;
                if (pos.X <= b && pos.Y <= b) m.Result = (IntPtr)13;           // top-left
                else if (pos.X >= w - b && pos.Y <= b) m.Result = (IntPtr)14;  // top-right
                else if (pos.X <= b && pos.Y >= h - b) m.Result = (IntPtr)16;  // bottom-left
                else if (pos.X >= w - b && pos.Y >= h - b) m.Result = (IntPtr)17; // bottom-right
                else if (pos.X <= b) m.Result = (IntPtr)10;                    // left
                else if (pos.X >= w - b) m.Result = (IntPtr)11;                // right
                else if (pos.Y <= b) m.Result = (IntPtr)12;                    // top
                else if (pos.Y >= h - b) m.Result = (IntPtr)15;                // bottom
                return;
            }
            base.WndProc(ref m);
        }

        // ---- Show / hide ----------------------------------------------------------------

        /// Hotkey behaviour: hide if focused, otherwise bring it up.
        public void Toggle()
        {
            if (Visible && ActiveForm == this) HidePad();
            else ShowPad();
        }

        public void ShowPad()
        {
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            box.Focus();
        }

        public void HidePad()
        {
            SaveNotes();
            RememberBounds();
            Hide();
        }

        void RememberBounds()
        {
            if (!Visible) return;
            settings.WindowX = Left; settings.WindowY = Top;
            settings.WindowWidth = Width; settings.WindowHeight = Height;
            settings.Save();
        }

        public void Shutdown()
        {
            quitting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !quitting)
            {
                e.Cancel = true; // Alt+F4 just hides
                HidePad();
                return;
            }
            RememberBounds();
            SaveNotes();
            Native.UnregisterHotKey(Handle, HotkeyId);
            base.OnFormClosing(e);
        }

        // ---- Notes persistence ----------------------------------------------------------

        void LoadNotes(string path)
        {
            string text = "";
            saveBlocked = false;
            if (File.Exists(path))
            {
                Exception last = null;
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try { text = FileUtil.ReadText(path); last = null; break; }
                    catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(200); }
                }
                if (last != null)
                {
                    saveBlocked = true;
                    Log.Write("Couldn't read notes, saving disabled to protect the file: " + last.Message);
                    MessageBox.Show("Couldn't read " + path + ":\n" + last.Message +
                                    "\n\nSaving is disabled until the next restart so the file isn't overwritten.",
                                    "Scratchpad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            loading = true;
            box.Text = text;
            loading = false;
            dirty = false;
        }

        public void SaveNotes()
        {
            saveTimer.Stop();
            if (!dirty || saveBlocked) return;
            try
            {
                FileUtil.WriteAtomic(settings.GetNotesPath(), box.Text);
                dirty = false;
            }
            catch (Exception ex)
            {
                Log.Write("Save failed: " + ex.Message);
            }
        }

        /// Switches to another notes file: loads it if it exists, otherwise writes the current text there.
        public void ChangeNotesPath(string newPath)
        {
            SaveNotes();
            settings.NotesPath = newPath;
            string full = settings.GetNotesPath();
            if (File.Exists(full))
            {
                LoadNotes(full);
            }
            else
            {
                saveBlocked = false;
                dirty = true;
                SaveNotes();
            }
            Log.Write("Notes file is now " + full);
        }

        // ---- Keys -----------------------------------------------------------------------

        void OnBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                HidePad();
            }
            else if (e.Control && e.KeyCode == Keys.Q)
            {
                e.SuppressKeyPress = true;
                EventHandler h = QuitRequested;
                if (h != null) h(this, EventArgs.Empty);
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                e.SuppressKeyPress = true;
                box.SelectAll();
            }
            else if (e.Control && e.KeyCode == Keys.Back)
            {
                // The classic TextBox inserts a junk character for Ctrl+Backspace.
                e.SuppressKeyPress = true;
                DeletePreviousWord();
            }
        }

        void DeletePreviousWord()
        {
            if (box.SelectionLength > 0) { box.SelectedText = ""; return; }
            int pos = box.SelectionStart, i = pos;
            if (pos == 0) return;
            string t = box.Text;
            while (i > 0 && t[i - 1] != '\n' && char.IsWhiteSpace(t[i - 1])) i--;
            if (i == pos && t[i - 1] == '\n')
            {
                i--;
                if (i > 0 && t[i - 1] == '\r') i--;
            }
            else
            {
                while (i > 0 && !char.IsWhiteSpace(t[i - 1])) i--;
            }
            box.Select(i, pos - i);
            box.SelectedText = "";
        }

        // ---- Dragging: Alt+left-drag or middle-drag anywhere, or left-drag on the margin ----

        void OnDragDown(object sender, MouseEventArgs e)
        {
            bool alt = (ModifierKeys & Keys.Alt) == Keys.Alt;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && (alt || sender == this)))
            {
                dragging = true;
                dragStart = Cursor.Position;
                formStart = Location;
            }
        }

        void OnDragMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Point cur = Cursor.Position;
            Location = new Point(formStart.X + cur.X - dragStart.X, formStart.Y + cur.Y - dragStart.Y);
        }
    }
}
