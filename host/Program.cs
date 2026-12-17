using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace DesktopHabitats
{
    internal static class Program
    {
        private const int AttachParentProcess = -1;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        private static string Version
        {
            get
            {
                string value = Assembly.GetExecutingAssembly()
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>() != null
                        ? Assembly.GetExecutingAssembly()
                            .GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion
                        : null;
                if (string.IsNullOrEmpty(value))
                    value = Assembly.GetExecutingAssembly().GetName().Version.ToString();
                int plus = value.IndexOf('+');
                return plus >= 0 ? value.Substring(0, plus) : value;
            }
        }

        private static void WriteLine(string text)
        {
            try
            {
                Console.WriteLine(text);
            }
            catch
            {
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool snapshot = false;
            bool captureStill = false;
            bool selfTest = false;
            bool showVersion = false;
            for (int index = 0; index < args.Length; index++)
            {
                string arg = args[index];
                if (string.Equals(arg, "--snapshot", StringComparison.OrdinalIgnoreCase))
                    snapshot = true;
                else if (string.Equals(arg, "--capture-still", StringComparison.OrdinalIgnoreCase))
                    captureStill = true;
                else if (string.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
                    selfTest = true;
                else if (string.Equals(arg, "--version", StringComparison.OrdinalIgnoreCase))
                    showVersion = true;
            }

            if (snapshot || captureStill || selfTest || showVersion)
                AttachConsole(AttachParentProcess);

            if (showVersion)
            {
                WriteLine("Desktop Habitats " + Version);
                return 0;
            }

            if (selfTest)
                return RunSelfTest();

            if (snapshot)
            {
                uint message = Native.RegisterWindowMessage("DesktopHabitats.Snapshot");
                if (message != 0)
                    Native.PostMessage(Native.HWND_BROADCAST, message, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }

            string sceneRoot = FindSceneRoot();
            if (string.IsNullOrEmpty(sceneRoot))
            {
                Log.Write("scenes/vendor/ui were not found next to the executable");
                if (!captureStill)
                {
                    MessageBox.Show(
                        "Desktop Habitats could not find its scene files next to the executable.",
                        "Desktop Habitats", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    WriteLine("Scene files were not found next to the executable.");
                }
                return 1;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\DesktopHabitats", out createdNew))
            {
                if (!createdNew)
                {
                    if (captureStill)
                        WriteLine("Desktop Habitats is already running.");
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                Log.Write("starting " + Version + " from " + sceneRoot);
                AppSettings settings = AppSettings.Load();
                using (Controller controller = new Controller(settings, sceneRoot, captureStill, captureStill))
                {
                    Application.Run(controller);
                }
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        private static int RunSelfTest()
        {
            string sceneRoot = FindSceneRoot();
            if (string.IsNullOrEmpty(sceneRoot))
            {
                WriteLine("FAIL: scene files were not found");
                return 2;
            }
            WriteLine("scene root: " + sceneRoot);

            string[] required = new string[]
            {
                Path.Combine("scenes", "riverscape", "wallpaper.html"),
                Path.Combine("scenes", "reefscape", "wallpaper.html"),
                Path.Combine("scenes", "shared", "start.js"),
                Path.Combine("scenes", "reefscape", "assets", "live-rock.bin"),
                Path.Combine("ui", "icons.js"),
                Path.Combine("vendor", "three.module.js"),
                Path.Combine("vendor", "three.core.js")
            };
            for (int index = 0; index < required.Length; index++)
            {
                string path = Path.Combine(sceneRoot, required[index]);
                if (!File.Exists(path))
                {
                    WriteLine("FAIL: missing " + required[index]);
                    return 2;
                }
            }
            WriteLine("scene files: ok");

            string[] hostPages = new string[]
            {
                Path.Combine("scenes", "riverscape", "wallpaper.html"),
                Path.Combine("scenes", "reefscape", "wallpaper.html")
            };
            for (int index = 0; index < hostPages.Length; index++)
            {
                string page = File.ReadAllText(Path.Combine(sceneRoot, hostPages[index]));
                if (page.IndexOf("data-motion=\"host\"", StringComparison.Ordinal) < 0)
                {
                    WriteLine("FAIL: " + hostPages[index] + " is missing data-motion=\"host\"");
                    return 2;
                }
            }
            WriteLine("host scene contract: ok");

            try
            {
                string runtime = CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (string.IsNullOrEmpty(runtime))
                {
                    WriteLine("FAIL: WebView2 runtime was not found");
                    return 2;
                }
                WriteLine("WebView2 runtime: " + runtime);
            }
            catch (Exception error)
            {
                WriteLine("FAIL: WebView2 runtime was not found: " + error.Message);
                return 2;
            }

            if (Assembly.GetExecutingAssembly().GetManifestResourceInfo("DesktopHabitats.app.ico") == null)
            {
                WriteLine("FAIL: application icon resource is missing");
                return 2;
            }
            WriteLine("icon resource: ok");
            WriteLine("self-test: ok");
            return 0;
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
