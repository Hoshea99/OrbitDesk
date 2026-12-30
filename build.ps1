[CmdletBinding()]
param(
    [string]$OutFile,
    [switch]$TestBuild
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The x64 .NET Framework 4.8 compiler is required.' }
if (!$OutFile) {
    $relative = if ($TestBuild) { 'artifacts\qa\Orbit.Tests.exe' } else { 'artifacts\bin\OrbitDesktop.exe' }
    $OutFile = Join-Path $PSScriptRoot $relative
}
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
if ([IO.Path]::GetExtension($out) -ne '.exe') { throw 'OutFile must have the .exe extension.' }
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out)) | Out-Null

Push-Location -LiteralPath $PSScriptRoot
try {
    $flags = @(
        '/nologo', '/optimize+', '/platform:x64', '/target:winexe', '/codepage:65001',
        '/win32manifest:src\app.manifest', '/win32icon:assets\orbit.ico', "/out:$out",
        '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll',
        '/r:System.Web.Extensions.dll', '/r:System.Drawing.dll', '/r:System.Xaml.dll',
        '/r:Accessibility.dll', '/r:System.Management.dll', '/r:System.Security.dll',
        "/r:$framework\WPF\PresentationCore.dll", "/r:$framework\WPF\WindowsBase.dll"
    )
    foreach ($lib in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')) {
        $flags += "/r:vendor\$lib"
    }
    # Resource names are part of Host.cs's offline WebView2 contract.
    $resources = @(
        Get-ChildItem -LiteralPath .\src\ui -File | Where-Object Extension -in '.js','.css','.html','.png'
        Get-ChildItem -LiteralPath .\vendor -File | Where-Object Extension -in '.js','.dll','.txt'
        Get-Item -LiteralPath .\assets\aurora.png
    )
    $used = @{}
    foreach ($item in $resources | Sort-Object Name) {
        if ($used.ContainsKey($item.Name)) { throw "Duplicate resource name: $($item.Name)" }
        $used[$item.Name] = $true
        $flags += "/resource:$($item.FullName),$($item.Name)"
    }
    foreach ($image in Get-ChildItem -LiteralPath .\assets\Wallpack -Filter '*.jpg' -File | Sort-Object Name) {
        $flags += "/resource:$($image.FullName),Dual4K.$($image.Name)"
    }
    $sources = @(Get-ChildItem -LiteralPath .\src -Recurse -File -Filter '*.cs')
    if ($TestBuild) {
        $flags += '/define:QA'
        $sources += @(Get-ChildItem -LiteralPath .\tests\Integration -File -Filter '*.cs')
    }
    $flags += @($sources | Sort-Object FullName | ForEach-Object { $_.FullName })
    & $compiler @flags
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
    Get-Item -LiteralPath $out | Select-Object FullName, Length, @{N='Version';E={$_.VersionInfo.FileVersion}}
} finally {
    Pop-Location
}
