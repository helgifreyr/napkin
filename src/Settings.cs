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

        public string GetNotesPath() { return Environment.ExpandEnvironmentVariables(NotesPath); }

        /// The app used to be called Scratchpad; carry its data folder over on first run.
        public static void MigrateFromScratchpad()
        {
            string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Scratchpad");
            if (Directory.Exists(DataDir) || !Directory.Exists(oldDir)) return;
            try
            {
                Directory.Move(oldDir, DataDir);
                Settings s = Load();
                if (string.Equals(s.GetNotesPath(), Path.Combine(oldDir, "notes.txt"), StringComparison.OrdinalIgnoreCase))
                {
                    s.NotesPath = DefaultNotesPath;
                    s.Save();
                }
                Log.Write("Moved data from " + oldDir + " to " + DataDir);
            }
            catch (Exception ex)
            {
                Log.Write("Couldn't move data from " + oldDir + ": " + ex.Message);
            }
        }

        public static Settings Load()
        {
            Settings s = null;
            try
            {
                if (File.Exists(FilePath))
                    s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
            }
            catch (Exception ex)
            {
                Log.Write("Couldn't read settings, using defaults: " + ex.Message);
            }
            if (s == null) s = new Settings();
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
                    if (p.CanWrite)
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
