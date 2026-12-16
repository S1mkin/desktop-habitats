param(
    [switch]$NoStill,
    [switch]$NoStart,
    [switch]$DesktopShortcut,
    [switch]$InstallWebView2
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Split-Path -Parent $here
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Desktop Habitats"
$exeName = "DesktopHabitats.exe"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\DesktopHabitats"
$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$startMenuLink = Join-Path $startMenuDir "Desktop Habitats.lnk"
$desktopLink = Join-Path ([Environment]::GetFolderPath("Desktop")) "Desktop Habitats.lnk"

function Test-WebView2Runtime {
    $keys = @(
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        "HKCU:\Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
    )
    foreach ($key in $keys) {
        if (Test-Path $key) {
            $item = Get-ItemProperty $key -ErrorAction SilentlyContinue
            if ($item -and $item.pv) { return $true }
        }
    }
    return $false
}

function Install-WebView2Runtime {
    $url = "https://go.microsoft.com/fwlink/p/?LinkId=2124703"
    $setup = Join-Path $env:TEMP "MicrosoftEdgeWebview2Setup.exe"
    Write-Host "Downloading Microsoft Edge WebView2 Runtime..."
    $ProgressPreference = "SilentlyContinue"
    Invoke-WebRequest -Uri $url -OutFile $setup -UseBasicParsing
    Write-Host "Running the WebView2 Runtime bootstrapper..."
    $process = Start-Process -FilePath $setup -ArgumentList "/silent", "/install" -Wait -PassThru
    Remove-Item $setup -Force -ErrorAction SilentlyContinue
    if ($process.ExitCode -ne 0) {
        Write-Warning "WebView2 bootstrapper exited with code $($process.ExitCode)."
    }
}

function New-Shortcut([string]$LinkPath, [string]$TargetPath, [string]$WorkingDirectory) {
    $parent = Split-Path -Parent $LinkPath
    if (-not (Test-Path $parent)) {
        New-Item -ItemType Directory -Force $parent | Out-Null
    }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($LinkPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.WorkingDirectory = $WorkingDirectory
    $shortcut.IconLocation = "$TargetPath,0"
    $shortcut.Description = "Desktop Habitats"
    $shortcut.Save()
}

if (-not (Test-WebView2Runtime)) {
    if ($InstallWebView2) {
        Install-WebView2Runtime
    }
    if (-not (Test-WebView2Runtime)) {
        Write-Warning "Microsoft Edge WebView2 Runtime was not found. Install it from https://developer.microsoft.com/microsoft-edge/webview2/ (or rerun with -InstallWebView2)."
    }
}

Write-Host "Building Desktop Habitats..."
& (Join-Path $project "host\build.ps1")

$binDir = Join-Path $project "host\bin"
$sourceExe = Join-Path $binDir $exeName
if (-not (Test-Path $sourceExe)) {
    throw "Build did not produce $sourceExe"
}

Get-Process DesktopHabitats -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (Test-Path $installDir) {
    Remove-Item -Recurse -Force $installDir
}
New-Item -ItemType Directory -Force $installDir | Out-Null

Copy-Item $sourceExe $installDir -Force
foreach ($name in @("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll")) {
    $source = Join-Path $binDir $name
    if (-not (Test-Path $source)) { throw "Missing build output: $source" }
    Copy-Item $source $installDir -Force
}

Copy-Item (Join-Path $project "scenes") (Join-Path $installDir "scenes") -Recurse -Force
Copy-Item (Join-Path $project "ui") (Join-Path $installDir "ui") -Recurse -Force
Copy-Item (Join-Path $project "vendor") (Join-Path $installDir "vendor") -Recurse -Force
Get-ChildItem $installDir -Recurse -Directory -Filter "tests" | Remove-Item -Recurse -Force
Get-ChildItem (Join-Path $installDir "scenes") -Recurse -File -Filter "*.md" | Remove-Item -Force
Copy-Item (Join-Path $here "uninstall.ps1") (Join-Path $installDir "Uninstall.ps1") -Force

$installedExe = Join-Path $installDir $exeName
$package = Get-Content (Join-Path $project "package.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$version = [string]$package.version

New-Item -Path $runKey -Force | Out-Null
Set-ItemProperty -Path $runKey -Name "Desktop Habitats" -Value ('"' + $installedExe + '"')

New-Shortcut $startMenuLink $installedExe $installDir
if ($DesktopShortcut) {
    New-Shortcut $desktopLink $installedExe $installDir
}

New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty -Path $uninstallKey -Name "DisplayName" -Value "Desktop Habitats"
Set-ItemProperty -Path $uninstallKey -Name "DisplayVersion" -Value $version
Set-ItemProperty -Path $uninstallKey -Name "Publisher" -Value "Desktop Habitats"
Set-ItemProperty -Path $uninstallKey -Name "InstallLocation" -Value $installDir
Set-ItemProperty -Path $uninstallKey -Name "DisplayIcon" -Value ($installedExe + ",0")
Set-ItemProperty -Path $uninstallKey -Name "UninstallString" -Value ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $installDir "Uninstall.ps1") + '"')
Set-ItemProperty -Path $uninstallKey -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $uninstallKey -Name "NoRepair" -Value 1 -Type DWord

if (-not $NoStill) {
    Write-Host "Creating the still desktop picture from the first frame..."
    $capture = Start-Process -FilePath $installedExe -ArgumentList "--capture-still" -Wait -PassThru
    if ($capture.ExitCode -ne 0) {
        Write-Warning "The still picture could not be created; the live wallpaper will still work."
    }
}

if (-not $NoStart) {
    Start-Process -FilePath $installedExe
}

Write-Host "Desktop Habitats installed: $installedExe"
Write-Host "Log: $(Join-Path $env:APPDATA 'Desktop Habitats\desktop-habitats.log')"
