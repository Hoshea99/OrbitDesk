[CmdletBinding()]
param(
    [ValidateSet('All','Integration','Components')][string]$Suite='All',
    [int]$TimeoutSeconds=120
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$run = Join-Path $root ('artifacts\tests\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
[IO.Directory]::CreateDirectory($run) | Out-Null
Write-Host "Test directory: $run"
function Invoke-OrbitTestProcess([string]$File, [string]$Name) {
    $log = Join-Path $run "$Name.stdout.log"
    $err = Join-Path $run "$Name.stderr.log"
    $proc = Start-Process -FilePath $File -WorkingDirectory $run -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $err
    try {
        if (!$proc.WaitForExit($TimeoutSeconds*1000)) {
            if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }
            throw "Test $Name timed out. See $run"
        }
        $proc.WaitForExit()
        if ($proc.ExitCode -ne 0) {
            Get-Content -LiteralPath $log,$err -Tail 15 | Out-Host
            throw "Test $Name failed ($($proc.ExitCode)). See $run"
        }
    } finally { $proc.Dispose() }
    return $log
}
function Invoke-OrbitComponentTest([string]$Name, [string[]]$Sources) {
    $exe=Join-Path $run "$Name.exe"
    $options=@('/nologo','/platform:x64','/define:QA','/codepage:65001','/target:exe',
        '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll',
        '/r:System.Security.dll','/r:Accessibility.dll','/win32manifest:src\app.manifest',"/out:$exe")
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @options @Sources
    if ($LASTEXITCODE -ne 0) { throw "Build $Name failed" }
    $log = Invoke-OrbitTestProcess $exe $Name
    $passed = @(Select-String -LiteralPath $log -Pattern '^(PASS|OK) ').Count
    if (!$passed) { throw "$Name did not produce any assertions." }
    Write-Host "$Name passed $passed checks."
}
Push-Location -LiteralPath $root
try {
    if (Get-Command node -ErrorAction SilentlyContinue) {
        foreach ($js in Get-ChildItem -LiteralPath src\ui -File -Filter '*.js') {
            & node --check $js.FullName
            if ($LASTEXITCODE -ne 0) { throw "Invalid JavaScript in $($js.Name)" }
        }
        Write-Host 'JavaScript syntax OK.'
    } else { Write-Host 'Node.js unavailable. Skipping optional JavaScript syntax check.' }
    if ($Suite -ne 'Integration') {
        Invoke-OrbitComponentTest 'ClipboardAndScreenshots' @(
            'tests\Components\ClipTest.cs','src\Tools\ClipHistory.cs','src\Tools\ClipWindow.cs',
            'src\Tools\ShotTools.cs','src\Tools\ShotOverlay.cs')
        $groupSources = @(Get-ChildItem -LiteralPath src\Groups -File -Filter '*.cs' | ForEach-Object { $_.FullName })
        Invoke-OrbitComponentTest 'Groups' ($groupSources + @('tests\Integration\MaskTests.cs','tests\Components\FencesQa.cs'))
    }
    if ($Suite -ne 'Components') {
        $exe=Join-Path $run 'Orbit.Tests.exe'
        & .\build.ps1 -TestBuild -OutFile $exe | Out-Host
        $null=Invoke-OrbitTestProcess $exe 'Integration'
        $dir=Join-Path $run 'qa-desktop'
        $log=Join-Path $dir 'desktop-tests.log'
        if (!(Test-Path "$dir\desktop-done.txt") -or !(Test-Path $log) -or (Test-Path "$dir\error.txt") -or
            (Select-String -LiteralPath $log -Pattern '^FAIL ')) {
            Get-Content -LiteralPath $log,"$dir\error.txt" -Tail 12 -ErrorAction SilentlyContinue | Out-Host
            throw "Integration tests incomplete or failed. See $dir"
        }
        $passed = @(Select-String -LiteralPath $log -Pattern '^PASS ').Count
        if (!$passed) { throw 'No integration assertions ran.' }
        Write-Host "Integration passed $passed checks."
    }
} finally { Pop-Location }
