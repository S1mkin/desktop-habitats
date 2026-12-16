using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace DesktopHabitats
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool snapshot = false;
            for (int index = 0; index < args.Length; index++)
            {
                if (string.Equals(args[index], "--snapshot", StringComparison.OrdinalIgnoreCase))
                    snapshot = true;
            }

            if (snapshot)
            {
                uint message = Native.RegisterWindowMessage("DesktopHabitats.Snapshot");
                if (message != 0)
                    Native.PostMessage(Native.HWND_BROADCAST, message, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            string sceneRoot = FindSceneRoot();
            if (string.IsNullOrEmpty(sceneRoot))
            {
                Log.Write("scenes/vendor/ui were not found next to the executable");
                MessageBox.Show(
                    "Desktop Habitats could not find its scene files next to the executable.",
                    "Desktop Habitats", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\DesktopHabitats", out createdNew))
            {
                if (!createdNew)
                    return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                Log.Write("starting " + Assembly.GetExecutingAssembly().GetName().Version
                    + " from " + sceneRoot);
                AppSettings settings = AppSettings.Load();
                using (Controller controller = new Controller(settings, sceneRoot, false))
                {
                    Application.Run(controller);
                }
                GC.KeepAlive(mutex);
            }
        }

        private static string FindSceneRoot()
        {
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(directory); depth++)
            {
                if (Directory.Exists(Path.Combine(directory, "scenes")) &&
                    Directory.Exists(Path.Combine(directory, "vendor")) &&
                    Directory.Exists(Path.Combine(directory, "ui")) &&
                    File.Exists(Path.Combine(directory, "scenes", "riverscape", "wallpaper.html")))
                    return directory;
                string parent = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent == directory)
                    break;
                directory = parent;
            }
            return null;
        }
    }
}
