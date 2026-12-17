param(
    [string]$OutputDirectory = ""
)

$ErrorActionPreference = "Stop"
$hostDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $hostDir
if ([string]::IsNullOrEmpty($OutputDirectory)) {
    $OutputDirectory = Join-Path $hostDir "bin"
}
$webViewVersion = "1.0.4402.50"
$cacheRoot = Join-Path $env:LOCALAPPDATA "Desktop Habitats\sdk"
$sdkDir = Join-Path $cacheRoot "Microsoft.Web.WebView2.$webViewVersion"
$coreDll = Join-Path $sdkDir "lib\net462\Microsoft.Web.WebView2.Core.dll"
$winFormsDll = Join-Path $sdkDir "lib\net462\Microsoft.Web.WebView2.WinForms.dll"
$loaderDll = Join-Path $sdkDir "runtimes\win-x64\native\WebView2Loader.dll"

$packageJson = Get-Content (Join-Path $projectDir "package.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$version = [string]$packageJson.version
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = "0.0.0"
}
$numericVersion = ($version -replace '[^0-9\.].*$', '')
$parts = @($numericVersion -split '\.')
while ($parts.Count -lt 4) { $parts += "0" }
$assemblyVersion = ($parts[0..3] -join ".")

if (-not (Test-Path $coreDll) -or -not (Test-Path $winFormsDll) -or -not (Test-Path $loaderDll)) {
    New-Item -ItemType Directory -Force $cacheRoot | Out-Null
    $zip = Join-Path $cacheRoot "Microsoft.Web.WebView2.$webViewVersion.zip"
    if (-not (Test-Path $zip)) {
        Write-Host "Downloading Microsoft.Web.WebView2 SDK $webViewVersion..."
        $ProgressPreference = "SilentlyContinue"
        $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webViewVersion/microsoft.web.webview2.$webViewVersion.nupkg"
        Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    }
    if (Test-Path $sdkDir) {
        Remove-Item -Recurse -Force $sdkDir
    }
    Expand-Archive -Path $zip -DestinationPath $sdkDir -Force
}

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "C# compiler not found at $csc. Install .NET Framework 4.8."
}

$icon = Join-Path $hostDir "Assets\desktop-habitats.ico"
if (-not (Test-Path $icon)) {
    throw "Application icon is missing: $icon"
}

$objDir = Join-Path $hostDir "obj"
New-Item -ItemType Directory -Force $objDir | Out-Null
$assemblyInfoPath = Join-Path $objDir "AssemblyInfo.g.cs"
$escapedVersion = $version.Replace('"', '')
$assemblyInfo = @"
using System.Reflection;
[assembly: AssemblyTitle("Desktop Habitats")]
[assembly: AssemblyDescription("Living desktop scenes for Windows")]
[assembly: AssemblyProduct("Desktop Habitats")]
[assembly: AssemblyCompany("Desktop Habitats")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$escapedVersion")]
[assembly: System.Runtime.InteropServices.ComVisible(false)]
"@
$existing = ""
if (Test-Path $assemblyInfoPath) {
    $existing = Get-Content $assemblyInfoPath -Raw -Encoding UTF8
}
if ($existing -ne $assemblyInfo) {
    Set-Content -Path $assemblyInfoPath -Value $assemblyInfo -Encoding UTF8
}

New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$exe = Join-Path $OutputDirectory "DesktopHabitats.exe"
$manifest = Join-Path $hostDir "App.manifest"
$sources = @(Get-ChildItem -Path $hostDir -Filter "*.cs" | ForEach-Object { $_.FullName })
$sources += $assemblyInfoPath

$arguments = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/debug-",
    "/out:$exe",
    "/win32manifest:$manifest",
    "/win32icon:$icon",
    "/resource:$icon,DesktopHabitats.app.ico",
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:$coreDll",
    "/reference:$winFormsDll"
) + $sources

Write-Host "Building $exe (version $version)"
& $csc @arguments
if ($LASTEXITCODE -ne 0) {
    throw "csc failed with exit code $LASTEXITCODE"
}

Copy-Item $coreDll $OutputDirectory -Force
Copy-Item $winFormsDll $OutputDirectory -Force
Copy-Item $loaderDll $OutputDirectory -Force

Write-Host "Built Desktop Habitats host: $exe"
Write-Host "WebView2 runtime is required on the target machine (Evergreen Runtime)."
