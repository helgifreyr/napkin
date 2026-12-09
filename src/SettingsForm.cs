using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Scratchpad
{
    class SettingsForm : Form
    {
        public int HotkeyModifiers { get; private set; }
        public int HotkeyKey { get; private set; }
        public Font PadFont { get; private set; }
        public double PadOpacity { get { return opacityBar.Value / 100.0; } }
        public string NotesPath { get { return pathBox.Text.Trim(); } }
        public bool StartWithWindows { get { return autostartBox.Checked; } }

        public event Action<double> OpacityPreview;

        const string HotkeyHint = "Click the box and press a new key combination.";

        readonly TextBox hotkeyBox, pathBox;
        readonly Label hotkeyHint, opacityLabel, fontLabel;
        readonly TrackBar opacityBar;
        readonly CheckBox autostartBox;

        public SettingsForm(Settings s, bool autostart)
        {
            HotkeyModifiers = s.HotkeyModifiers;
            HotkeyKey = s.HotkeyKey;
            try { PadFont = new Font(s.FontName, s.FontSize); }
            catch { PadFont = new Font("Consolas", 12f); }

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Scratchpad settings";
            Icon = IconArt.CreateIcon(32);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true; // the pad is topmost too
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var grid = new TableLayoutPanel
            {
                ColumnCount = 3,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
            };
            for (int i = 0; i < 3; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            hotkeyBox = new TextBox
            {
                ReadOnly = true,
                BackColor = SystemColors.Window,
                ShortcutsEnabled = false,
                Width = 280,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Text = Hotkeys.Describe(HotkeyModifiers, HotkeyKey),
            };
            hotkeyBox.KeyDown += OnHotkeyKeyDown;
            AddRow(grid, "Hotkey", hotkeyBox, null);

            hotkeyHint = new Label { Text = HotkeyHint, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8) };
            AddRow(grid, "", hotkeyHint, null);

            opacityBar = new TrackBar
            {
                Minimum = 30, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10,
                Value = Math.Max(30, Math.Min(100, (int)Math.Round(s.Opacity * 100))),
                Width = 280,
            };
            opacityLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
            opacityBar.ValueChanged += delegate
            {
                UpdateLabels();
                Action<double> h = OpacityPreview;
                if (h != null) h(PadOpacity);
            };
            AddRow(grid, "Opacity", opacityBar, opacityLabel);

            fontLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
            var fontButton = new Button { Text = "Change…", AutoSize = true };
            fontButton.Click += OnChooseFont;
            AddRow(grid, "Font", fontLabel, fontButton);

            pathBox = new TextBox { Text = s.NotesPath, Width = 280, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            browse.Click += OnBrowse;
            AddRow(grid, "Notes file", pathBox, browse);

            autostartBox = new CheckBox { Text = "Start with Windows", Checked = autostart, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            AddRow(grid, "", autostartBox, null);

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, MinimumSize = new Size(80, 0), AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, MinimumSize = new Size(80, 0), AutoSize = true };
            ok.Click += OnOk;
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 12, 0, 0),
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            int row = grid.RowCount++;
            grid.Controls.Add(buttons, 0, row);
            grid.SetColumnSpan(buttons, 3);

            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(grid);
            UpdateLabels();
            ResumeLayout();
            PerformLayout();
        }

        static void AddRow(TableLayoutPanel grid, string label, Control main, Control extra)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) }, 0, row);
            grid.Controls.Add(main, 1, row);
            if (extra != null) grid.Controls.Add(extra, 2, row);
            else grid.SetColumnSpan(main, 2);
        }

        void UpdateLabels()
        {
            opacityLabel.Text = opacityBar.Value + "%";
            fontLabel.Text = PadFont.Name + ", " + PadFont.SizeInPoints + " pt";
        }

        void OnHotkeyKeyDown(object sender, KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            Keys k = e.KeyCode;
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return;

            int mods = 0;
            if (e.Control) mods |= Native.MOD_CONTROL;
            if (e.Alt) mods |= Native.MOD_ALT;
            if (e.Shift) mods |= Native.MOD_SHIFT;
            if (Native.IsKeyDown(Keys.LWin) || Native.IsKeyDown(Keys.RWin)) mods |= Native.MOD_WIN;

            if ((mods & ~Native.MOD_SHIFT) == 0)
            {
                hotkeyHint.Text = "Include Ctrl, Alt or Win, otherwise it would steal normal typing.";
                hotkeyHint.ForeColor = Color.Firebrick;
                return;
            }
            HotkeyModifiers = mods;
            HotkeyKey = (int)k;
            hotkeyBox.Text = Hotkeys.Describe(mods, (int)k);
            hotkeyHint.Text = HotkeyHint;
            hotkeyHint.ForeColor = SystemColors.GrayText;
        }

        void OnChooseFont(object sender, EventArgs e)
        {
            using (var d = new FontDialog { Font = PadFont, FontMustExist = true, ShowEffects = false, AllowVerticalFonts = false })
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    PadFont = d.Font;
                    UpdateLabels();
                }
            }
        }

        void OnBrowse(object sender, EventArgs e)
        {
            using (var d = new SaveFileDialog
            {
                Title = "Notes file (an existing file is loaded, not overwritten)",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                OverwritePrompt = false,
                CheckPathExists = true,
            })
            {
                try
                {
                    string cur = Environment.ExpandEnvironmentVariables(NotesPath);
                    d.InitialDirectory = Path.GetDirectoryName(cur);
                    d.FileName = Path.GetFileName(cur);
                }
                catch { }
                if (d.ShowDialog(this) == DialogResult.OK) pathBox.Text = d.FileName;
            }
        }

        void OnOk(object sender, EventArgs e)
        {
            string error = null;
            if (NotesPath.Length == 0) error = "Choose a notes file.";
            else
            {
                try
                {
                    string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(NotesPath));
                    if (Directory.Exists(full)) error = "The notes path is a folder; pick a file inside it.";
                }
                catch (Exception ex) { error = "The notes path isn't valid: " + ex.Message; }
            }
            if (error != null)
            {
                MessageBox.Show(this, error, "Scratchpad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
            }
        }
    }
}
