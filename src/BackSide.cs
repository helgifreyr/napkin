using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Napkin
{
    /// Settings, written on the back of the napkin. Changes apply immediately.
    class BackSide : Panel
    {
        const string HotkeyHint = "click, then press new keys";

        readonly Settings settings;
        readonly PadForm pad;
        readonly TextBox hotkeyBox;
        readonly Label hotkeyHint, fontSize;
        readonly InkSlider opacity;
        readonly InkLink fontName, notesLink, autostartToggle, vimToggle;

        public BackSide(Settings settings, PadForm pad)
        {
            this.settings = settings;
            this.pad = pad;
            BackColor = Theme.Paper;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10f);
            Dock = DockStyle.Fill;

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                BackColor = Theme.Paper,
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            AddRow(grid, null, new Label
            {
                Text = "on the back of the napkin:",
                AutoSize = true,
                ForeColor = Theme.Dim,
                Margin = new Padding(0, 0, 0, 10),
            });

            hotkeyBox = new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Paper,
                ForeColor = Theme.Ink,
                ShortcutsEnabled = false,
                Cursor = Cursors.Hand,
                Width = 240,
                Margin = new Padding(0, 4, 0, 0),
            };
            hotkeyBox.KeyDown += OnHotkeyKeyDown;
            hotkeyBox.GotFocus += delegate
            {
                hotkeyBox.BackColor = Theme.Field;
                ShowHint("press the new combination now", Theme.Ink);
            };
            hotkeyBox.LostFocus += delegate
            {
                hotkeyBox.BackColor = Theme.Paper;
                ShowHint(HotkeyHint, Theme.Dim);
            };
            AddRow(grid, "hotkey", hotkeyBox);

            hotkeyHint = new Label { AutoSize = true, Font = Theme.UiFont(8.5f), Margin = new Padding(0, 0, 0, 6) };
            AddRow(grid, "", hotkeyHint);

            opacity = new InkSlider { Width = 260, Height = Font.Height + 12, Margin = new Padding(0, 2, 0, 2) };
            opacity.ValueChanged += delegate
            {
                settings.Opacity = opacity.Value / 100.0;
                pad.ApplyAppearance();
            };
            AddRow(grid, "opacity", opacity);

            var fontRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, BackColor = Theme.Paper };
            fontName = new InkLink("", OnChooseFont);
            fontSize = new Label { AutoSize = true, Margin = new Padding(0, 4, 6, 4) };
            fontRow.Controls.Add(fontName);
            fontRow.Controls.Add(new InkLink("-", delegate { StepFontSize(-1); }) { Margin = new Padding(0, 4, 6, 4) });
            fontRow.Controls.Add(fontSize);
            fontRow.Controls.Add(new InkLink("+", delegate { StepFontSize(+1); }));
            AddRow(grid, "font", fontRow);

            notesLink = new InkLink("", OnChooseNotes) { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, Height = Font.Height + 8 };
            AddRow(grid, "notes", notesLink);

            vimToggle = new InkLink("", delegate
            {
                settings.VimKeys = !settings.VimKeys;
                settings.Save();
                pad.ApplyVimMode();
                UpdateValues();
            });
            AddRow(grid, "keys", vimToggle);

            autostartToggle = new InkLink("", delegate { Autostart.Set(!Autostart.IsEnabled); UpdateValues(); });
            AddRow(grid, "startup", autostartToggle);

            var flipBack = new InkLink("← flip back (esc)", delegate { pad.FlipTo(false); })
            {
                AutoSize = false,
                Dock = DockStyle.Bottom,
                Height = Font.Height + 6,
                TextAlign = ContentAlignment.BottomRight,
            };

            Controls.Add(grid);
            Controls.Add(flipBack);
            UpdateValues();
        }

        static void AddRow(TableLayoutPanel grid, string key, Control value)
        {
            int row = grid.RowCount++;
            if (key == null)
            {
                grid.Controls.Add(value, 0, row);
                grid.SetColumnSpan(value, 2);
                return;
            }
            grid.Controls.Add(new Label
            {
                Text = key,
                AutoSize = true,
                ForeColor = Theme.Dim,
                Margin = new Padding(0, 4, 20, 4),
            }, 0, row);
            grid.Controls.Add(value, 1, row);
        }

        /// Refreshes everything from the current settings (called each time the napkin is flipped over).
        public void UpdateValues()
        {
            hotkeyBox.Text = Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey);
            ShowHint(HotkeyHint, Theme.Dim);
            opacity.Value = (int)Math.Round(settings.Opacity * 100);
            fontName.Text = settings.FontName;
            fontSize.Text = settings.FontSize + "pt";
            notesLink.Text = ShortPath(settings.GetNotesPath());
            vimToggle.Text = (settings.VimKeys ? "[x]" : "[ ]") + " vim mode";
            autostartToggle.Text = (Autostart.IsEnabled ? "[x]" : "[ ]") + " start with windows";
        }

        public void FocusDefault() { opacity.Focus(); }

        void ShowHint(string text, Color color)
        {
            hotkeyHint.Text = text;
            hotkeyHint.ForeColor = color;
        }

        static string ShortPath(string path)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (path.StartsWith(appData + "\\", StringComparison.OrdinalIgnoreCase)) return "%APPDATA%" + path.Substring(appData.Length);
            if (path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) return "~" + path.Substring(home.Length);
            return path;
        }

        void OnHotkeyKeyDown(object sender, KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            Keys k = e.KeyCode;
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return;
            if (k == Keys.Tab) { SelectNextControl(hotkeyBox, !e.Shift, true, true, true); return; }

            int mods = 0;
            if (e.Control) mods |= Native.MOD_CONTROL;
            if (e.Alt) mods |= Native.MOD_ALT;
            if (e.Shift) mods |= Native.MOD_SHIFT;
            if (Native.IsKeyDown(Keys.LWin) || Native.IsKeyDown(Keys.RWin)) mods |= Native.MOD_WIN;

            if ((mods & ~Native.MOD_SHIFT) == 0)
            {
                ShowHint("needs ctrl, alt or win, or it would eat your typing", Theme.Warn);
                return;
            }
            if (pad.TryChangeHotkey(mods, (int)k))
            {
                hotkeyBox.Text = Hotkeys.Describe(mods, (int)k);
                ShowHint("saved", Theme.Ink);
            }
            else
            {
                ShowHint(Hotkeys.Describe(mods, (int)k) + " is taken by another app", Theme.Warn);
            }
        }

        void StepFontSize(int delta)
        {
            settings.FontSize = Math.Max(6, Math.Min(72, (float)Math.Round(settings.FontSize) + delta));
            pad.ApplyAppearance();
            UpdateValues();
        }

        void OnChooseFont(object sender, EventArgs e)
        {
            using (var d = new FontDialog { FontMustExist = true, ShowEffects = false, AllowVerticalFonts = false })
            {
                try { d.Font = new Font(settings.FontName, settings.FontSize); } catch { }
                if (pad.RunModal(d) != DialogResult.OK || pad.QuitPending) return;
                settings.FontName = d.Font.Name;
                settings.FontSize = d.Font.SizeInPoints;
                pad.ApplyAppearance();
                UpdateValues();
            }
        }

        void OnChooseNotes(object sender, EventArgs e)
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
                    string cur = settings.GetNotesPath();
                    d.InitialDirectory = Path.GetDirectoryName(cur);
                    d.FileName = Path.GetFileName(cur);
                }
                catch { }
                if (pad.RunModal(d) != DialogResult.OK || pad.QuitPending) return;
                pad.ChangeNotesPath(d.FileName);
                UpdateValues();
            }
        }
    }
}
