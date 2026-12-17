param(
    [switch]$SkipBuild,
    [string]$OutputDirectory = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [string]$CertThumbprint = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$SkipPortableZip,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$hostDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $hostDir
$innoVersion = "6.7.4"

if ([string]::IsNullOrEmpty($OutputDirectory)) {
    $OutputDirectory = Join-Path $projectDir "dist"
}
if ([string]::IsNullOrEmpty($PfxPath)) { $PfxPath = $env:DESKTOP_HABITATS_PFX }
if ([string]::IsNullOrEmpty($PfxPassword)) { $PfxPassword = $env:DESKTOP_HABITATS_PFX_PASSWORD }
if ([string]::IsNullOrEmpty($CertThumbprint)) { $CertThumbprint = $env:DESKTOP_HABITATS_CERT_THUMBPRINT }

$package = Get-Content (Join-Path $projectDir "package.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$version = [string]$package.version

if (-not $SkipBuild) {
    & (Join-Path $hostDir "build.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Host build failed." }
}

$binDir = Join-Path $hostDir "bin"
foreach ($name in @("DesktopHabitats.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll")) {
    $path = Join-Path $binDir $name
    if (-not (Test-Path $path)) { throw "Missing build output: $path" }
}

New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$distDir = (Resolve-Path $OutputDirectory).Path
$payloadDir = Join-Path $distDir "payload"
if (Test-Path $payloadDir) {
    Remove-Item -Recurse -Force $payloadDir
}
New-Item -ItemType Directory -Force $payloadDir | Out-Null

foreach ($name in @("DesktopHabitats.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll")) {
    Copy-Item (Join-Path $binDir $name) $payloadDir -Force
}
Copy-Item (Join-Path $projectDir "scenes") (Join-Path $payloadDir "scenes") -Recurse -Force
Copy-Item (Join-Path $projectDir "ui") (Join-Path $payloadDir "ui") -Recurse -Force
Copy-Item (Join-Path $projectDir "vendor") (Join-Path $payloadDir "vendor") -Recurse -Force
Copy-Item (Join-Path $projectDir "LICENSE") (Join-Path $payloadDir "LICENSE.txt") -Force
Get-ChildItem $payloadDir -Recurse -Directory -Filter "tests" | Remove-Item -Recurse -Force
Get-ChildItem (Join-Path $payloadDir "scenes") -Recurse -File -Filter "*.md" | Remove-Item -Force

$useSigning = (-not [string]::IsNullOrEmpty($PfxPath)) -or (-not [string]::IsNullOrEmpty($CertThumbprint))

function Find-SignTool {
    if (-not [string]::IsNullOrEmpty($env:SIGNTOOL_PATH) -and (Test-Path $env:SIGNTOOL_PATH)) {
        return $env:SIGNTOOL_PATH
    }
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $versions = @(Get-ChildItem $kitsRoot -Directory | Sort-Object Name -Descending)
        foreach ($folder in $versions) {
            $candidate = Join-Path $folder.FullName "x64\signtool.exe"
            if (Test-Path $candidate) { return $candidate }
        }
    }
    return $null
}

function Import-SigningCertificate {
    if (-not [string]::IsNullOrEmpty($CertThumbprint)) {
        $found = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue |
            Where-Object { $_.Thumbprint -eq $CertThumbprint } | Select-Object -First 1
        if (-not $found) { throw "Code signing certificate $CertThumbprint was not found." }
        return @{ Certificate = $found; Imported = $false }
    }
    if (-not (Test-Path $PfxPath)) { throw "Code signing PFX was not found: $PfxPath" }
    if ([string]::IsNullOrEmpty($PfxPassword)) {
        $secure = New-Object System.Security.SecureString
    } else {
        $secure = ConvertTo-SecureString -String $PfxPassword -AsPlainText -Force
    }
    $cert = Import-PfxCertificate -FilePath $PfxPath -CertStoreLocation Cert:\CurrentUser\My -Password $secure
    return @{ Certificate = $cert; Imported = $true }
}

function Sign-File([string]$File) {
    if (-not $useSigning) { return }
    $signTool = Find-SignTool
    if ($signTool -and -not [string]::IsNullOrEmpty($PfxPath)) {
        $signArgs = @("sign", "/fd", "SHA256")
        if (-not [string]::IsNullOrEmpty($TimestampUrl)) {
            $signArgs += @("/tr", $TimestampUrl, "/td", "SHA256")
        }
        $signArgs += @("/f", $PfxPath)
        if (-not [string]::IsNullOrEmpty($PfxPassword)) {
            $signArgs += @("/p", $PfxPassword)
        }
        $signArgs += $File
        & $signTool @signArgs | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $File" }
        Write-Host "Signed $File (signtool)"
        return
    }

    $imported = Import-SigningCertificate
    try {
        $signParams = @{
            FilePath = $File
            Certificate = $imported.Certificate
            HashAlgorithm = "SHA256"
        }
        if (-not [string]::IsNullOrEmpty($TimestampUrl)) {
            $signParams.TimestampServer = $TimestampUrl
        }
        $result = Set-AuthenticodeSignature @signParams
        if ($result.Status -notin @("Valid", "UnknownError", "NotTrusted")) {
            throw "Authenticode signing failed for $File`: $($result.Status) $($result.StatusMessage)"
        }
        Write-Host "Signed $File ($($result.Status))"
    } finally {
        if ($imported.Imported) {
            Remove-Item ("Cert:\CurrentUser\My\" + $imported.Certificate.Thumbprint) -ErrorAction SilentlyContinue
        }
    }
}

if (-not $useSigning) {
    Write-Warning "Code signing skipped: pass -PfxPath/-PfxPassword or -CertThumbprint (or set DESKTOP_HABITATS_* environment variables)."
}

$exeToSign = Join-Path $payloadDir "DesktopHabitats.exe"
Sign-File $exeToSign

$artifacts = @()

if (-not $SkipInstaller) {
    $innoRoot = Join-Path $env:LOCALAPPDATA "Desktop Habitats\sdk"
    $innoDir = Join-Path $innoRoot "InnoSetup-$innoVersion"
    $iscc = Join-Path $innoDir "ISCC.exe"
    if (-not (Test-Path $iscc)) {
        New-Item -ItemType Directory -Force $innoRoot | Out-Null
        $setup = Join-Path $innoRoot "innosetup-$innoVersion.exe"
        if (-not (Test-Path $setup)) {
            Write-Host "Downloading Inno Setup $innoVersion..."
            $ProgressPreference = "SilentlyContinue"
            $tag = "is-" + ($innoVersion -replace '\.', '_')
            $url = "https://github.com/jrsoftware/issrc/releases/download/$tag/innosetup-$innoVersion.exe"
            Invoke-WebRequest -Uri $url -OutFile $setup -UseBasicParsing
        }
        Write-Host "Installing Inno Setup into $innoDir..."
        $installArgs = @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/CURRENTUSER", ('/DIR="' + $innoDir + '"'))
        $process = Start-Process -FilePath $setup -ArgumentList $installArgs -Wait -PassThru
        if ($process.ExitCode -ne 0 -or -not (Test-Path $iscc)) {
            throw "Inno Setup installation failed (exit code $($process.ExitCode))."
        }
    }

    $iconFile = Join-Path $hostDir "Assets\desktop-habitats.ico"
    $licenseFile = Join-Path $projectDir "LICENSE"
    $issFile = Join-Path $hostDir "installer.iss"
    $isccArgs = @(
        "/Q",
        "/DAppVersion=$version",
        "/DPayloadDir=$payloadDir",
        "/DOutputDir=$distDir",
        "/DIconFile=$iconFile",
        "/DLicenseFile=$licenseFile",
        $issFile
    )
    Write-Host "Compiling installer with Inno Setup..."
    & $iscc @isccArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE" }

    $setupPath = Join-Path $distDir "DesktopHabitats-Setup-$version.exe"
    if (-not (Test-Path $setupPath)) { throw "Installer was not produced: $setupPath" }
    Sign-File $setupPath
    $artifacts += $setupPath
}

if (-not $SkipPortableZip) {
    $zipPath = Join-Path $distDir "DesktopHabitats-Portable-$version.zip"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path (Join-Path $payloadDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    $artifacts += $zipPath
}

function Get-Sha256Hex([string]$Path) {
    $algorithm = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try {
            $bytes = $algorithm.ComputeHash($stream)
        } finally {
            $stream.Dispose()
        }
    } finally {
        $algorithm.Dispose()
    }
    return ([BitConverter]::ToString($bytes)).Replace("-", "").ToLowerInvariant()
}

$checksumLines = @()
foreach ($artifact in $artifacts) {
    $hash = Get-Sha256Hex $artifact
    $checksumLines += "$hash  $(Split-Path -Leaf $artifact)"
    Write-Host ("Built {0} ({1:N0} bytes)" -f (Split-Path -Leaf $artifact), (Get-Item $artifact).Length)
}
$checksumPath = Join-Path $distDir "SHA256SUMS.txt"
Set-Content -Path $checksumPath -Value ($checksumLines -join "`n") -Encoding ASCII

Write-Host "Packaging complete: $distDir"
