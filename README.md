# Desktop Habitats

[![Desktop Habitats aquarium demo](docs/images/demo.gif)](docs/videos/demo.mp4)

Have you always wanted an aquarium? Now you can have it, right on your desktop :)

The fish react to your cursor and compete for food, while the plants sway in a slow current. There are two environments: **Riverscape**, a planted freshwater aquarium, and **Reefscape**, a saltwater tank.

![Reefscape, a saltwater tank with clownfish around an anemone](docs/images/reefscape-wide.png)

The scene is rendered live with Three.js and WebGL2. Everything runs locally, with no account or internet connection needed after setup. Desktop wallpaper support is available on **macOS and Windows**; both environments also run in a browser. The wallpaper app starts with Riverscape and remembers the environment you pick from its menu or tray.

## Install on Mac

You need macOS 13 or newer and the Xcode command line tools. To install the tools, open Terminal and run:

```sh
xcode-select --install
```

Wait for that installation to finish. Download and unzip this repository, or clone it, then open Terminal in the project folder and run:

```sh
sh wallpaper/install.sh
```

The script builds the app for your Mac, installs it at `~/Applications/Desktop Habitats.app`, and starts it. It also adds a login item so the aquarium starts when you sign in. Allow about 20 seconds for the first frame to appear.

During installation, macOS may ask whether Terminal can control System Events. This lets the installer set a still image of the aquarium as your desktop picture, underneath the animation. You can decline; the live wallpaper will still work.

You don't need Node.js for the wallpaper. If you already have it, `npm run wallpaper` runs the same installer.

## Install on Windows

You need Windows 10 or 11 (x64) and the Microsoft Edge WebView2 Runtime (already included with Windows 11 and recent Microsoft Edge installations). Download `DesktopHabitats-Setup-<version>.exe` from the repository's Releases page (for example, `v1.1.4`), or build it from the `dist/` folder. Run it normally: it installs per user at `%LOCALAPPDATA%\Programs\Desktop Habitats`, offers a Start Menu shortcut, optional desktop shortcut, optional sign-in autostart, and optional still desktop picture behind the animation. If the WebView2 Runtime is missing, the installer offers to open its download page; the app also offers that the first time it starts without the runtime. Releases are currently unsigned, so Windows may show an "Unknown publisher" or SmartScreen prompt.

The installer is built from source with Inno Setup. To build the host, the installer and a portable ZIP package, open PowerShell in the project folder and run:

```powershell
npm run package:win
```

This produces `dist\DesktopHabitats-Setup-<version>.exe`, `dist\DesktopHabitats-Portable-<version>.zip` and `dist\SHA256SUMS.txt`. The first run downloads the WebView2 SDK and Inno Setup into `%LOCALAPPDATA%\Desktop Habitats\sdk`. To build only the host executable, run `npm run build:win`.

To run the Windows smoke test locally against the built installer, use `npm run smoke:win` (or `powershell -ExecutionPolicy Bypass -File scripts/smoke-windows.ps1`). It performs a silent install, runs `--self-test`, reinstalls over the existing installation to verify the upgrade path and preserved settings, starts the app, restarts `explorer.exe` to verify that the wallpaper windows rebuild, and then runs the silent uninstall. Pass `-SkipExplorerRestart` to skip restarting the shell (useful on a desktop you are actively using). CI runs the full test on every workflow run.

For a scripted developer install without the GUI installer, run:

```powershell
powershell -ExecutionPolicy Bypass -File wallpaper/install.ps1
```

or `npm run wallpaper:win`. It builds `host/bin/DesktopHabitats.exe`, installs the app at `%LOCALAPPDATA%\Programs\Desktop Habitats`, creates a Start Menu shortcut, registers an Apps & Features uninstall entry and sign-in autostart, creates the still picture with `--capture-still`, and starts the app. Useful options: `-NoStill` keeps the current desktop picture, `-NoStart` installs without launching, `-DesktopShortcut` adds a desktop shortcut, and `-InstallWebView2` downloads the WebView2 Runtime bootstrapper when it is missing. The script needs .NET Framework 4.8, which ships with supported Windows versions, and the built-in C# compiler.

The Windows host is a native Win32/WebView2 application in `host/`. It places one click-through window per monitor behind the desktop icons, keeps the scene in an isolated WebView2 data folder, and uses the Windows cursor, power, session-lock, display and window-layout APIs for the same frame-rate policy as the Mac app. It also has a proper application/tray icon, a Start Menu entry, a still-picture capture mode (`--capture-still`), and diagnostics (`--self-test`, `--version`). Its log is at `%APPDATA%\Desktop Habitats\desktop-habitats.log`; settings are stored in `%APPDATA%\Desktop Habitats\settings.json`.

### Signing Windows builds

`host/package.ps1` supports Authenticode signing through `signtool.exe` when available, or the built-in PowerShell `Set-AuthenticodeSignature` cmdlet. Pass a certificate with:

```powershell
npm run package:win -- -PfxPath C:\path\to\cert.pfx -PfxPassword <password>
# or use a certificate already installed in the CurrentUser/LocalMachine store:
npm run package:win -- -CertThumbprint <thumbprint>
```

The same values can come from `DESKTOP_HABITATS_PFX`, `DESKTOP_HABITATS_PFX_PASSWORD` or `DESKTOP_HABITATS_CERT_THUMBPRINT`. Without a certificate the package is built unsigned and a warning is printed. The GitHub Actions workflow `.github/workflows/windows.yml` runs `npm run check`, `npm test`, builds the host, runs `--self-test`, packages the installer, uploads artifacts, and on `v*` tags creates a GitHub release. To sign in CI, set the repository secrets `WINDOWS_CERTIFICATE_BASE64` (base64-encoded PFX) and `WINDOWS_CERTIFICATE_PASSWORD`.

You don't need Node.js for the installed wallpaper.

### Windows troubleshooting

- **Log file**: `%APPDATA%\Desktop Habitats\desktop-habitats.log`. It records the WebView2 version, desktop host window, frame-rate changes, Explorer restart recovery and page errors.
- **Settings**: `%APPDATA%\Desktop Habitats\settings.json` stores the selected environment and pause state.
- **WebView2 Runtime missing**: install the Microsoft Edge WebView2 Runtime and restart Desktop Habitats. The installer and the app both offer the download page.
- **Explorer restart**: if `explorer.exe` restarts, the app watches for the new desktop window and recreates its wallpaper windows automatically. Details appear in the log.
- **Multiple monitors / scaling**: each monitor gets its own WebView2 window and its own tank. The host uses physical cursor coordinates and converts them to CSS pixels for each window; unusual mixed-DPI setups are worth checking in the log and on the desktop.
- **Still desktop picture**: the app saves `Pictures\Desktop Habitats.png` and sets it as the desktop picture. Change your desktop picture in Settings if you remove the app; the PNG stays behind.
- **Run diagnostics**: `"%LOCALAPPDATA%\Programs\Desktop Habitats\DesktopHabitats.exe" --self-test` checks the bundled scene files, host-mode pages, pointer mapping, icon resource and WebView2 Runtime. `--display-info` prints each monitor's virtual-desktop rectangle and effective DPI scale, which is useful for checking mixed-DPI layouts. `--version` prints the version.

## Use the wallpaper

Click the fish icon in the menu bar (macOS) or notification area (Windows):

- **Environment** switches every screen between Riverscape and Reefscape and remembers your choice.
- **Feed** drops ten pellets into each screen's tank, or eight in Reefscape. Uneaten pellets dissolve after 20–40 seconds of running simulation time in Riverscape and 36 seconds in Reefscape, measured from when they touch the water.
- **Pause / Resume** controls the animation. Your choice is remembered across restarts.
- **Quit** closes the app until you open it again or next sign in.

Move your cursor near the fish to see them react. Desktop icons, clicks and dragging work as usual. To feed the fish, use the menu; clicking the desktop does not drop food.

## FAQ

### Does it work on Windows or Linux?

The desktop app supports macOS and Windows. On Windows it requires the Microsoft Edge WebView2 Runtime and uses a small Win32/WebView2 host. There is no wallpaper installer for Linux; the browser preview needs a browser with WebGL2.

### Will it drain my battery?

It uses more power than a still wallpaper because it renders a 3D scene. The amount depends on your Mac, screen resolution and number of displays. There isn't a measured battery-life estimate yet.

Both scenes use the same quality profiles and stop rendering when paused or hidden. The wallpaper also responds to window coverage, battery power, Low Power Mode (macOS) or Battery Saver (Windows), and screen sleep or lock.

With the default Balanced profile, both environments use these limits:

| Desktop state | Frame rate |
| --- | --- |
| Clearly visible, plugged in or on battery | Up to 30 fps |
| Mostly covered by windows | Up to 20 fps |
| Almost entirely covered | Stopped |
| Low Power Mode, locked screen or sleeping display | Stopped |

Pause it from the menu when you want a still aquarium, or quit to close the app completely. The browser previews offer Eco, Balanced and Detail profiles; actual frame rates depend on the device and scene. Battery life has not been measured.

### Does it monitor my keystrokes?

No. The wallpaper does not listen to typing in other apps or record keystrokes. Both browser previews handle Space to pause or resume, F for fullscreen, and H to hide or show controls while the aquarium has focus.

The wallpaper reads your cursor position so the fish can react. It also checks window positions and sizes to estimate how much of the desktop is visible. It does not capture the contents of those windows, store cursor history, or send this information anywhere.

### Does it need internet access or special permissions?

Once installed, the aquarium works offline. Its code, textures and Three.js library are bundled with the app. There are no analytics or external services.

The macOS app does not request Accessibility, Input Monitoring or Screen Recording access. The optional System Events prompt during installation is for changing the still desktop picture. The Windows app uses the cursor position and window rectangles to react to the pointer and estimate coverage; it does not read window contents or keyboard input.

### Why have the fish stopped moving?

Open the fish menu (macOS) or tray menu (Windows) to see the current status. The wallpaper stops when it is almost entirely covered, in Low Power Mode / Battery Saver, and while the screen is locked or asleep.

If Reduce Motion is enabled in macOS (or Windows animations are disabled), the aquarium starts paused unless you have already saved a different choice. Choose **Resume** to animate it. Low Power Mode / Battery Saver must be turned off before animation can resume.

### Can I use multiple monitors?

Yes. Each display gets its own aquarium, and **Feed** drops food on every display. Each tank renders separately, so more displays can increase power use.

### Do I need to leave Terminal open?

No. The installed app has its own copy of the scene and runs independently. You can close Terminal once installation finishes.

### How do I update it?

Download or pull the latest source, then rerun `sh wallpaper/install.sh` on macOS. On Windows, run the new packaged `DesktopHabitats-Setup-<version>.exe` (or `powershell -ExecutionPolicy Bypass -File wallpaper/install.ps1` / `npm run package:win` and then the installer). Editing the source alone does not update the installed app. If you installed the earlier Aquatica version, the Mac installer removes its app and login item before starting Desktop Habitats. Its old still image and saved preference are left behind; the new app starts with its own preference.

### How do I remove it and get my old wallpaper back?

From the project folder, run on macOS:

```sh
sh wallpaper/uninstall.sh
```

On Windows, open Settings → Apps → Installed apps → **Desktop Habitats** → Uninstall, or run the packaged installer's uninstaller. If you installed with the PowerShell script instead, run:

```powershell
powershell -ExecutionPolicy Bypass -File wallpaper/uninstall.ps1
```

Or use `npm run unwallpaper` / `npm run unwallpaper:win`. This stops the app, removes its login item or `Run` registry entry, Start Menu/desktop shortcuts, the Apps & Features entry and the installed app.

The still image (`~/Pictures/Desktop Habitats.png` on macOS, `Pictures\Desktop Habitats.png` on Windows) stays behind, along with the desktop picture setting. Choose your previous wallpaper in Settings, then delete the image if you no longer want it. Saved pause and environment preferences are also retained.

## Try it in a browser

With Node.js 20 or newer, run this from the project folder:

```sh
npm start
```

Open [the local preview](http://127.0.0.1:8080). There is no `npm install` step; the library is included. If port 8080 is busy, run `PORT=8081 npm start` on macOS/Linux or `$env:PORT=8081; npm start` in PowerShell on Windows, and press Ctrl+C to stop the server.

- Click the water to drop food.
- Move the pointer near the fish to interact.
- Swipe or scroll through the gallery, or use the left and right arrow keys. Open the image or name to enter a scene.
- Use **Pause / Resume**, **Feed**, **Fullscreen** and **Hide controls** in either scene. **Show controls** brings the controls back.
- Press **Space** to pause or resume, **F** for fullscreen, and **H** to hide or show controls while the aquarium has focus.
- **Quality** offers Eco (20 fps), Balanced (30 fps, the default) and Detail (60 fps). The selection is shared between the two scenes and remembered. These are frame-rate caps; lower profiles also reduce rendering resolution.

Reduce Motion starts the preview paused. Serve the page over HTTP; opening `index.html` directly will not load its JavaScript modules. Any static server also works, such as `python3 -m http.server 8080 --bind 127.0.0.1` on macOS/Linux or `python -m http.server 8080 --bind 127.0.0.1` on Windows if you have Python installed.


## Credits and license

Desktop Habitats is [MIT licensed](LICENSE). Three.js 0.180.0 is bundled under its [MIT license](vendor/THREE-LICENSE.txt).

The rock, wood and sand textures come from Poly Haven under [CC0](https://polyhaven.com/license): [Rock Boulder Dry](https://polyhaven.com/a/rock_boulder_dry), [Rough Wood](https://polyhaven.com/a/rough_wood) and [Sand 01](https://polyhaven.com/a/sand_01). Reefscape's rock mesh, pore maps, coral texture and organism meshes are procedural, generated by the scripts in `tools/`.
