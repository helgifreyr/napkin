using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Napkin
{
    static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_NCHITTEST = 0x0084;
        public const int MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int dwProcessId);
        [DllImport("user32.dll")]
        public static extern short GetKeyState(int nVirtKey);

        public static bool IsKeyDown(Keys k) { return GetKeyState((int)k) < 0; }
    }

    static class Log
    {
        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Napkin");
        public static readonly string FilePath = Path.Combine(Dir, "napkin.log");

        public static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1024 * 1024)
                    File.Copy(FilePath, FilePath + ".old", true);
                if (info.Exists && info.Length > 1024 * 1024)
                    File.Delete(FilePath);
                File.AppendAllText(FilePath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch { }
        }
    }

    static class FileUtil
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// Writes to a temp file, flushes it to disk and swaps it in, so a crash or power cut
        /// leaves either the old file or the new one, never a half-written one.
        public static void WriteAtomic(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            byte[] bytes = Utf8NoBom.GetBytes(text);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try
            {
                File.Replace(tmp, path, null);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                // Some sync clients/filters reject ReplaceFile; fall back to a plain overwrite.
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
        }

        /// Reads UTF-8 (with or without BOM) or UTF-16 (with BOM); falls back to the ANSI code page
        /// for files written by the old PowerShell version. Throws InvalidDataException for files that
        /// don't look like text, so the caller can refuse to overwrite them.
        public static string ReadText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            string text;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            else
            {
                int start = (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) ? 3 : 0;
                try { text = StrictUtf8.GetString(bytes, start, bytes.Length - start); }
                catch (DecoderFallbackException) { text = Encoding.Default.GetString(bytes); }
            }
            if (text.IndexOf('\0') >= 0)
                throw new InvalidDataException("it doesn't look like a plain text file");
            return text;
        }

        /// What a file looked like at a moment in time, to notice when something else changes it.
        public struct Stamp
        {
            public bool Exists;
            public DateTime Modified;
            public long Length;

            public static Stamp Of(string path)
            {
                var fi = new FileInfo(path);
                fi.Refresh();
                var s = new Stamp { Exists = fi.Exists };
                if (s.Exists) { s.Modified = fi.LastWriteTimeUtc; s.Length = fi.Length; }
                return s;
            }

            public bool SameAs(Stamp o)
            {
                return Exists == o.Exists && (!Exists || (Modified == o.Modified && Length == o.Length));
            }
        }
    }

    static class Hotkeys
    {
        public static string Describe(int mods, int key)
        {
            var parts = new List<string>();
            if ((mods & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & Native.MOD_WIN) != 0) parts.Add("Win");
            Keys k = (Keys)key;
            if (k >= Keys.D0 && k <= Keys.D9) parts.Add(((char)('0' + (k - Keys.D0))).ToString());
            else parts.Add(k.ToString());
            return string.Join("+", parts);
        }
    }

    /// "Start with Windows" via the per-user Run key (no admin, no Startup-folder shortcut).
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "Napkin";

        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool IsEnabled
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(ValueName) != null;
            }
        }

        public static void Set(bool enabled)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled) k.SetValue(ValueName, Command);
                    else k.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex) { Log.Write("Couldn't update autostart: " + ex.Message); }
        }

        /// Repairs the Run entry if the exe it points at is gone (e.g. the install moved).
        /// Leaves a working entry alone, so running a dev build doesn't take over autostart.
        public static void RefreshPath()
        {
            try
            {
                string current;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    current = k == null ? null : k.GetValue(ValueName) as string;
                if (current == null) return;
                string target = current.Trim().Trim('"');
                if (!File.Exists(target)) Set(true);
            }
            catch (Exception ex) { Log.Write("Couldn't check autostart: " + ex.Message); }
        }
    }
}
