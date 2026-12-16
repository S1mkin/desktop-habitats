$ErrorActionPreference = "Stop"
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Desktop Habitats"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\DesktopHabitats"
$startMenuLink = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Desktop Habitats.lnk"
$desktopLink = Join-Path ([Environment]::GetFolderPath("Desktop")) "Desktop Habitats.lnk"

Get-Process DesktopHabitats -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $runKey) {
    Remove-ItemProperty -Path $runKey -Name "Desktop Habitats" -ErrorAction SilentlyContinue
}
if (Test-Path $uninstallKey) {
    Remove-Item -Path $uninstallKey -Recurse -Force -ErrorAction SilentlyContinue
}
foreach ($link in @($startMenuLink, $desktopLink)) {
    if (Test-Path $link) {
        Remove-Item -Path $link -Force -ErrorAction SilentlyContinue
    }
}
if (Test-Path $installDir) {
    Remove-Item -Recurse -Force $installDir
}

$still = Join-Path ([Environment]::GetFolderPath("MyPictures")) "Desktop Habitats.png"
Write-Host "Desktop Habitats removed."
Write-Host "Saved preferences are kept in $(Join-Path $env:APPDATA 'Desktop Habitats')."
if (Test-Path $still) {
    Write-Host "The still picture remains at $still; choose another desktop picture in Settings if needed."
}
