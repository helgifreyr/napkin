using System;
using System.Threading;
using System.Windows.Forms;

namespace Scratchpad
{
    static class Program
    {
        const string MutexName = @"Local\FloatingScratchpad"; // same name the PowerShell version used
        const string ShowEventName = @"Local\FloatingScratchpad.Show";
        const string QuitEventName = @"Local\FloatingScratchpad.Quit";

        [STAThread]
        static int Main(string[] args)
        {
            // Build-time helper: render the app icon.
            if (args.Length == 2 && args[0] == "--export-icon")
            {
                IconArt.WriteIco(args[1]);
                return 0;
            }
            // Ask a running instance to save and exit (used by the installer).
            if (args.Length == 1 && args[0] == "--quit")
            {
                Signal(QuitEventName);
                return 0;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Already running: let it take focus and ask it to show the pad.
                    Native.AllowSetForegroundWindow(-1);
                    Signal(ShowEventName);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log.Write("Unhandled UI exception: " + e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Fatal: " + e.ExceptionObject);

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName))
                {
                    Application.Run(new TrayApp(showEvent, quitEvent));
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
