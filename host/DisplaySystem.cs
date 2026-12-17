using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopHabitats
{
    internal sealed class MonitorInfo
    {
        public IntPtr Handle;
        public Native.RECT Bounds;
        public string DeviceName;
        public double Scale = 1.0;
    }

    internal static class DisplaySystem
    {
        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman",
            "WorkerW",
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow",
            "MultitaskingViewFrame",
            "ForegroundStaging",
            "TaskListThumbnailWnd",
            "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland",
            "XamlExplorerHostIslandWindow"
        };

        public static List<MonitorInfo> EnumerateMonitors()
        {
            List<MonitorInfo> monitors = new List<MonitorInfo>();
            Native.MonitorEnumProc callback = delegate(IntPtr hMonitor, IntPtr hdc, ref Native.RECT rect, IntPtr data)
            {
                Native.MONITORINFOEX info = new Native.MONITORINFOEX();
                info.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX));
                if (Native.GetMonitorInfo(hMonitor, ref info))
                {
                    MonitorInfo monitor = new MonitorInfo();
                    monitor.Handle = hMonitor;
                    monitor.Bounds = info.rcMonitor;
                    monitor.DeviceName = info.szDevice;
                    monitor.Scale = DpiScale(hMonitor);
                    monitors.Add(monitor);
                }
                return true;
            };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            monitors.Sort(delegate(MonitorInfo a, MonitorInfo b)
            {
                int byX = a.Bounds.Left.CompareTo(b.Bounds.Left);
                return byX != 0 ? byX : a.Bounds.Top.CompareTo(b.Bounds.Top);
            });
            return monitors;
        }

        private static double DpiScale(IntPtr monitor)
        {
            try
            {
                uint dpiX, dpiY;
                if (Native.GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) == 0 && dpiX > 0)
                    return dpiX / 96.0;
            }
            catch
            {
            }
            return 1.0;
        }

        public static double DpiScaleForWindow(IntPtr hwnd, double fallback)
        {
            try
            {
                uint dpi = Native.GetDpiForWindow(hwnd);
                if (dpi > 0)
                    return dpi / 96.0;
            }
            catch
            {
            }
            return fallback;
        }

        /// <summary>The window that lives behind the desktop icons, or IntPtr.Zero.</summary>
        public static IntPtr FindWallpaperParent()
        {
            IntPtr progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                // Ask Explorer to create its wallpaper WorkerW layer. The message is
                // undocumented; newer Windows builds may ignore it, in which case we
                // look for an existing WorkerW or fall back to Progman itself.
                IntPtr result;
                Native.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), 0, 1000, out result);
                Native.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out result);
            }

            IntPtr worker = IntPtr.Zero;
            Native.EnumWindowsProc callback = delegate(IntPtr top, IntPtr lParam)
            {
                IntPtr defView = Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView == IntPtr.Zero)
                    return true;

                IntPtr behind = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                if (behind != IntPtr.Zero)
                {
                    worker = behind;
                    return false;
                }
                // Windows 11 24H2+ keeps a WorkerW as a child of Progman rather than
                // creating the classic top-level WorkerW behind it. Put the scene
                // inside that WorkerW so it stays above the wallpaper layer and below
                // SHELLDLL_DefView, which owns the desktop icons.
                IntPtr childWorker = Native.FindWindowEx(top, IntPtr.Zero, "WorkerW", null);
                if (childWorker != IntPtr.Zero && Native.IsWindowVisible(childWorker))
                {
                    Native.RECT workerRect;
                    if (Native.GetWindowRect(childWorker, out workerRect) &&
                        workerRect.Width > 0 && workerRect.Height > 0)
                    {
                        worker = childWorker;
                        return false;
                    }
                }
                // On builds where DefView already lives in a WorkerW, use that parent.
                StringBuilder className = new StringBuilder(64);
                Native.GetClassName(top, className, className.Capacity);
                if (string.Equals(className.ToString(), "WorkerW", StringComparison.OrdinalIgnoreCase))
                {
                    worker = top;
                    return false;
                }
                worker = top;
                return false;
            };
            Native.EnumWindows(callback, IntPtr.Zero);

            if (worker == IntPtr.Zero)
                worker = Native.FindWindow("WorkerW", null);
            if (worker == IntPtr.Zero)
                worker = progman;

            if (worker != IntPtr.Zero)
            {
                StringBuilder name = new StringBuilder(64);
                Native.GetClassName(worker, name, name.Capacity);
                Log.Write("wallpaper host window: " + name + " (" + worker.ToInt64() + ")");
            }
            else
            {
                Log.Write("wallpaper host window: none, using a top-level window");
            }
            return worker;
        }

        public static bool IsReduceMotion()
        {
            try
            {
                int enabled = 1;
                if (Native.SystemParametersInfoInt(Native.SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0))
                    return enabled == 0;
            }
            catch
            {
            }
            return false;
        }

        public static bool IsOnBattery()
        {
            try
            {
                Native.SYSTEM_POWER_STATUS status;
                if (Native.GetSystemPowerStatus(out status))
                    return status.ACLineStatus == 0;
            }
            catch
            {
            }
            return false;
        }

        public static bool IsBatterySaver()
        {
            try
            {
                Native.SYSTEM_POWER_STATUS status;
                if (Native.GetSystemPowerStatus(out status))
                    return (status.SystemStatusFlag & 1) != 0;
            }
            catch
            {
            }
            return false;
        }

        public static List<Native.RECT> WindowBlockers(uint ownProcessId)
        {
            List<Native.RECT> blockers = new List<Native.RECT>();
            Native.EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
            {
                try
                {
                    if (!Native.IsWindowVisible(hWnd) || Native.IsIconic(hWnd))
                        return true;

                    uint pid;
                    Native.GetWindowThreadProcessId(hWnd, out pid);
                    if (pid == ownProcessId)
                        return true;

                    int cloaked;
                    if (Native.DwmGetWindowAttribute(hWnd, Native.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                        return true;

                    StringBuilder className = new StringBuilder(128);
                    Native.GetClassName(hWnd, className, className.Capacity);
                    if (ShellClasses.Contains(className.ToString()))
                        return true;

                    long exStyle = Native.GetWindowLongPtr(hWnd, Native.GWL_EXSTYLE).ToInt64();
                    if ((exStyle & Native.WS_EX_TOOLWINDOW) != 0)
                        return true;
                    if ((exStyle & Native.WS_EX_TRANSPARENT) != 0)
                        return true;

                    if ((exStyle & Native.WS_EX_LAYERED) != 0)
                    {
                        uint key;
                        byte alpha;
                        uint flags;
                        if (Native.GetLayeredWindowAttributes(hWnd, out key, out alpha, out flags))
                        {
                            if ((flags & Native.LWA_ALPHA) != 0 && alpha < 242)
                                return true;
                        }
                    }

                    Native.RECT rect;
                    if (!Native.GetWindowRect(hWnd, out rect))
                        return true;
                    if (rect.Width <= 0 || rect.Height <= 0)
                        return true;
                    if (rect.Right < -32000 || rect.Top < -32000)
                        return true;

                    blockers.Add(rect);
                }
                catch
                {
                }
                return true;
            };
            Native.EnumWindows(callback, IntPtr.Zero);
            return blockers;
        }

        /// <summary>
        /// Converts a physical cursor point into CSS pixels for one monitor.
        /// Monitor bounds and GetCursorPos are both in physical pixels; WebView2
        /// lays out CSS pixels using the monitor's effective DPI scale.
        /// </summary>
        public static bool MapPointer(
            int screenX, int screenY, Native.RECT bounds, double scale,
            out double x, out double y)
        {
            x = 0;
            y = 0;
            if (!bounds.Contains(screenX, screenY))
                return false;
            if (scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale))
                scale = 1.0;
            x = (screenX - bounds.Left) / scale;
            y = (screenY - bounds.Top) / scale;
            return true;
        }

        public static double Exposure(Native.RECT frame, List<Native.RECT> blockers)
        {
            if (blockers.Count == 0)
                return 1.0;
            const int columns = 16;
            const int rows = 10;
            int free = 0;
            for (int column = 0; column < columns; column++)
            {
                for (int row = 0; row < rows; row++)
                {
                    int x = frame.Left + (int)(frame.Width * (column + 0.5) / columns);
                    int y = frame.Top + (int)(frame.Height * (row + 0.5) / rows);
                    bool covered = false;
                    for (int index = 0; index < blockers.Count; index++)
                    {
                        if (blockers[index].Contains(x, y))
                        {
                            covered = true;
                            break;
                        }
                    }
                    if (!covered)
                        free++;
                }
            }
            return (double)free / (columns * rows);
        }
    }
}
