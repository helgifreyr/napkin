using System;
using System.Threading;
using System.Windows.Forms;

namespace Napkin
{
    static class Program
    {
        const string MutexName = @"Local\Napkin";
        const string ShowEventName = @"Local\Napkin.Show";
        const string SettingsEventName = @"Local\Napkin.Settings";
        const string QuitEventName = @"Local\Napkin.Quit";

        /// Napkin.exe               start, or show the running napkin
        /// Napkin.exe --settings    start, or show the running napkin flipped to its settings side
        /// Napkin.exe --quit        ask the running napkin to save and exit (used by the installer)
        [STAThread]
        static int Main(string[] args)
        {
            // Build-time helper: render the app icon.
            if (args.Length == 2 && args[0] == "--export-icon")
            {
                IconArt.WriteIco(args[1]);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--quit")
            {
                Signal(QuitEventName);
                return 0;
            }
            bool openSettings = args.Length == 1 && args[0] == "--settings";

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Already running: let it take focus and ask it to show itself.
                    Native.AllowSetForegroundWindow(-1);
                    Signal(openSettings ? SettingsEventName : ShowEventName);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log.Write("Unhandled UI exception: " + e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Fatal: " + e.ExceptionObject);

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (var settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsEventName))
                using (var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName))
                {
                    Application.Run(new TrayApp(showEvent, settingsEvent, quitEvent, openSettings));
                }
                mutex.ReleaseMutex();
            }
            return 0;
        }

        static void Signal(string name)
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(name)) ev.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
        }
    }
}
