[CmdletBinding()]
param([string]$MakeNSIS)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot

function Invoke-OrbitGit {
    & git -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "Git failed with exit code $LASTEXITCODE" }
}

# Rebuild from committed files so ignored files can never leak into the package.
$commit = Invoke-OrbitGit rev-parse --verify HEAD
if (Invoke-OrbitGit status --porcelain --untracked-files=normal) {
    throw 'Commit or set aside pending changes before packaging.'
}
$short = $commit.Substring(0,12)
$base = Join-Path $root 'artifacts\releases'
$run = Join-Path $base ($short + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -Path $run -ItemType Directory -Force | Out-Null
$source = Join-Path $run "OrbitDesk-$short-source.zip"
$extract = Join-Path $run 'source'
Invoke-OrbitGit archive --format=zip "--output=$source" $commit
Expand-Archive -LiteralPath $source -DestinationPath $extract
$dist = Join-Path $run 'windows-x64'
$exe = Join-Path $dist 'OrbitDesktop.exe'
& (Join-Path $extract 'build.ps1') -OutFile $exe | Out-Host
$version = [version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion
$name = "OrbitDesk-$($version.ToString(3))-win-x64"
$binary = Join-Path $run "$name.zip"
Copy-Item -LiteralPath "$extract\docs\使用说明.md" -Destination $dist
New-Item -Path "$dist\notices" -ItemType Directory | Out-Null
Get-ChildItem -LiteralPath "$extract\vendor" -Filter '*.txt' -File | Copy-Item -Destination "$dist\notices"
$commit | Set-Content -LiteralPath "$dist\REVISION" -Encoding ascii
Compress-Archive -Path "$dist\*" -DestinationPath $binary -CompressionLevel Optimal
$assets = @($binary)
if ($MakeNSIS) {
    $compiler = (Get-Command $MakeNSIS -CommandType Application -ErrorAction Stop).Source
    $setup = Join-Path $run "$name-Setup.exe"
    $banner = Join-Path $run 'wizard.bmp'
    & "$extract\scripts\make-wizard.ps1" -OutFile $banner
    $sizeKB = [Math]::Ceiling((Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
    & $compiler /V2 /WX /INPUTCHARSET UTF8 "/DVERSION=$($version.ToString(3))" "/DSIZEKB=$sizeKB" `
        "/DBANNER=$banner" "/DDIST=$dist" "/DOUTPUT=$setup" "$extract\scripts\installer.nsi"
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup)) { throw 'Installer build failed.' }
    $assets += $setup
} else {
    $assets += $source
}
# GitHub generates source archives separately. Only list uploaded assets in the release checksum file.
Get-FileHash -LiteralPath $assets -Algorithm SHA256 |
    ForEach-Object { $_.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_.Path) } |
    Set-Content -LiteralPath "$run\SHA256SUMS" -Encoding ascii
Write-Host "Created OrbitDesk $($version.ToString(3)) and SHA256SUMS in $run"
