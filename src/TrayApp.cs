using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Napkin
{
    /// Owns the tray icon, the pad window and the settings dialog. No main form: the app
    /// lives in the tray until Quit.
    class TrayApp : ApplicationContext
    {
        readonly Settings settings;
        readonly PadForm pad;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem autostartItem;
        readonly RegisteredWaitHandle showWait, quitWait;
        SettingsForm settingsForm;
        bool quitting;

        public TrayApp(EventWaitHandle showEvent, EventWaitHandle quitEvent)
        {
            Settings.MigrateFromScratchpad();
            bool firstRun = !Settings.Exists;
            settings = Settings.Load();
            if (firstRun)
            {
                MigrateLegacyNotes();
                settings.Save();
            }

            pad = new PadForm(settings);
            pad.QuitRequested += delegate { Quit(); };
            pad.EnsureHandle();
            if (!pad.RegisterHotkey(settings.HotkeyModifiers, settings.HotkeyKey))
            {
                MessageBox.Show(Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey) +
                                " is already used by another app.\nPick another hotkey from the tray icon's Settings.",
                                "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            var menu = new ContextMenuStrip();
            var showItem = new ToolStripMenuItem("Show / hide", null, delegate { TogglePadFromTray(); });
            showItem.Font = new Font(showItem.Font, FontStyle.Bold);
            menu.Items.Add(showItem);
            menu.Items.Add("Settings…", null, delegate { ShowSettings(); });
            menu.Items.Add("Open notes folder", null, delegate { OpenNotesFolder(); });
            autostartItem = new ToolStripMenuItem("Start with Windows", null, delegate { Autostart.Set(!Autostart.IsEnabled); });
            menu.Items.Add(autostartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Quit(); });
            menu.Opening += delegate { autostartItem.Checked = Autostart.IsEnabled; };

            tray = new NotifyIcon
            {
                Icon = IconArt.CreateIcon(SystemInformation.SmallIconSize.Width),
                ContextMenuStrip = menu,
                Visible = true,
            };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePadFromTray(); };
            UpdateTrayText();

            Autostart.RefreshPath();

            // Signals from a second launch ("show") or from the installer ("--quit").
            showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
                delegate { pad.BeginInvoke(new Action(pad.ShowPad)); }, null, -1, false);
            quitWait = ThreadPool.RegisterWaitForSingleObject(quitEvent,
                delegate { pad.BeginInvoke(new Action(Quit)); }, null, -1, true);

            Log.Write("Started (pid " + Process.GetCurrentProcess().Id + ", notes: " + settings.GetNotesPath() + ")");
        }

        void TogglePadFromTray()
        {
            // Clicking the tray steals focus from the pad, so go by visibility instead.
            if (pad.Visible) pad.HidePad();
            else pad.ShowPad();
        }

        void UpdateTrayText()
        {
            string text = "Napkin (" + Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey) + ")";
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        void ShowSettings()
        {
            if (settingsForm != null) { settingsForm.Activate(); return; }
            var dlg = new SettingsForm(settings, Autostart.IsEnabled);
            settingsForm = dlg;
            try
            {
                dlg.OpacityPreview += o => pad.PreviewOpacity(o);
                if (dlg.ShowDialog() == DialogResult.OK) Apply(dlg);
                else pad.ApplyAppearance(); // undo the opacity preview
            }
            finally
            {
                settingsForm = null;
                dlg.Dispose();
            }
        }

        void Apply(SettingsForm d)
        {
            if (d.HotkeyModifiers != settings.HotkeyModifiers || d.HotkeyKey != settings.HotkeyKey)
            {
                if (pad.RegisterHotkey(d.HotkeyModifiers, d.HotkeyKey))
                {
                    settings.HotkeyModifiers = d.HotkeyModifiers;
                    settings.HotkeyKey = d.HotkeyKey;
                }
                else
                {
                    pad.RegisterHotkey(settings.HotkeyModifiers, settings.HotkeyKey);
                    MessageBox.Show(Hotkeys.Describe(d.HotkeyModifiers, d.HotkeyKey) + " is already used by another app. Keeping " +
                                    Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey) + ".",
                                    "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            settings.Opacity = d.PadOpacity;
            settings.FontName = d.PadFont.Name;
            settings.FontSize = d.PadFont.SizeInPoints;
            pad.ApplyAppearance();

            if (!SamePath(d.NotesPath, settings.NotesPath)) pad.ChangeNotesPath(d.NotesPath);

            Autostart.Set(d.StartWithWindows);
            settings.Save();
            UpdateTrayText();
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)),
                                     Path.GetFullPath(Environment.ExpandEnvironmentVariables(b)),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        void OpenNotesFolder()
        {
            string path = settings.GetNotesPath();
            try
            {
                if (File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(path) + "\"");
            }
            catch (Exception ex) { Log.Write("Couldn't open notes folder: " + ex.Message); }
        }

        /// The PowerShell version kept notes in Desktop\scratchpad.txt; move them on first run.
        void MigrateLegacyNotes()
        {
            string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "scratchpad.txt");
            string target = settings.GetNotesPath();
            if (!File.Exists(legacy) || File.Exists(target)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Move(legacy, target);
                if (File.Exists(legacy + ".tmp")) File.Delete(legacy + ".tmp");
                Log.Write("Moved notes from " + legacy + " to " + target);
            }
            catch (Exception ex)
            {
                // Keep using the old file rather than starting empty.
                settings.NotesPath = legacy;
                Log.Write("Couldn't move notes from " + legacy + ", still using it: " + ex.Message);
            }
        }

        void Quit()
        {
            if (quitting) return;
            quitting = true;
            showWait.Unregister(null);
            quitWait.Unregister(null);
            pad.Shutdown();
            settings.Save();
            tray.Visible = false;
            tray.Dispose();
            Log.Write("Exited");
            ExitThread();
        }
    }
}
