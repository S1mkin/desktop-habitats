param(
    [string]$OutputDirectory = ""
)

$ErrorActionPreference = "Stop"
$hostDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrEmpty($OutputDirectory)) {
    $OutputDirectory = Join-Path $hostDir "bin"
}
$webViewVersion = "1.0.4402.50"
$cacheRoot = Join-Path $env:LOCALAPPDATA "Desktop Habitats\sdk"
$sdkDir = Join-Path $cacheRoot "Microsoft.Web.WebView2.$webViewVersion"
$coreDll = Join-Path $sdkDir "lib\net462\Microsoft.Web.WebView2.Core.dll"
$winFormsDll = Join-Path $sdkDir "lib\net462\Microsoft.Web.WebView2.WinForms.dll"
$loaderDll = Join-Path $sdkDir "runtimes\win-x64\native\WebView2Loader.dll"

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

New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$exe = Join-Path $OutputDirectory "DesktopHabitats.exe"
$manifest = Join-Path $hostDir "App.manifest"
$sources = Get-ChildItem -Path $hostDir -Filter "*.cs" | ForEach-Object { $_.FullName }

$arguments = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/debug-",
    "/out:$exe",
    "/win32manifest:$manifest",
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:$coreDll",
    "/reference:$winFormsDll"
) + $sources

Write-Host "Building $exe"
& $csc @arguments
if ($LASTEXITCODE -ne 0) {
    throw "csc failed with exit code $LASTEXITCODE"
}

Copy-Item $coreDll $OutputDirectory -Force
Copy-Item $winFormsDll $OutputDirectory -Force
Copy-Item $loaderDll $OutputDirectory -Force

Write-Host "Built Desktop Habitats host: $exe"
Write-Host "WebView2 runtime is required on the target machine (Evergreen Runtime)."
