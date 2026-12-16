param(
    [switch]$NoStill,
    [switch]$NoStart
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Split-Path -Parent $here
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Desktop Habitats"
$exeName = "DesktopHabitats.exe"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"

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

if (-not (Test-WebView2Runtime)) {
    Write-Warning "Microsoft Edge WebView2 Runtime was not found. Install it from https://developer.microsoft.com/microsoft-edge/webview2/"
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

$installedExe = Join-Path $installDir $exeName
New-Item -Path $runKey -Force | Out-Null
Set-ItemProperty -Path $runKey -Name "Desktop Habitats" -Value ('"' + $installedExe + '"')

if (-not $NoStart) {
    Start-Process -FilePath $installedExe
    if (-not $NoStill) {
        Write-Host "Waiting for the first frame, then setting the still desktop picture..."
        Start-Sleep -Seconds 8
        Start-Process -FilePath $installedExe -ArgumentList "--snapshot" -Wait
        Start-Sleep -Seconds 10
    }
}

Write-Host "Desktop Habitats installed: $installedExe"
Write-Host "Log: $(Join-Path $env:APPDATA 'Desktop Habitats\desktop-habitats.log')"
