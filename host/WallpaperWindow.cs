using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DesktopHabitats
{
    internal sealed class WallpaperWindow
    {
        private const string ReporterScript = @"
(function () {
  const report = (text) => {
    try { window.chrome.webview.postMessage(String(text)); } catch (e) {}
  };
  for (const level of ['error', 'warn']) {
    const original = console[level];
    console[level] = (...parts) => {
      report(parts.map((part) => part && part.stack ? part.stack : part).join(' '));
      original.apply(console, parts);
    };
  }
  addEventListener('error', (event) =>
    report(`${event.message} at ${event.filename}:${event.lineno}`));
  addEventListener('unhandledrejection', (event) => report(event.reason));
})();";

        private const string PointerScript = @"
(function () {
  window.habitatPointerCount = 0;
  window.habitatPointer = (x, y) => {
    const canvas = document.querySelector('#scene');
    window.habitatPointerCount++;
    if (canvas)
      canvas.dispatchEvent(
        new PointerEvent('pointermove', { clientX: x, clientY: y, bubbles: true }));
  };
  window.habitatPointerOut = () => {
    const canvas = document.querySelector('#scene');
    if (canvas) canvas.dispatchEvent(new PointerEvent('pointerleave'));
  };
})();";

        private sealed class WallpaperForm : Form
        {
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= (int)(Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT);
                    return cp;
                }
            }

            protected override bool ShowWithoutActivation
            {
                get { return true; }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_NCHITTEST)
                {
                    m.Result = new IntPtr(Native.HTTRANSPARENT);
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private readonly Controller controller;
        private readonly MonitorInfo monitor;
        private readonly Habitat habitat;
        private WallpaperForm form;
        private WebView2 webView;
        private bool loaded;
        private bool inside;
        private bool disposed;
        private int rate;
        private bool battery;

        public MonitorInfo Monitor { get { return monitor; } }
        public bool IsLoaded { get { return loaded; } }
        public int Rate { get { return rate; } }
        public bool IsAlive
        {
            get
            {
                return !disposed && form != null && !form.IsDisposed &&
                    form.IsHandleCreated && Native.IsWindow(form.Handle);
            }
        }

        public WallpaperWindow(Controller controller, MonitorInfo monitor, Habitat habitat)
        {
            this.controller = controller;
            this.monitor = monitor;
            this.habitat = habitat;

            form = new WallpaperForm();
            form.FormBorderStyle = FormBorderStyle.None;
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(
                monitor.Bounds.Left, monitor.Bounds.Top,
                Math.Max(1, monitor.Bounds.Width), Math.Max(1, monitor.Bounds.Height));
            form.BackColor = Habitats.Background(habitat);
            form.Text = "Desktop Habitats";
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ControlBox = false;
            form.Show();
            Embed();
        }

        private void Embed()
        {
            IntPtr host = controller.WallpaperParent;
            if (host != IntPtr.Zero)
            {
                Native.SetParent(form.Handle, host);

                long style = Native.GetWindowLongPtr(form.Handle, Native.GWL_STYLE).ToInt64();
                style &= ~(long)Native.WS_POPUP;
                style |= Native.WS_CHILD | Native.WS_VISIBLE;
                Native.SetWindowLongPtr(form.Handle, Native.GWL_STYLE, new IntPtr(style));

                long exStyle = Native.GetWindowLongPtr(form.Handle, Native.GWL_EXSTYLE).ToInt64();
                exStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT;
                Native.SetWindowLongPtr(form.Handle, Native.GWL_EXSTYLE, new IntPtr(exStyle));

                Native.POINT origin = new Native.POINT();
                origin.X = monitor.Bounds.Left;
                origin.Y = monitor.Bounds.Top;
                Native.ScreenToClient(host, ref origin);
                Native.SetWindowPos(
                    form.Handle, Native.HWND_BOTTOM,
                    origin.X, origin.Y,
                    Math.Max(1, monitor.Bounds.Width), Math.Max(1, monitor.Bounds.Height),
                    Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_FRAMECHANGED);
            }
            else
            {
                Native.SetWindowPos(
                    form.Handle, Native.HWND_BOTTOM,
                    monitor.Bounds.Left, monitor.Bounds.Top,
                    Math.Max(1, monitor.Bounds.Width), Math.Max(1, monitor.Bounds.Height),
                    Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            }
        }

        public async void Initialize(CoreWebView2Environment environment)
        {
            try
            {
                webView = new WebView2();
                webView.Dock = DockStyle.Fill;
                webView.TabStop = false;
                form.Controls.Add(webView);
                await webView.EnsureCoreWebView2Async(environment);
                if (disposed)
                    return;

                CoreWebView2 core = webView.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsBuiltInErrorPageEnabled = true;

                core.SetVirtualHostNameToFolderMapping(
                    "local", controller.SceneRoot, CoreWebView2HostResourceAccessKind.Allow);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(ReporterScript);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(PointerScript);
                if (disposed)
                    return;

                core.WebMessageReceived += OnWebMessage;
                core.NavigationCompleted += OnNavigationCompleted;
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs args)
                {
                    args.Handled = true;
                };

                MakeClickThrough(webView.Handle);
                core.Navigate("https://local" + Habitats.Page(habitat));
                Log.Write("wallpaper " + Habitats.Key(habitat) + " on "
                    + monitor.Bounds.Width + "x" + monitor.Bounds.Height
                    + " at " + monitor.Bounds.Left + "," + monitor.Bounds.Top
                    + " scale " + monitor.Scale.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception error)
            {
                if (!disposed)
                    Log.Write("WebView2 initialization failed: " + error);
            }
        }

        private static void MakeClickThrough(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return;
            long exStyle = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            exStyle |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(exStyle));

            Native.EnumChildProc callback = delegate(IntPtr child, IntPtr lParam)
            {
                long childEx = Native.GetWindowLongPtr(child, Native.GWL_EXSTYLE).ToInt64();
                childEx |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE;
                Native.SetWindowLongPtr(child, Native.GWL_EXSTYLE, new IntPtr(childEx));
                return true;
            };
            Native.EnumChildWindows(hwnd, callback, IntPtr.Zero);
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            try
            {
                Log.Write("desktop-habitats page: " + args.TryGetWebMessageAsString());
            }
            catch (Exception error)
            {
                Log.Write("page message error: " + error.Message);
            }
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (!args.IsSuccess)
            {
                Log.Write("the scene did not load: " + args.WebErrorStatus);
                return;
            }
            loaded = true;
            SendState();
        }

        private void Execute(string script)
        {
            if (disposed || webView == null || webView.CoreWebView2 == null || !loaded)
                return;
            try
            {
                webView.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch (Exception error)
            {
                Log.Write("script failed: " + error.Message);
            }
        }

        public bool SetRate(int wanted)
        {
            if (wanted == rate)
                return false;
            rate = wanted;
            if (rate == 0 && inside)
            {
                Execute("typeof habitatPointerOut === 'function' && habitatPointerOut()");
                inside = false;
            }
            Log.Write("desktop-habitats: " + rate + " fps");
            SendState();
            return true;
        }

        public void SetPower(bool onBattery)
        {
            if (battery == onBattery)
                return;
            battery = onBattery;
            SendState();
        }

        private void SendState()
        {
            if (!loaded)
                return;
            Execute(
                "typeof habitatPower === 'function' && habitatPower(" + (battery ? "true" : "false") + ");" +
                "typeof habitatRate === 'function' && habitatRate(" + rate + ");");
        }

        public void Feed()
        {
            if (!loaded || rate <= 0)
                return;
            Execute("typeof habitatFeed === 'function' && habitatFeed()");
        }

        public void FlushPointer()
        {
            if (inside)
                Execute("typeof habitatPointerOut === 'function' && habitatPointerOut()");
            inside = false;
        }

        public void SetPointer(double x, double y, bool insideMonitor)
        {
            if (!loaded || rate <= 0)
                return;
            if (!insideMonitor)
            {
                FlushPointer();
                return;
            }
            inside = true;
            Execute(string.Format(CultureInfo.InvariantCulture,
                "typeof habitatPointer === 'function' && habitatPointer({0:0.0},{1:0.0})", x, y));
        }

        public double PointerScale()
        {
            try
            {
                if (form == null || form.IsDisposed || !form.IsHandleCreated)
                    return monitor.Scale;
                return DisplaySystem.DpiScaleForWindow(form.Handle, monitor.Scale);
            }
            catch
            {
                return monitor.Scale;
            }
        }

        public async Task<bool> IsSceneReadyAsync()
        {
            if (disposed || webView == null || webView.CoreWebView2 == null || !loaded)
                return false;
            try
            {
                string result = await webView.CoreWebView2.ExecuteScriptAsync(
                    "(function () { var loading = document.querySelector('#loading'); " +
                    "return Boolean(loading && loading.hidden); })()");
                return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> CaptureAsync(string path)
        {
            try
            {
                if (webView == null || webView.CoreWebView2 == null)
                    return false;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await webView.CoreWebView2.CapturePreviewAsync(
                        CoreWebView2CapturePreviewImageFormat.Png, stream);
                }
                return new FileInfo(path).Length > 0;
            }
            catch (Exception error)
            {
                Log.Write("snapshot failed: " + error.Message);
                return false;
            }
        }

        public void Close()
        {
            if (disposed)
                return;
            disposed = true;
            loaded = false;
            try
            {
                if (webView != null)
                {
                    if (webView.CoreWebView2 != null)
                    {
                        webView.CoreWebView2.WebMessageReceived -= OnWebMessage;
                        webView.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
                    }
                    webView.Dispose();
                    webView = null;
                }
            }
            catch
            {
            }
            if (form != null)
            {
                try
                {
                    if (!form.IsDisposed)
                    {
                        form.Hide();
                        form.Close();
                        form.Dispose();
                    }
                }
                catch
                {
                }
                form = null;
            }
        }
    }
}
