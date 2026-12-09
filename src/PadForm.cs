using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Napkin
{
    /// The floating, borderless, always-on-top napkin. Front: notes. Back: settings.
    class PadForm : Form
    {
        const int HotkeyId = 1;
        const int ResizeBorder = 8;
        const int DogEarSize = 16;

        readonly Settings settings;
        readonly TextBox box;
        readonly BackSide back;
        readonly FlipOverlay overlay;
        readonly Timer saveTimer;
        readonly Timer boundsTimer; // saves the layout shortly after a move/resize
        readonly Timer undoTimer;   // groups typing into undo steps
        readonly UndoHistory history = new UndoHistory();
        readonly VimEngine vim;
        readonly Label vimStatus;
        bool applying;              // the text box is being changed by Napkin, not by typing
        bool placing;               // the window is being positioned by Napkin, not by the user
        int shownSelStart = -1, shownSelLength = -1;
        Font padFont;
        bool dirty, loading, quitting;
        bool saveBlocked; // set when the notes file exists but couldn't be read; avoids overwriting it
        bool saveFailing; // the last save attempt failed; retrying
        FileUtil.Stamp notesStamp; // the notes file as Napkin last loaded or wrote it
        bool hotkeyRegistered;
        int modalDepth;
        bool quitAfterModal;
        bool dragging, dogEarHot;
        Point dragStart, formStart;

        public event EventHandler QuitRequested;
        public event EventHandler SettingsChanged;
        /// Something the user should know about (save failures, outside changes). Shown as a tray balloon.
        public event Action<string> Notice;

        public PadForm(Settings settings)
        {
            this.settings = settings;

            Text = "Napkin";
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Theme.Paper;
            TransparencyKey = Theme.SeeThrough;
            // Margin + grab area for moving/resizing; top and right make room for the folded corner.
            Padding = new Padding(12, DogEarSize, DogEarSize, 12);
            KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = InitialBounds();
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);

            box = new TextBox
            {
                Multiline = true,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Paper,
                ForeColor = Theme.Text,
                AcceptsTab = true,
                WordWrap = true,
                MaxLength = 0, // default is 32767 chars, which silently stops input on long notes
            };
            vimStatus = new Label
            {
                Dock = DockStyle.Bottom,
                AutoSize = false,
                BackColor = Theme.Paper,
                ForeColor = Theme.Dim,
                Font = Theme.UiFont(9f),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false,
            };
            vimStatus.Height = vimStatus.Font.Height + 4;
            vim = new VimEngine(history)
            {
                GetClipboard = ReadClipboard,
                SetClipboard = WriteClipboard,
                MoveScreenLine = MoveScreenLine,
            };
            back = new BackSide(settings, this) { Visible = false };
            overlay = new FlipOverlay();
            overlay.Finished += delegate { FocusSide(); };
            Controls.Add(box);
            Controls.Add(vimStatus); // docks along the bottom, below the text
            Controls.Add(back);
            Controls.Add(overlay);
            ApplyAppearance();

            saveTimer = new Timer { Interval = 500 };
            saveTimer.Tick += delegate { SaveNotes(); };
            undoTimer = new Timer { Interval = 1000 };
            undoTimer.Tick += delegate { undoTimer.Stop(); history.Checkpoint(box.Text, box.SelectionStart); };
            boundsTimer = new Timer { Interval = 600 };
            boundsTimer.Tick += delegate { boundsTimer.Stop(); RememberBounds(); };
            box.TextChanged += delegate
            {
                if (loading) return;
                dirty = true;
                saveTimer.Stop();
                saveTimer.Start();
                if (!applying && !(VimOn && vim.Mode == VimMode.Insert))
                {
                    undoTimer.Stop();
                    undoTimer.Start();
                }
            };
            box.KeyDown += OnBoxKeyDown;
            box.KeyPress += OnBoxKeyPress;
            box.MouseUp += delegate
            {
                if (VimOn && vim.Mode != VimMode.Insert) BeginInvoke(new Action(delegate { SyncVimFromBox(); RenderVim(); }));
            };
            foreach (Control c in new Control[] { this, box, back, vimStatus })
            {
                c.MouseDown += OnDragDown;
                c.MouseMove += OnDragMove;
                c.MouseUp += delegate { dragging = false; };
            }

            LoadNotes(settings.GetNotesPath());
            ApplyVimMode();
        }

        Rectangle InitialBounds()
        {
            if (settings.WindowWidth > 0 && settings.WindowHeight > 0)
            {
                var saved = new Rectangle(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight);
                if (IsOnScreen(saved)) return saved;
            }
            return Centered(Screen.PrimaryScreen.WorkingArea, new Size(450, 320));
        }

        /// Enough of the window is on some screen to see it and grab it.
        static bool IsOnScreen(Rectangle r)
        {
            int needW = Math.Min(100, r.Width), needH = Math.Min(50, r.Height);
            return Screen.AllScreens.Any(sc =>
            {
                Rectangle i = Rectangle.Intersect(sc.WorkingArea, r);
                return i.Width >= needW && i.Height >= needH;
            });
        }

        static Rectangle Centered(Rectangle wa, Size size)
        {
            size = new Size(Math.Min(size.Width, wa.Width), Math.Min(size.Height, wa.Height));
            return new Rectangle(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2, size.Width, size.Height);
        }

        /// Puts the napkin where it was last left. If that spot isn't on any screen right now (a monitor is
        /// unplugged, or not ready yet at logon), shows it where the mouse is, without forgetting the saved spot.
        void PlaceWindow()
        {
            placing = true;
            try
            {
                Rectangle saved = new Rectangle(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight);
                if (saved.Width > 0 && saved.Height > 0 && IsOnScreen(saved)) Bounds = saved;
                else if (!IsOnScreen(Bounds)) Bounds = Centered(Screen.FromPoint(Cursor.Position).WorkingArea, Size);
            }
            finally { placing = false; }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            LayoutChanged();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChanged();
        }

        void LayoutChanged()
        {
            if (placing || !Visible || boundsTimer == null || WindowState != FormWindowState.Normal) return;
            boundsTimer.Stop();
            boundsTimer.Start();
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

        Rectangle DogEarRect { get { return new Rectangle(ClientSize.Width - DogEarSize, 0, DogEarSize, DogEarSize); } }

        /// Top-right folded corner: the corner itself is see-through, the fold is clickable and flips the napkin.
        void PaintDogEar(Graphics g)
        {
            Rectangle r = DogEarRect;
            using (var hole = new SolidBrush(Theme.SeeThrough))
                g.FillPolygon(hole, new[] { new Point(r.Left, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Bottom) });
            Color c = dogEarHot ? Theme.Ink : (saveBlocked || saveFailing) ? Theme.Warn : Theme.Fold;
            using (var fold = new SolidBrush(c))
                g.FillPolygon(fold, new[] { new Point(r.Left, r.Top), new Point(r.Left, r.Bottom), new Point(r.Right, r.Bottom) });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintDogEar(e.Graphics);
        }

        // ---- Hotkey -------------------------------------------------------------------

        public bool RegisterHotkey(int mods, int key)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            hotkeyRegistered = Native.RegisterHotKey(Handle, HotkeyId, mods | Native.MOD_NOREPEAT, key);
            if (hotkeyRegistered) return true;
            Log.Write("RegisterHotKey failed for " + Hotkeys.Describe(mods, key) +
                      " (Win32 error " + Marshal.GetLastWin32Error() + ")");
            return false;
        }

        /// Switches to a new hotkey, keeping the old one if the new one is taken.
        public bool TryChangeHotkey(int mods, int key)
        {
            bool same = mods == settings.HotkeyModifiers && key == settings.HotkeyKey;
            if (same && hotkeyRegistered) return true;
            if (!RegisterHotkey(mods, key))
            {
                if (!same) RegisterHotkey(settings.HotkeyModifiers, settings.HotkeyKey);
                return false;
            }
            settings.HotkeyModifiers = mods;
            settings.HotkeyKey = key;
            settings.Save();
            EventHandler h = SettingsChanged;
            if (h != null) h(this, EventArgs.Empty);
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) { Toggle(); return; }
            if (m.Msg == Native.WM_NCHITTEST)
            {
                base.WndProc(ref m);
                // Signed 16-bit x/y packed in the low dword; ToInt32() throws for negative coordinates on 64-bit.
                Point pos = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if (DogEarRect.Contains(pos)) { m.Result = (IntPtr)1; return; } // HTCLIENT: clickable, not a resize corner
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

        // ---- Show / hide / flip ---------------------------------------------------------

        public bool ShowingBack { get { return back.Visible; } }

        /// Hotkey behaviour: hide if focused, otherwise bring it up.
        public void Toggle()
        {
            if (Visible && ActiveForm == this) HidePad();
            else ShowPad();
        }

        public void ShowPad()
        {
            if (!Visible) PlaceWindow();
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            FocusSide();
        }

        public void ShowSettings()
        {
            ShowPad();
            FlipTo(true);
        }

        public void HidePad()
        {
            SaveNotes();
            if (ShowingBack) settings.Save();
            if (boundsTimer.Enabled) { boundsTimer.Stop(); RememberBounds(); }
            Hide();
            if (overlay.Running) overlay.Stop();
            if (ShowingBack) SetSide(false); // always reopen on the notes side
        }

        public void FlipTo(bool toBack)
        {
            if (overlay.Running) return;
            if (toBack == ShowingBack) { FocusSide(); return; }
            if (toBack) back.UpdateValues();
            else settings.Save();

            if (!Visible) { SetSide(toBack); return; }

            overlay.Bounds = ClientRectangle;
            overlay.Cover(Snapshot(toBack ? (Control)box : back));
            SetSide(toBack);
            overlay.Play(Snapshot(toBack ? (Control)back : box));
        }

        void SetSide(bool toBack)
        {
            back.Visible = toBack;
            box.Visible = !toBack;
            vimStatus.Visible = !toBack && VimOn;
            FocusSide();
        }

        void FocusSide()
        {
            if (ShowingBack) back.FocusDefault();
            else box.Focus();
        }

        Bitmap Snapshot(Control side)
        {
            var bmp = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(BackColor);
                PaintDogEar(g);
            }
            if (side.Width > 0 && side.Height > 0) side.DrawToBitmap(bmp, side.Bounds);
            return bmp;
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
            if (boundsTimer.Enabled) { boundsTimer.Stop(); RememberBounds(); }
            SaveNotes();
            if (dirty)
            {
                // Couldn't save to the notes file: don't let the text die with the process.
                string rescued = Rescue(box.Text);
                Log.Write(rescued != null ? "Unsaved notes written to " + rescued : "Unsaved notes could not be written anywhere");
            }
            Native.UnregisterHotKey(Handle, HotkeyId);
            base.OnFormClosing(e);
        }

        // ---- Dialogs (font, notes file) -------------------------------------------------

        public bool InModal { get { return modalDepth > 0; } }
        public bool QuitPending { get { return quitAfterModal; } }

        /// Runs a dialog; a quit requested meanwhile (tray, installer) happens once it closes.
        public DialogResult RunModal(CommonDialog d)
        {
            modalDepth++;
            try { return d.ShowDialog(this); }
            finally
            {
                modalDepth--;
                if (modalDepth == 0 && quitAfterModal)
                    BeginInvoke(new Action(delegate
                    {
                        EventHandler h = QuitRequested;
                        if (h != null) h(this, EventArgs.Empty);
                    }));
            }
        }

        public void QuitWhenDialogCloses()
        {
            SaveNotes();
            quitAfterModal = true;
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
                    catch (InvalidDataException ex) { last = ex; break; } // not text: retrying won't help
                    catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(200); }
                }
                if (last != null)
                {
                    saveBlocked = true;
                    text = "";
                    Log.Write("Couldn't read notes, saving disabled to protect the file: " + last.Message);
                    MessageBox.Show("Couldn't read " + path + ":\n" + last.Message +
                                    "\n\nThe napkin is read-only so the file isn't overwritten. " +
                                    "Pick another notes file on the back of the napkin, or restart Napkin once the file is readable.",
                                    "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            notesStamp = FileUtil.Stamp.Of(path);
            loading = true;
            box.Text = text;
            box.ReadOnly = saveBlocked;
            loading = false;
            history.Reset(text, 0);
            vim.Load(text, 0);
            if (VimOn) RenderVim();
            dirty = false;
            SetSaveFailing(false, null);
            Invalidate(DogEarRect);
        }

        /// Saves pending edits. Returns false if they couldn't be saved (they stay pending and are retried).
        public bool SaveNotes()
        {
            saveTimer.Stop();
            if (!dirty || saveBlocked) return !dirty;
            string path = settings.GetNotesPath();
            try
            {
                FileUtil.Stamp now = FileUtil.Stamp.Of(path);
                if (now.Exists && !now.SameAs(notesStamp))
                {
                    // The file changed (or appeared, e.g. a synced or network drive came online) since
                    // Napkin last read or wrote it. Don't overwrite it: keep what was typed in a side file
                    // and show the file's current contents.
                    string side = Rescue(box.Text);
                    if (side == null) throw new IOException("couldn't write a side copy of your text");
                    Log.Write("Notes file changed outside Napkin; typed text saved to " + side);
                    LoadNotes(path);
                    RaiseNotice(Path.GetFileName(path) + " was changed outside Napkin, so it was reloaded. " +
                                "What you had typed is in " + side);
                    return true;
                }
                FileUtil.WriteAtomic(path, box.Text);
                notesStamp = FileUtil.Stamp.Of(path);
                dirty = false;
                SetSaveFailing(false, null);
                return true;
            }
            catch (Exception ex)
            {
                SetSaveFailing(true, ex.Message);
                saveTimer.Interval = 3000; // keep retrying while there are unsaved edits
                saveTimer.Start();
                return false;
            }
        }

        void SetSaveFailing(bool failing, string error)
        {
            if (failing == saveFailing) return;
            saveFailing = failing;
            Invalidate(DogEarRect);
            if (failing)
            {
                Log.Write("Save failed: " + error);
                RaiseNotice("Couldn't save notes: " + error + " Napkin keeps retrying, and writes a side copy if you quit before it works.");
            }
            else
            {
                saveTimer.Interval = 500;
                Log.Write("Saving works again");
            }
        }

        void RaiseNotice(string message)
        {
            Action<string> h = Notice;
            if (h != null) h(message);
        }

        /// Writes text next to the notes file (or in the data folder, or %TEMP%) under a new name.
        /// Returns the path, or null if nowhere was writable.
        string Rescue(string text)
        {
            string name = "napkin-unsaved-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
            var dirs = new System.Collections.Generic.List<string>();
            try { dirs.Add(Path.GetDirectoryName(settings.GetNotesPath())); } catch { }
            dirs.Add(Settings.DataDir);
            dirs.Add(Path.GetTempPath());
            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    string target = Path.Combine(dir, name);
                    FileUtil.WriteAtomic(target, text);
                    return target;
                }
                catch { }
            }
            return null;
        }

        /// Switches to another notes file: loads it if it exists, otherwise writes the current text there.
        public void ChangeNotesPath(string newPath)
        {
            if (!SaveNotes())
            {
                MessageBox.Show("The current notes couldn't be saved, so the notes file wasn't switched " +
                                "(that would lose your latest edits).",
                                "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            settings.NotesPath = newPath;
            string full = settings.GetNotesPath();
            if (File.Exists(full))
            {
                LoadNotes(full);
            }
            else
            {
                saveBlocked = false;
                box.ReadOnly = false;
                notesStamp = FileUtil.Stamp.Of(full);
                dirty = true;
                SaveNotes();
            }
            settings.Save();
            Invalidate(DogEarRect);
            Log.Write("Notes file is now " + full);
        }

        // ---- Keys -----------------------------------------------------------------------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // KeyPreview: runs before the focused control.
            if (ShowingBack && e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                FlipTo(false);
                return;
            }
            base.OnKeyDown(e);
        }

        void OnBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && !e.Alt && e.KeyCode == Keys.Z)
            {
                e.SuppressKeyPress = true;
                UndoRedo(e.Shift);
            }
            else if (e.Control && !e.Alt && e.KeyCode == Keys.Y)
            {
                e.SuppressKeyPress = true;
                UndoRedo(true);
            }
            else if (e.Control && e.KeyCode == Keys.Q)
            {
                e.SuppressKeyPress = true;
                EventHandler h = QuitRequested;
                if (h != null) h(this, EventArgs.Empty);
            }
            else if (e.Control && e.KeyCode == Keys.Oemcomma)
            {
                e.SuppressKeyPress = true;
                FlipTo(true);
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                e.SuppressKeyPress = true;
                box.SelectAll();
            }
            else if (VimOn && VimKeyDown(e))
            {
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                HidePad();
            }
            else if (e.Control && e.KeyCode == Keys.Back)
            {
                // The classic TextBox inserts a junk character for Ctrl+Backspace.
                e.SuppressKeyPress = true;
                UndoBoundary();
                DeletePreviousWord();
            }
            else if (e.KeyCode == Keys.Enter || (e.Control && (e.KeyCode == Keys.V || e.KeyCode == Keys.X)))
            {
                UndoBoundary(); // a new line, paste or cut starts a new undo step
            }
        }

        // ---- Undo ------------------------------------------------------------------------

        void UndoBoundary()
        {
            if (VimOn && vim.Mode == VimMode.Insert) return; // Vim: one undo step per insert
            undoTimer.Stop();
            history.Checkpoint(box.Text, box.SelectionStart);
        }

        void UndoRedo(bool redo)
        {
            if (box.ReadOnly) return;
            undoTimer.Stop();
            Snap s;
            bool ok = redo ? history.Redo(box.Text, box.SelectionStart, out s) : history.Undo(box.Text, box.SelectionStart, out s);
            if (!ok) return;
            if (VimOn)
            {
                vim.Load(s.Text, s.Caret);
                RenderVim();
                return;
            }
            applying = true;
            try { SetBoxText(s.Text); box.Select(s.Caret, 0); box.ScrollToCaret(); }
            finally { applying = false; }
        }

        /// Changes the text box to newText by replacing only the part that differs, so the view doesn't jump.
        void SetBoxText(string newText)
        {
            string old = box.Text;
            if (old == newText) return;
            int max = Math.Min(old.Length, newText.Length), pre = 0, suf = 0;
            while (pre < max && old[pre] == newText[pre]) pre++;
            while (suf < max - pre && old[old.Length - 1 - suf] == newText[newText.Length - 1 - suf]) suf++;
            while (pre > 0 && old[pre - 1] == '\r') pre--;            // never split a \r\n pair
            while (suf > 0 && old[old.Length - suf] == '\n') suf--;
            box.Select(pre, old.Length - pre - suf);
            box.SelectedText = newText.Substring(pre, newText.Length - pre - suf);
        }

        // ---- Vim mode --------------------------------------------------------------------

        bool VimOn { get { return settings.VimKeys; } }

        /// Called when the setting is toggled (and at startup).
        public void ApplyVimMode()
        {
            vimStatus.Visible = VimOn && !ShowingBack;
            if (VimOn)
            {
                vim.Load(box.Text, box.SelectionStart);
                RenderVim();
            }
            else
            {
                box.Select(box.SelectionStart, 0);
            }
        }

        /// Keys that don't type a character. Printable keys arrive in OnBoxKeyPress.
        bool VimKeyDown(KeyEventArgs e)
        {
            bool esc = e.KeyCode == Keys.Escape || (e.Control && e.KeyCode == Keys.OemOpenBrackets);
            if (vim.Mode == VimMode.Insert)
            {
                if (!esc) return false; // the text box does the typing
                vim.SyncInsert(box.Text, box.SelectionStart);
                vim.Key("<Esc>");
                RenderVim();
                return true;
            }
            string tok = null;
            if (esc) tok = "<Esc>";
            else if (e.Control && e.KeyCode == Keys.R) tok = "<C-r>";
            else if (e.Control || e.Alt) return false;
            else
            {
                switch (e.KeyCode)
                {
                    case Keys.Enter: tok = "<CR>"; break;
                    case Keys.Back: tok = "<BS>"; break;
                    case Keys.Delete: tok = "<Del>"; break;
                    case Keys.Left: tok = "<Left>"; break;
                    case Keys.Right: tok = "<Right>"; break;
                    case Keys.Up: tok = "<Up>"; break;
                    case Keys.Down: tok = "<Down>"; break;
                    case Keys.Home: tok = "<Home>"; break;
                    case Keys.End: tok = "<End>"; break;
                }
            }
            if (tok == null) return false;
            SyncVimFromBox();
            if (!vim.Key(tok)) { HidePad(); return true; } // Esc with nothing pending hides, as without Vim
            RenderVim();
            return true;
        }

        void OnBoxKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!VimOn || vim.Mode == VimMode.Insert) return;
            if (e.KeyChar < ' ')
            {
                // Let Ctrl+C/V/X through to the text box; swallow keys that would type.
                e.Handled = e.KeyChar == '\t' || e.KeyChar == '\r' || e.KeyChar == '\n' || e.KeyChar == '\b' || e.KeyChar == (char)27;
                return;
            }
            e.Handled = true;
            if (box.ReadOnly) return;
            SyncVimFromBox();
            vim.Key(e.KeyChar.ToString());
            RenderVim();
        }

        /// Picks up anything that changed in the text box outside Vim: clicks, mouse selections, paste.
        void SyncVimFromBox()
        {
            string t = box.Text;
            int ss = box.SelectionStart, sl = box.SelectionLength;
            if (t != vim.Text)
            {
                vim.Load(t, ss);
                if (sl > 1) vim.SelectVisual(ss, ss + sl - 1);
                return;
            }
            if (ss == shownSelStart && sl == shownSelLength) return;
            if (sl > 1) vim.SelectVisual(ss, ss + sl - 1);
            else vim.MoveTo(ss);
        }

        void RenderVim()
        {
            applying = true;
            try
            {
                SetBoxText(vim.Text);
                int start, length;
                vim.GetSelection(out start, out length);
                box.Select(start, length);
                box.ScrollToCaret();
            }
            finally { applying = false; }
            shownSelStart = box.SelectionStart;
            shownSelLength = box.SelectionLength;
            vimStatus.Text = vim.Status;
        }

        /// gj/gk: up or down one line as wrapped on screen.
        int MoveScreenLine(int pos, int delta)
        {
            int line = box.GetLineFromCharIndex(pos);
            int target = line + delta;
            if (target < 0) return -1;
            int ts = box.GetFirstCharIndexFromLine(target);
            if (ts < 0) return -1;
            int col = pos - box.GetFirstCharIndexFromLine(line);
            int te = box.GetFirstCharIndexFromLine(target + 1);
            if (te < 0) te = box.TextLength;
            return Math.Min(ts + col, Math.Max(ts, te - 1));
        }

        static string ReadClipboard()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch { return null; }
        }

        static void WriteClipboard(string text)
        {
            try { Clipboard.SetText(text); }
            catch (Exception ex) { Log.Write("Couldn't set clipboard: " + ex.Message); }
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

        // ---- Mouse: dog-ear flips; Alt+left-drag or middle-drag moves; left-drag on the margin moves ----

        void OnDragDown(object sender, MouseEventArgs e)
        {
            if (sender == this && e.Button == MouseButtons.Left && DogEarRect.Contains(e.Location))
            {
                FlipTo(!ShowingBack);
                return;
            }
            bool alt = (ModifierKeys & Keys.Alt) == Keys.Alt;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && (alt || sender == this || sender == back)))
            {
                dragging = true;
                dragStart = Cursor.Position;
                formStart = Location;
            }
        }

        void OnDragMove(object sender, MouseEventArgs e)
        {
            if (sender == this)
            {
                bool hot = DogEarRect.Contains(e.Location);
                if (hot != dogEarHot) { dogEarHot = hot; Cursor = hot ? Cursors.Hand : Cursors.Default; Invalidate(DogEarRect); }
            }
            if (!dragging) return;
            Point cur = Cursor.Position;
            Location = new Point(formStart.X + cur.X - dragStart.X, formStart.Y + cur.Y - dragStart.Y);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (dogEarHot) { dogEarHot = false; Cursor = Cursors.Default; Invalidate(DogEarRect); }
            base.OnMouseLeave(e);
        }
    }
}
