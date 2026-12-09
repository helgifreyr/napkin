using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Napkin
{
    /// Owns the tray icon and the napkin window. No main form: the app lives in the tray until Quit.
    class TrayApp : ApplicationContext
    {
        readonly Settings settings;
        readonly PadForm pad;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem autostartItem;
        readonly RegisteredWaitHandle showWait, settingsWait, quitWait;
        bool quitting;

        public TrayApp(EventWaitHandle showEvent, EventWaitHandle settingsEvent, EventWaitHandle quitEvent, bool openSettings)
        {
            Settings.MigrateFromScratchpad();
            bool firstRun = !Settings.Exists;
            settings = Settings.Load();
            if (firstRun)
            {
                MigrateLegacyNotes();
                settings.Save();
            }

            if (settings.LoadError != null)
            {
                MessageBox.Show("settings.json couldn't be read, so Napkin is using default settings.\n" + settings.LoadError +
                                (settings.BackupPath != null ? "\n\nThe broken file was kept as " + settings.BackupPath : ""),
                                "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            pad = new PadForm(settings);
            pad.QuitRequested += delegate { Quit(); };
            pad.SettingsChanged += delegate { UpdateTrayText(); };
            pad.Notice += ShowNotice;
            pad.EnsureHandle();
            if (!pad.RegisterHotkey(settings.HotkeyModifiers, settings.HotkeyKey))
            {
                MessageBox.Show(Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey) +
                                " is already used by another app.\nPick another one on the back of the napkin (tray icon > Settings).",
                                "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            var menu = new ContextMenuStrip();
            var showItem = new ToolStripMenuItem("Show / hide", null, delegate { TogglePadFromTray(); });
            showItem.Font = new Font(showItem.Font, FontStyle.Bold);
            menu.Items.Add(showItem);
            menu.Items.Add("Settings…", null, delegate { pad.ShowSettings(); });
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

            // Signals from a second launch (plain or --settings) or from the installer (--quit).
            showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
                delegate { pad.BeginInvoke(new Action(pad.ShowPad)); }, null, -1, false);
            settingsWait = ThreadPool.RegisterWaitForSingleObject(settingsEvent,
                delegate { pad.BeginInvoke(new Action(pad.ShowSettings)); }, null, -1, false);
            quitWait = ThreadPool.RegisterWaitForSingleObject(quitEvent,
                delegate { pad.BeginInvoke(new Action(Quit)); }, null, -1, true);

            if (openSettings) pad.BeginInvoke(new Action(pad.ShowSettings));

            Log.Write("Started (pid " + Process.GetCurrentProcess().Id + ", notes: " + settings.GetNotesPath() + ")");
        }

        void TogglePadFromTray()
        {
            // Clicking the tray steals focus from the pad, so go by visibility instead.
            if (pad.Visible) pad.HidePad();
            else pad.ShowPad();
        }

        void ShowNotice(string message)
        {
            if (tray == null) // still starting up: no tray icon yet
            {
                MessageBox.Show(message, "Napkin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            tray.ShowBalloonTip(10000, "Napkin", message, ToolTipIcon.Warning);
        }

        void UpdateTrayText()
        {
            string text = "Napkin (" + Hotkeys.Describe(settings.HotkeyModifiers, settings.HotkeyKey) + ")";
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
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
            if (pad.InModal)
            {
                // A font/file dialog is open; closing the pad under it would crash. Save now, quit when it closes.
                pad.QuitWhenDialogCloses();
                return;
            }
            quitting = true;
            showWait.Unregister(null);
            settingsWait.Unregister(null);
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
