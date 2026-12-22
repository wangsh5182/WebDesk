[CmdletBinding()]
param([switch]$RestoreOnly, [switch]$NoArchive, [string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$sdkVersion = '1.0.3537.50'
$sdkHash = '5EA526BBD728ADDA0DA4D31219267E96460494A427E4894C4E09D9F320F4B9AA'
$projectFolder = Split-Path -Parent $PSScriptRoot
$buildFolder = Join-Path $projectFolder 'tmp\build'
$cache = Join-Path $buildFolder 'sdk'
$stage = Join-Path $buildFolder 'win-x64'
$manifestFile = Join-Path $PSScriptRoot 'WebDesktop.manifest'
[xml]$manifest = Get-Content -LiteralPath $manifestFile -Raw
$assemblyVersion = [version]$manifest.assembly.assemblyIdentity.version
$releaseVersion = 'V{0}.{1}' -f $assemblyVersion.Major, $assemblyVersion.Minor
$releaseFolder = if ($OutputDirectory) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
} else { Join-Path $projectFolder 'release' }
$portableFolder = Join-Path $releaseFolder 'WebDesktop_win-x64'
$archiveName = "WebDesktop_${releaseVersion}_win-x64"
$zip = Join-Path $releaseFolder "$archiveName.zip"
$package = Join-Path $cache "Microsoft.Web.WebView2.$sdkVersion.nupkg"
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Building WebDesktop requires 64-bit Windows and .NET Framework 4.8.'
}
[IO.Directory]::CreateDirectory($cache) | Out-Null
[IO.Directory]::CreateDirectory($stage) | Out-Null

if (-not (Test-Path -LiteralPath $package) -or (Get-FileHash -LiteralPath $package).Hash -ne $sdkHash) {
    $sdkUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$sdkVersion/microsoft.web.webview2.$sdkVersion.nupkg"
    $partial = "$package.download"
    & curl.exe -L --fail --show-error --retry 2 --output $partial $sdkUrl
    if ($LASTEXITCODE -ne 0) { throw 'WebView2 SDK download failed.' }
    if ((Get-FileHash -LiteralPath $partial).Hash -ne $sdkHash) { throw 'WebView2 SDK hash mismatch.' }
    Move-Item -LiteralPath $partial -Destination $package -Force
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$files = [ordered]@{
    'lib/net462/Microsoft.Web.WebView2.Core.dll'     = 'Microsoft.Web.WebView2.Core.dll'
    'lib/net462/Microsoft.Web.WebView2.Wpf.dll'      = 'Microsoft.Web.WebView2.Wpf.dll'
    'runtimes/win-x64/native/WebView2Loader.dll'     = 'WebView2Loader.dll'
    'LICENSE.txt'                                   = 'WebView2-LICENSE.txt'
    'NOTICE.txt'                                    = 'WebView2-NOTICE.txt'
}
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in $files.GetEnumerator()) {
        $item = $archive.GetEntry($entry.Key)
        if (-not $item) { throw "Missing SDK entry $($entry.Key)" }
        $destination = Join-Path $stage $entry.Value
        [IO.Compression.ZipFileExtensions]::ExtractToFile($item, $destination, $true)
    }
} finally {
    $archive.Dispose()
}
if ($RestoreOnly) { Write-Output "Restored SDK to $stage"; return }

$exe = Join-Path $stage 'WebDesktop.exe'
$versionSource = Join-Path $stage 'AssemblyVersion.cs'
[IO.File]::WriteAllLines($versionSource, [string[]]@(
    "[assembly: System.Reflection.AssemblyVersion(`"$assemblyVersion`")]",
    "[assembly: System.Reflection.AssemblyFileVersion(`"$assemblyVersion`")]",
    "[assembly: System.Reflection.AssemblyInformationalVersion(`"$releaseVersion`")]"
))
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$compilerArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/out:$exe",
    "/win32manifest:$manifestFile", "/win32icon:$PSScriptRoot\WebDesktop.ico",
    "/resource:$PSScriptRoot\SearchOnly.js,WebDesktop.SearchOnly.js",
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:Accessibility.dll',
    '/reference:System.Xaml.dll', "/reference:$wpf\WindowsBase.dll", "/reference:$wpf\PresentationCore.dll",
    "/reference:$wpf\PresentationFramework.dll", "/reference:$wpf\WindowsFormsIntegration.dll",
    "/reference:$wpf\UIAutomationClient.dll", "/reference:$wpf\UIAutomationTypes.dll",
    "/reference:$stage\Microsoft.Web.WebView2.Core.dll", "/reference:$stage\Microsoft.Web.WebView2.Wpf.dll"
)
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name
if (-not $sources) { throw 'No application sources found.' }
& $compiler @compilerArgs @($sources.FullName) $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }

$packageInputs = @{}
foreach ($name in @('WebDesktop.exe') + @($files.Values)) {
    $packageInputs[$name] = Join-Path $stage $name
}
foreach ($name in @('README.md', 'README_CN.md', 'README_EN.md')) {
    $guide = Join-Path $projectFolder $name
    if (Test-Path -LiteralPath $guide) { $packageInputs[$name] = $guide }
}
$pendingZip = Join-Path $buildFolder ([Guid]::NewGuid().ToString('N') + '.zip')
try {
    if (-not $NoArchive) {
        $archive = [IO.Compression.ZipFile]::Open($pendingZip, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($name in ($packageInputs.Keys | Sort-Object)) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive, $packageInputs[$name], "$archiveName/$name", [IO.Compression.CompressionLevel]::Optimal
                ) | Out-Null
            }
        } finally {
            $archive.Dispose()
        }
    }

    [IO.Directory]::CreateDirectory($portableFolder) | Out-Null
    foreach ($name in $packageInputs.Keys) {
        $destination = Join-Path $portableFolder $name
        [IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
        Copy-Item -LiteralPath $packageInputs[$name] -Destination $destination -Force
    }
    if ($NoArchive) { Write-Output "Built $portableFolder\WebDesktop.exe"; return }
    Move-Item -LiteralPath $pendingZip -Destination $zip -Force
    Write-Output "Built $portableFolder\WebDesktop.exe and $zip"
} finally {
    if (Test-Path -LiteralPath $pendingZip) { Remove-Item -LiteralPath $pendingZip }
}
