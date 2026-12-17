param(
    [string]$InstallerPath = "",
    [switch]$SkipExplorerRestart,
    [switch]$KeepInstalled,
    [int]$TimeoutSeconds = 60
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Desktop Habitats"
$installedExe = Join-Path $installDir "DesktopHabitats.exe"
$uninstaller = Join-Path $installDir "unins000.exe"
$startLink = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Desktop Habitats.lnk"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$logDir = Join-Path $env:APPDATA "Desktop Habitats"
$logFile = Join-Path $logDir "desktop-habitats.log"
$settingsFile = Join-Path $logDir "settings.json"
$uninstallRoots = @(
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall",
    "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall",
    "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
)

if ([string]::IsNullOrEmpty($InstallerPath)) {
    $dist = Join-Path $root "dist"
    if (-not (Test-Path $dist)) {
        throw "dist folder not found. Run npm run package:win first."
    }
    $candidate = Get-ChildItem $dist -File -Filter "DesktopHabitats-Setup-*.exe" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $candidate) {
        throw "Installer not found in $dist. Run npm run package:win first."
    }
    $InstallerPath = $candidate.FullName
}
$InstallerPath = (Resolve-Path $InstallerPath).Path

function Stop-HabitatApp {
    Get-Process -Name DesktopHabitats -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}

function Get-UninstallEntries {
    $entries = @()
    foreach ($registryRoot in $uninstallRoots) {
        if (-not (Test-Path $registryRoot)) { continue }
        foreach ($key in Get-ChildItem $registryRoot -ErrorAction SilentlyContinue) {
            $item = Get-ItemProperty $key.PSPath -ErrorAction SilentlyContinue
            if ($item -and $item.DisplayName -eq "Desktop Habitats") {
                $entries += $item
            }
        }
    }
    return $entries
}

function Remove-PreviousInstallation {
    Stop-HabitatApp
    if (Test-Path $uninstaller) {
        Start-Process -FilePath $uninstaller -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -Wait | Out-Null
        Start-Sleep -Milliseconds 500
    }
    if (Test-Path $installDir) {
        Remove-Item -Recurse -Force $installDir -ErrorAction SilentlyContinue
    }
    if (Test-Path $runKey) {
        Remove-ItemProperty -Path $runKey -Name "Desktop Habitats" -ErrorAction SilentlyContinue
    }
    if (Test-Path $startLink) {
        Remove-Item -Path $startLink -Force -ErrorAction SilentlyContinue
    }
    foreach ($entry in Get-UninstallEntries) {
        if ($entry.PSPath) {
            Remove-Item -Path $entry.PSPath -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Get-LogText {
    if (-not (Test-Path $logFile)) { return "" }
    try {
        return [System.IO.File]::ReadAllText($logFile)
    } catch {
        return ""
    }
}

function Count-LogMatches([string]$Pattern) {
    $text = Get-LogText
    return [regex]::Matches($text, $Pattern).Count
}

function Wait-Until {
    param(
        [scriptblock]$Condition,
        [string]$Description,
        [int]$Timeout = $TimeoutSeconds,
        [System.Diagnostics.Process]$Process = $null
    )
    $deadline = (Get-Date).AddSeconds($Timeout)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return }
        if ($Process -and $Process.HasExited) {
            $tail = (Get-LogText)
            if ($tail.Length -gt 4000) { $tail = $tail.Substring($tail.Length - 4000) }
            throw "$Description failed: DesktopHabitats exited with code $($Process.ExitCode).`n$tail"
        }
        Start-Sleep -Milliseconds 500
    }
    $tail = (Get-LogText)
    if ($tail.Length -gt 4000) { $tail = $tail.Substring($tail.Length - 4000) }
    throw "Timed out waiting for: $Description`n$tail"
}

$app = $null
$installedByTest = $false
$hadSettings = $false
$settingsBackup = $null
$testSettingsWritten = $false
try {
    $hadSettings = Test-Path $settingsFile
    if ($hadSettings) {
        $settingsBackup = [System.IO.File]::ReadAllText($settingsFile)
    }

    Write-Host "Smoke: preparing clean installation"
    Remove-PreviousInstallation

    Write-Host "Smoke: installing $InstallerPath"
    $install = Start-Process -FilePath $InstallerPath -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=""' -Wait -PassThru
    if ($install.ExitCode -ne 0) {
        throw "Installer exited with code $($install.ExitCode)"
    }
    $installedByTest = $true

    if (-not (Test-Path $installedExe)) { throw "Installed executable not found: $installedExe" }
    if (-not (Test-Path $startLink)) { throw "Start Menu shortcut not found: $startLink" }
    $uninstallEntries = @(Get-UninstallEntries)
    if ($uninstallEntries.Count -lt 1) { throw "Apps & Features uninstall entry was not registered" }
    Write-Host "Smoke: installation layout and uninstall entry verified"

    $selfTest = Start-Process -FilePath $installedExe -ArgumentList "--self-test" -Wait -PassThru -NoNewWindow
    if ($selfTest.ExitCode -ne 0) {
        throw "Installed DesktopHabitats.exe --self-test failed with code $($selfTest.ExitCode)"
    }
    Write-Host "Smoke: installed self-test passed"

    New-Item -ItemType Directory -Force $logDir | Out-Null
    $sentinelSettings = '{"habitat":"riverscape","paused":null}'
    [System.IO.File]::WriteAllText($settingsFile, $sentinelSettings, (New-Object System.Text.UTF8Encoding($false)))
    $testSettingsWritten = $true

    Write-Host "Smoke: reinstalling over the existing installation (upgrade scenario)"
    $upgrade = Start-Process -FilePath $InstallerPath -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=""' -Wait -PassThru
    if ($upgrade.ExitCode -ne 0) {
        throw "Upgrade install exited with code $($upgrade.ExitCode)"
    }
    if (-not (Test-Path $installedExe)) { throw "Executable missing after upgrade install" }
    if (-not (Test-Path $startLink)) { throw "Start Menu shortcut missing after upgrade install" }
    if (@(Get-UninstallEntries).Count -lt 1) { throw "Uninstall entry missing after upgrade install" }
    if ([System.IO.File]::ReadAllText($settingsFile) -ne $sentinelSettings) {
        throw "Upgrade install changed saved settings"
    }
    $upgradeSelfTest = Start-Process -FilePath $installedExe -ArgumentList "--self-test" -Wait -PassThru -NoNewWindow
    if ($upgradeSelfTest.ExitCode -ne 0) {
        throw "Upgraded DesktopHabitats.exe --self-test failed with code $($upgradeSelfTest.ExitCode)"
    }
    Write-Host "Smoke: upgrade preserved settings, layout and self-test"

    if (Test-Path $logFile) { Remove-Item $logFile -Force -ErrorAction SilentlyContinue }
    $app = Start-Process -FilePath $installedExe -PassThru

    Wait-Until -Process $app -Description "scene startup" -Condition {
        (Count-LogMatches 'wallpaper host window:') -ge 1 -and
        (Count-LogMatches 'wallpaper (riverscape|reefscape) on ') -ge 1
    }
    Write-Host "Smoke: host started and loaded a scene"

    if (-not $SkipExplorerRestart) {
        $beforeHost = Count-LogMatches 'wallpaper host window:'
        $beforeScene = Count-LogMatches 'wallpaper (riverscape|reefscape) on '
        Write-Host "Smoke: restarting explorer.exe (before: host=$beforeHost scene=$beforeScene)"

        $explorers = @(Get-Process -Name explorer -ErrorAction SilentlyContinue)
        if ($explorers.Count -gt 0) {
            $explorers | Stop-Process -Force -ErrorAction SilentlyContinue
        }
        Start-Sleep -Seconds 2
        if (-not (Get-Process -Name explorer -ErrorAction SilentlyContinue)) {
            Start-Process -FilePath "explorer.exe" | Out-Null
        }

        Wait-Until -Process $app -Description "recovery after explorer restart" -Condition {
            (Count-LogMatches 'wallpaper host window:') -gt $beforeHost -and
            (Count-LogMatches 'wallpaper (riverscape|reefscape) on ') -gt $beforeScene
        }
        $recoveryText = Get-LogText
        if ($recoveryText -match 'desktop rebuild failed|explorer restart recovery failed|WebView2 initialization failed|the scene did not load') {
            throw "Explorer restart recovery logged an error.`n$recoveryText"
        }
        if ($app.HasExited) { throw "DesktopHabitats exited during explorer restart test" }
        Write-Host "Smoke: host rebuilt wallpaper windows after explorer restart"
    } else {
        Write-Host "Smoke: explorer restart test skipped"
    }

    Stop-HabitatApp
    $app = $null

    Write-Host "Smoke: uninstalling"
    if (-not (Test-Path $uninstaller)) { throw "Uninstaller not found: $uninstaller" }
    $uninstall = Start-Process -FilePath $uninstaller -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -Wait -PassThru
    if ($uninstall.ExitCode -ne 0) {
        throw "Uninstaller exited with code $($uninstall.ExitCode)"
    }
    Wait-Until -Description "uninstall cleanup" -Timeout 20 -Condition {
        -not (Test-Path $installDir) -and
        -not (Test-Path $startLink) -and
        @(Get-UninstallEntries).Count -eq 0
    }
    $installedByTest = $false
    Write-Host "Smoke: uninstall cleanup verified"
    Write-Host "Smoke: PASS"
}
finally {
    if ($app -and -not $app.HasExited) {
        Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
    }
    if (-not $KeepInstalled -and $installedByTest) {
        Stop-HabitatApp
        if (Test-Path $uninstaller) {
            try {
                Start-Process -FilePath $uninstaller -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -Wait | Out-Null
            } catch {
            }
        }
        if (Test-Path $installDir) {
            Remove-Item -Recurse -Force $installDir -ErrorAction SilentlyContinue
        }
    }
    if ($testSettingsWritten) {
        try {
            if ($hadSettings) {
                [System.IO.File]::WriteAllText($settingsFile, $settingsBackup, (New-Object System.Text.UTF8Encoding($false)))
            } elseif (Test-Path $settingsFile) {
                Remove-Item $settingsFile -Force -ErrorAction SilentlyContinue
            }
        } catch {
        }
    }
}
