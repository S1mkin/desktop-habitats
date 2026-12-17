using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace DesktopHabitats
{
    internal sealed class Controller : ApplicationContext
    {
        private const string BrowserArguments =
            "--disable-features=CalculateNativeWinOcclusion " +
            "--disable-background-timer-throttling " +
            "--disable-renderer-backgrounding " +
            "--disable-backgrounding-occluded-windows " +
            "--autoplay-policy=no-user-gesture-required";

        private sealed class MessageForm : Form
        {
            public event Action<Message> MessageReceived;

            protected override void SetVisibleCore(bool value)
            {
                // The controller only needs a window handle, not a visible window.
                base.SetVisibleCore(false);
            }

            protected override void WndProc(ref Message m)
            {
                Action<Message> handler = MessageReceived;
                if (handler != null)
                    handler(m);
                base.WndProc(ref m);
            }
        }

        private readonly AppSettings settings;
        private readonly string sceneRoot;
        private readonly uint ownProcessId;
        private IntPtr wallpaperParent;
        private readonly uint snapshotMessage;
        private readonly uint taskbarCreatedMessage;
        private readonly MessageForm messageForm;
        private readonly List<WallpaperWindow> windows = new List<WallpaperWindow>();
        private List<IntPtr> layout = new List<IntPtr>();

        private CoreWebView2Environment environment;
        private bool environmentFailed;
        private NotifyIcon tray;
        private ContextMenuStrip menu;
        private ToolStripMenuItem stateItem;
        private ToolStripMenuItem feedItem;
        private ToolStripMenuItem pauseItem;
        private ToolStripMenuItem stillItem;
        private readonly Dictionary<Habitat, ToolStripMenuItem> habitatItems =
            new Dictionary<Habitat, ToolStripMenuItem>();
        private readonly IntPtr[] powerNotifications = new IntPtr[3];
        private Timer pointerTimer;
        private Timer exposureTimer;
        private Timer parentWatchdogTimer;
        private Timer rebuildDebounceTimer;
        private bool rebuilding;
        private bool rebuildPending;
        private string rebuildReason = "explorer restarted";
        private int pointerRate;
        private Native.POINT lastPoint;
        private bool hasLastPoint;
        private Habitat habitat;
        private bool stopped;
        private bool lowPower;
        private bool sessionActive = true;
        private bool displayOn = true;
        private bool suspended;
        private int applied;
        private bool snapshotting;
        private bool disposed;
        private readonly bool exitAfterCapture;

        public IntPtr WallpaperParent { get { return wallpaperParent; } }
        public string SceneRoot { get { return sceneRoot; } }

        public Controller(AppSettings settings, string sceneRoot, bool snapshotOnStart, bool exitAfterCapture)
        {
            this.settings = settings;
            this.sceneRoot = sceneRoot;
            this.exitAfterCapture = exitAfterCapture;
            this.habitat = settings.Habitat;
            bool reduceMotion = DisplaySystem.IsReduceMotion();
            this.stopped = settings.Paused.HasValue ? settings.Paused.Value : reduceMotion;

            ownProcessId = (uint)Process.GetCurrentProcess().Id;
            snapshotMessage = Native.RegisterWindowMessage("DesktopHabitats.Snapshot");
            taskbarCreatedMessage = Native.RegisterWindowMessage("TaskbarCreated");
            wallpaperParent = IntPtr.Zero;

            BuildMenu();

            messageForm = new MessageForm();
            messageForm.MessageReceived += OnMessage;
            IntPtr handle = messageForm.Handle;

            Guid acGuid = Native.GUID_ACDC_POWER_SOURCE;
            powerNotifications[0] = Native.RegisterPowerSettingNotification(handle, ref acGuid, 0);
            Guid displayGuid = Native.GUID_CONSOLE_DISPLAY_STATE;
            powerNotifications[1] = Native.RegisterPowerSettingNotification(handle, ref displayGuid, 0);
            Guid savingGuid = Native.GUID_POWER_SAVING_STATUS;
            powerNotifications[2] = Native.RegisterPowerSettingNotification(handle, ref savingGuid, 0);
            Native.WTSRegisterSessionNotification(handle, 0);

            parentWatchdogTimer = new Timer();
            parentWatchdogTimer.Interval = 2000;
            parentWatchdogTimer.Tick += delegate { CheckWallpaperParent(); };
            parentWatchdogTimer.Start();

            // Start once the WinForms message loop is running, so every WebView2
            // continuation stays on the UI thread.
            BeginInvoke(delegate { InitializeEnvironmentAsync(); });

            if (snapshotOnStart)
                BeginInvoke(delegate { SnapshotAsync(); });
        }

        private void BeginInvoke(Action action)
        {
            try
            {
                if (messageForm != null && messageForm.IsHandleCreated)
                    messageForm.BeginInvoke(action);
            }
            catch
            {
            }
        }

        private async void InitializeEnvironmentAsync()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.WebViewDataDirectory);
                CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                    BrowserArguments, null, null, false, null);
                environment = await CoreWebView2Environment.CreateAsync(
                    null, AppPaths.WebViewDataDirectory, options);
                Log.Write("WebView2 environment ready: " + environment.BrowserVersionString);
                Build();
            }
            catch (Exception error)
            {
                environmentFailed = true;
                Log.Write("WebView2 environment failed: " + error);
                if (exitAfterCapture)
                {
                    ExitThread();
                    return;
                }
                UpdateMenu();
                DialogResult answer = MessageBox.Show(
                    "Desktop Habitats needs the Microsoft Edge WebView2 Runtime.\r\n\r\n" +
                    "Open the download page now to install it?\r\n\r\n" + error.Message,
                    "Desktop Habitats", MessageBoxButtons.YesNo, MessageBoxIcon.Error);
                if (answer == DialogResult.Yes)
                    OpenUrl("https://developer.microsoft.com/microsoft-edge/webview2/");
            }
        }

        private void Build()
        {
            if (environment == null)
                return;

            wallpaperParent = DisplaySystem.FindWallpaperParent();
            List<MonitorInfo> monitors = DisplaySystem.EnumerateMonitors();
            layout = new List<IntPtr>();
            for (int index = 0; index < monitors.Count; index++)
            {
                IntPtr key = IntPtr.Zero;
                key = new IntPtr(
                    ((long)monitors[index].Bounds.Left << 32) ^
                    ((long)monitors[index].Bounds.Top << 16) ^
                    ((long)monitors[index].Bounds.Width << 4) ^
                    monitors[index].Bounds.Height);
                layout.Add(key);
            }

            CloseWindows();
            for (int index = 0; index < monitors.Count; index++)
            {
                WallpaperWindow window = new WallpaperWindow(this, monitors[index], habitat);
                windows.Add(window);
                window.Initialize(environment);
            }
            applied = 0;
            hasLastPoint = false;
            ApplyRate();
        }

        private void CloseWindows()
        {
            for (int index = 0; index < windows.Count; index++)
                windows[index].Close();
            windows.Clear();
        }

        private bool DisplayLayoutChanged()
        {
            if (environment == null)
                return false;
            List<MonitorInfo> monitors = DisplaySystem.EnumerateMonitors();
            if (monitors.Count != windows.Count)
                return true;
            for (int index = 0; index < monitors.Count; index++)
            {
                MonitorInfo monitor = monitors[index];
                MonitorInfo current = windows[index].Monitor;
                if (monitor.Bounds.Left != current.Bounds.Left ||
                    monitor.Bounds.Top != current.Bounds.Top ||
                    monitor.Bounds.Width != current.Bounds.Width ||
                    monitor.Bounds.Height != current.Bounds.Height ||
                    !string.Equals(monitor.DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase) ||
                    Math.Abs(monitor.Scale - current.Scale) > 0.001)
                    return true;
            }
            return false;
        }

        private void RefreshIfDisplayChanged()
        {
            if (DisplayLayoutChanged())
                ScheduleRebuild("display layout changed");
        }

        private void OnMessage(Message m)
        {
            if (m.Msg == (int)snapshotMessage && snapshotMessage != 0)
            {
                SnapshotAsync();
                return;
            }

            if (taskbarCreatedMessage != 0 && unchecked((uint)m.Msg) == taskbarCreatedMessage)
            {
                BeginInvoke(delegate { ScheduleRebuild("explorer restarted"); });
                return;
            }

            if (m.Msg == Native.WM_POWERBROADCAST)
            {
                int reason = m.WParam.ToInt32();
                if (reason == Native.PBT_APMSUSPEND)
                {
                    suspended = true;
                    ApplyRate();
                }
                else if (reason == Native.PBT_APMRESUMEAUTOMATIC)
                {
                    suspended = false;
                    ApplyRate();
                }
                else if (reason == Native.PBT_POWERSETTINGCHANGE)
                {
                    if (m.LParam != IntPtr.Zero)
                    {
                        Native.POWERBROADCAST_SETTING setting =
                            (Native.POWERBROADCAST_SETTING)Marshal.PtrToStructure(
                                m.LParam, typeof(Native.POWERBROADCAST_SETTING));
                        if (setting.PowerSetting == Native.GUID_CONSOLE_DISPLAY_STATE)
                        {
                            displayOn = setting.Data != 0;
                            ApplyRate();
                        }
                        else if (setting.PowerSetting == Native.GUID_ACDC_POWER_SOURCE ||
                                 setting.PowerSetting == Native.GUID_POWER_SAVING_STATUS)
                        {
                            ApplyRate();
                        }
                    }
                }
                return;
            }

            if (m.Msg == Native.WM_WTSSESSION_CHANGE)
            {
                int reason = m.WParam.ToInt32();
                if (reason == Native.WTS_SESSION_LOCK ||
                    reason == Native.WTS_CONSOLE_DISCONNECT ||
                    reason == Native.WTS_REMOTE_DISCONNECT)
                    sessionActive = false;
                else if (reason == Native.WTS_SESSION_UNLOCK ||
                         reason == Native.WTS_CONSOLE_CONNECT ||
                         reason == Native.WTS_REMOTE_CONNECT)
                    sessionActive = true;
                ApplyRate();
                return;
            }

            if (m.Msg == Native.WM_DISPLAYCHANGE || m.Msg == Native.WM_DPICHANGED)
            {
                BeginInvoke(RefreshIfDisplayChanged);
                return;
            }

            if (m.Msg == Native.WM_SETTINGCHANGE)
            {
                if (!settings.Paused.HasValue)
                {
                    bool reduceMotion = DisplaySystem.IsReduceMotion();
                    if (reduceMotion != stopped)
                    {
                        stopped = reduceMotion;
                        ApplyRate();
                    }
                }
                return;
            }
        }

        private void CheckWallpaperParent()
        {
            if (disposed || environment == null || rebuilding || windows.Count == 0)
                return;

            bool lost = wallpaperParent != IntPtr.Zero && !Native.IsWindow(wallpaperParent);
            if (!lost && wallpaperParent == IntPtr.Zero && Native.FindWindow("Progman", null) != IntPtr.Zero)
                lost = true;
            if (!lost)
            {
                for (int index = 0; index < windows.Count; index++)
                {
                    if (!windows[index].IsAlive)
                    {
                        lost = true;
                        break;
                    }
                }
            }
            if (!lost && DisplayLayoutChanged())
            {
                ScheduleRebuild("display layout changed");
                return;
            }
            if (lost)
                ScheduleRebuild("desktop host lost");
        }

        private void ScheduleRebuild(string reason)
        {
            if (disposed || environment == null)
                return;
            rebuildReason = reason;
            if (rebuildDebounceTimer == null)
            {
                rebuildDebounceTimer = new Timer();
                rebuildDebounceTimer.Interval = 1200;
                rebuildDebounceTimer.Tick += delegate
                {
                    rebuildDebounceTimer.Stop();
                    RebuildWallpaperWindows();
                };
            }
            // Explorer can broadcast TaskbarCreated more than once, and the watchdog
            // may notice the old parent in the same burst. Coalesce them.
            rebuildDebounceTimer.Stop();
            rebuildDebounceTimer.Start();
        }

        private async void RebuildWallpaperWindows()
        {
            if (disposed || environment == null)
                return;
            if (rebuilding)
            {
                rebuildPending = true;
                return;
            }
            rebuilding = true;
            rebuildPending = false;
            try
            {
                Log.Write(rebuildReason + "; waiting for the desktop window");
                for (int attempt = 0; attempt < 40 && !disposed; attempt++)
                {
                    IntPtr progman = Native.FindWindow("Progman", null);
                    if (progman != IntPtr.Zero &&
                        Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                        break;
                    await Task.Delay(250);
                }
                if (disposed)
                    return;
                Log.Write("desktop ready; rebuilding wallpaper windows");
                Build();
            }
            catch (Exception error)
            {
                Log.Write("desktop rebuild failed: " + error);
            }
            finally
            {
                rebuilding = false;
                if (rebuildPending && !disposed)
                    ScheduleRebuild(rebuildReason);
            }
        }

        private void ApplyRate()
        {
            if (environment == null || disposed)
                return;

            bool battery = DisplaySystem.IsOnBattery();
            lowPower = DisplaySystem.IsBatterySaver();
            bool awake = sessionActive && displayOn && !suspended;
            bool still = stopped || lowPower || !awake;
            int full = battery ? 30 : 60;

            List<Native.RECT> blockers = (still || snapshotting)
                ? new List<Native.RECT>()
                : DisplaySystem.WindowBlockers(ownProcessId);

            int nextApplied = 0;
            bool changed = false;
            for (int index = 0; index < windows.Count; index++)
            {
                WallpaperWindow window = windows[index];
                double showing = (still || snapshotting)
                    ? 1.0
                    : DisplaySystem.Exposure(window.Monitor.Bounds, blockers);
                int rate;
                if (snapshotting)
                    rate = 60;
                else if (still || showing < 0.15)
                    rate = 0;
                else if (showing < 0.4)
                    rate = 20;
                else
                    rate = full;

                window.SetPower(battery);
                if (window.SetRate(rate))
                    changed = true;
                if (rate > nextApplied)
                    nextApplied = rate;
            }
            applied = nextApplied;
            if (changed)
                hasLastPoint = false;
            UpdateTimers(!still && !snapshotting);
        }

        private void UpdateTimers(bool pollExposure)
        {
            int wanted = Math.Min(30, applied);
            if (wanted != pointerRate)
            {
                if (pointerTimer != null)
                {
                    pointerTimer.Stop();
                    pointerTimer.Dispose();
                    pointerTimer = null;
                }
                pointerRate = wanted;
                if (wanted > 0)
                {
                    pointerTimer = new Timer();
                    pointerTimer.Interval = Math.Max(1, 1000 / wanted);
                    pointerTimer.Tick += delegate { TrackPointer(); };
                    pointerTimer.Start();
                }
            }

            if (!pollExposure)
            {
                if (exposureTimer != null)
                {
                    exposureTimer.Stop();
                    exposureTimer.Dispose();
                    exposureTimer = null;
                }
            }
            else if (exposureTimer == null)
            {
                exposureTimer = new Timer();
                exposureTimer.Interval = 1000;
                exposureTimer.Tick += delegate { ApplyRate(); };
                exposureTimer.Start();
            }
        }

        private void TrackPointer()
        {
            if (windows.Count == 0)
                return;
            Native.POINT point;
            if (!Native.GetCursorPos(out point))
                return;
            if (hasLastPoint &&
                Math.Abs(point.X - lastPoint.X) <= 0 &&
                Math.Abs(point.Y - lastPoint.Y) <= 0)
                return;
            lastPoint = point;
            hasLastPoint = true;

            for (int index = 0; index < windows.Count; index++)
            {
                WallpaperWindow window = windows[index];
                double x;
                double y;
                if (DisplaySystem.MapPointer(
                        point.X, point.Y, window.Monitor.Bounds, window.PointerScale(), out x, out y))
                {
                    window.SetPointer(x, y, true);
                }
                else
                {
                    window.SetPointer(0, 0, false);
                }
            }
        }

        // ---- Tray menu -------------------------------------------------------

        private void BuildMenu()
        {
            menu = new ContextMenuStrip();

            stateItem = new ToolStripMenuItem("Starting…");
            stateItem.Enabled = false;
            menu.Items.Add(stateItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem environmentItem = new ToolStripMenuItem("Environment");
            for (int index = 0; index < Habitats.All.Length; index++)
            {
                Habitat choice = Habitats.All[index];
                ToolStripMenuItem item = new ToolStripMenuItem(Habitats.Title(choice));
                item.Click += delegate
                {
                    if (choice != habitat)
                    {
                        habitat = choice;
                        settings.Habitat = choice;
                        settings.Save();
                        if (tray != null)
                            tray.Text = "Desktop Habitats · " + Habitats.Title(choice);
                        if (environment != null)
                            Build();
                    }
                };
                habitatItems[choice] = item;
                environmentItem.DropDownItems.Add(item);
            }
            menu.Items.Add(environmentItem);
            menu.Items.Add(new ToolStripSeparator());

            feedItem = new ToolStripMenuItem("Feed");
            feedItem.Click += delegate
            {
                for (int index = 0; index < windows.Count; index++)
                    windows[index].Feed();
            };
            menu.Items.Add(feedItem);

            pauseItem = new ToolStripMenuItem("Pause");
            pauseItem.Click += delegate
            {
                stopped = !stopped;
                settings.Paused = stopped;
                settings.Save();
                ApplyRate();
            };
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());

            stillItem = new ToolStripMenuItem("Set still desktop picture");
            stillItem.Click += delegate { SnapshotAsync(); };
            menu.Items.Add(stillItem);

            ToolStripMenuItem quitItem = new ToolStripMenuItem("Quit");
            quitItem.Click += delegate { Quit(); };
            menu.Items.Add(quitItem);

            menu.Opening += delegate { UpdateMenu(); };

            tray = new NotifyIcon();
            tray.Icon = LoadAppIcon();
            tray.Text = "Desktop Habitats · " + Habitats.Title(habitat);
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            UpdateMenu();
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                using (Stream stream = typeof(Controller).Assembly.GetManifestResourceStream("DesktopHabitats.app.ico"))
                {
                    if (stream != null)
                        return new Icon(stream);
                }
            }
            catch (Exception error)
            {
                Log.Write("could not load icon resource: " + error.Message);
            }
            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null)
                    return associated;
            }
            catch
            {
            }
            return CreateFallbackIcon();
        }

        private static Icon CreateFallbackIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush body = new SolidBrush(Color.FromArgb(236, 160, 66)))
                    {
                        g.FillEllipse(body, 4, 9, 19, 14);
                        Point[] tail = new Point[] {
                            new Point(20, 16), new Point(30, 8), new Point(30, 24)
                        };
                        g.FillPolygon(body, tail);
                    }
                    using (SolidBrush eye = new SolidBrush(Color.FromArgb(8, 14, 12)))
                    {
                        g.FillEllipse(eye, 8, 13, 3, 3);
                    }
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(handle))
                        return (Icon)temporary.Clone();
                }
                finally
                {
                    Native.DestroyIcon(handle);
                }
            }
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception error)
            {
                Log.Write("could not open " + url + ": " + error.Message);
            }
        }

        private void UpdateMenu()
        {
            if (menu == null || menu.IsDisposed)
                return;
            foreach (KeyValuePair<Habitat, ToolStripMenuItem> pair in habitatItems)
                pair.Value.Checked = pair.Key == habitat;

            bool reduceMotion = DisplaySystem.IsReduceMotion();
            if (environmentFailed)
                stateItem.Text = "WebView2 Runtime is not available";
            else if (lowPower)
                stateItem.Text = "Still, for Battery Saver";
            else if (stopped)
                stateItem.Text = reduceMotion && !settings.Paused.HasValue
                    ? "Paused, for Reduce Motion" : "Paused";
            else if (!sessionActive || !displayOn || suspended)
                stateItem.Text = "Still, the screen is off or locked";
            else if (applied == 0)
                stateItem.Text = "Resting behind your windows";
            else
                stateItem.Text = "Running at " + applied + " frames a second";

            pauseItem.Text = stopped ? "Resume" : "Pause";
            pauseItem.Enabled = !lowPower && !environmentFailed;
            feedItem.Enabled = applied > 0 && !environmentFailed;
            stillItem.Enabled = windows.Count > 0 && !environmentFailed && !snapshotting;
        }

        private async void SnapshotAsync()
        {
            if (snapshotting || windows.Count == 0)
                return;
            snapshotting = true;
            UpdateMenu();
            Log.Write("capturing still desktop picture");
            ApplyRate();
            bool ready = false;
            for (int attempt = 0; attempt < 120 && !disposed; attempt++)
            {
                if (windows.Count > 0 && await windows[0].IsSceneReadyAsync())
                {
                    ready = true;
                    break;
                }
                await Task.Delay(250);
            }
            bool saved = false;
            if (ready && windows.Count > 0)
            {
                await Task.Delay(250);
                saved = await windows[0].CaptureAsync(AppPaths.StillPicture);
            }
            else if (!ready)
            {
                Log.Write("scene did not become ready for the still picture");
            }
            snapshotting = false;
            ApplyRate();
            if (saved)
            {
                try
                {
                    Native.SystemParametersInfoString(
                        Native.SPI_SETDESKWALLPAPER, 0, AppPaths.StillPicture,
                        Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE);
                    Log.Write("still desktop picture set: " + AppPaths.StillPicture);
                }
                catch (Exception error)
                {
                    Log.Write("could not set still picture: " + error.Message);
                }
            }
            if (exitAfterCapture)
            {
                ExitThread();
                return;
            }
            UpdateMenu();
        }

        private void Quit()
        {
            if (disposed)
                return;
            ExitThread();
        }

        public void DisposeController()
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                if (pointerTimer != null)
                {
                    pointerTimer.Stop();
                    pointerTimer.Dispose();
                    pointerTimer = null;
                }
                if (exposureTimer != null)
                {
                    exposureTimer.Stop();
                    exposureTimer.Dispose();
                    exposureTimer = null;
                }
                if (parentWatchdogTimer != null)
                {
                    parentWatchdogTimer.Stop();
                    parentWatchdogTimer.Dispose();
                    parentWatchdogTimer = null;
                }
                if (rebuildDebounceTimer != null)
                {
                    rebuildDebounceTimer.Stop();
                    rebuildDebounceTimer.Dispose();
                    rebuildDebounceTimer = null;
                }
            }
            catch
            {
            }
            CloseWindows();
            try
            {
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.Dispose();
                    tray = null;
                }
                if (menu != null)
                {
                    menu.Dispose();
                    menu = null;
                }
            }
            catch
            {
            }
            try
            {
                if (messageForm != null && messageForm.IsHandleCreated)
                {
                    Native.WTSUnRegisterSessionNotification(messageForm.Handle);
                    for (int index = 0; index < powerNotifications.Length; index++)
                    {
                        if (powerNotifications[index] != IntPtr.Zero)
                            Native.UnregisterPowerSettingNotification(powerNotifications[index]);
                    }
                }
                if (messageForm != null)
                {
                    messageForm.Dispose();
                }
            }
            catch
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            DisposeController();
            base.Dispose(disposing);
        }

        protected override void ExitThreadCore()
        {
            DisposeController();
            base.ExitThreadCore();
        }
    }
}
