using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Napkin
{
    /// Persisted to %APPDATA%\Napkin\settings.json. Every public settable property is saved.
    public class Settings
    {
        public int HotkeyModifiers { get; set; }
        public int HotkeyKey { get; set; }
        public double Opacity { get; set; }
        public string FontName { get; set; }
        public float FontSize { get; set; }
        /// May contain environment variables, e.g. %APPDATA%\Napkin\notes.txt
        public string NotesPath { get; set; }
        /// Vim-style modal editing in the notes box.
        public bool VimKeys { get; set; }
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }

        public Settings()
        {
            HotkeyModifiers = Native.MOD_CONTROL | Native.MOD_SHIFT;
            HotkeyKey = (int)Keys.Space;
            Opacity = 0.90;
            FontName = "Consolas";
            FontSize = 12f;
            NotesPath = DefaultNotesPath;
        }

        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Napkin"); }
        }
        public static string FilePath { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string DefaultNotesPath { get { return Path.Combine(DataDir, "notes.txt"); } }
        public static bool Exists { get { return File.Exists(FilePath); } }

        /// Expands environment variables; a relative path is taken relative to the data folder
        /// (the app's working folder at logon is System32, which would be a bad place for notes).
        public string GetNotesPath()
        {
            string p = Environment.ExpandEnvironmentVariables(NotesPath);
            try { if (!Path.IsPathRooted(p)) p = Path.GetFullPath(Path.Combine(DataDir, p)); }
            catch (ArgumentException) { }
            return p;
        }

        /// Set when settings.json existed but couldn't be read. The broken file is kept as BackupPath.
        [ScriptIgnore] public string LoadError { get; private set; }
        [ScriptIgnore] public string BackupPath { get; private set; }

        /// The app used to be called Scratchpad; carry its data folder over on first run.
        /// If the folder can't be moved (a file is locked), copy what's there instead, and
        /// if even that fails, keep using the old notes file where it is.
        public static void MigrateFromScratchpad()
        {
            string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Scratchpad");
            string oldNotes = Path.Combine(oldDir, "notes.txt");
            if (Directory.Exists(DataDir) || !Directory.Exists(oldDir)) return;
            try
            {
                Directory.Move(oldDir, DataDir);
                Log.Write("Moved data from " + oldDir + " to " + DataDir);
            }
            catch (Exception ex)
            {
                Log.Write("Couldn't move data from " + oldDir + " (" + ex.Message + "), copying instead");
                Directory.CreateDirectory(DataDir);
                CopyIfPresent(Path.Combine(oldDir, "settings.json"), FilePath);
                if (!CopyIfPresent(oldNotes, DefaultNotesPath) && File.Exists(oldNotes))
                {
                    Settings keep = Load();
                    keep.NotesPath = oldNotes;
                    keep.Save();
                    Log.Write("Couldn't copy notes either; still using " + oldNotes);
                    return;
                }
            }
            Settings s = Load();
            if (string.Equals(s.GetNotesPath(), oldNotes, StringComparison.OrdinalIgnoreCase))
            {
                s.NotesPath = DefaultNotesPath;
                s.Save();
            }
        }

        static bool CopyIfPresent(string from, string to)
        {
            try
            {
                if (!File.Exists(from)) return false;
                File.Copy(from, to, false);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Couldn't copy " + from + ": " + ex.Message);
                return false;
            }
        }

        public static Settings Load()
        {
            Settings s = null;
            string error = null, backup = null;
            try
            {
                if (File.Exists(FilePath))
                    s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
            }
            catch (Exception ex)
            {
                error = ex.Message;
                s = null;
                // Keep the broken file so a hand-edited notes path etc. isn't lost when defaults are saved over it.
                try
                {
                    backup = FilePath + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Copy(FilePath, backup, true);
                }
                catch { backup = null; }
                Log.Write("Couldn't read settings, using defaults: " + ex.Message +
                          (backup != null ? " (kept a copy as " + backup + ")" : ""));
            }
            if (s == null) s = new Settings();
            s.LoadError = error;
            s.BackupPath = backup;
            s.Sanitize();
            return s;
        }

        void Sanitize()
        {
            var d = new Settings();
            if (!(Opacity >= 0.3 && Opacity <= 1.0)) Opacity = d.Opacity;
            if (!(FontSize >= 6 && FontSize <= 72)) FontSize = d.FontSize;
            if (string.IsNullOrWhiteSpace(FontName)) FontName = d.FontName;
            if (string.IsNullOrWhiteSpace(NotesPath)) NotesPath = d.NotesPath;
            if (HotkeyKey == 0) { HotkeyKey = d.HotkeyKey; HotkeyModifiers = d.HotkeyModifiers; }
        }

        public void Save()
        {
            try
            {
                // Hand-rolled pretty printing so the file is pleasant to edit by hand.
                var js = new JavaScriptSerializer();
                var lines = new List<string>();
                foreach (PropertyInfo p in GetType().GetProperties())
                    if (p.GetSetMethod() != null && !p.IsDefined(typeof(ScriptIgnoreAttribute), false))
                        lines.Add("  " + js.Serialize(p.Name) + ": " + js.Serialize(p.GetValue(this, null)));
                FileUtil.WriteAtomic(FilePath, "{\r\n" + string.Join(",\r\n", lines) + "\r\n}\r\n");
            }
            catch (Exception ex)
            {
                Log.Write("Couldn't save settings: " + ex.Message);
            }
        }
    }
}
