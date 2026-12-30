param([string]$OutFile = "$PSScriptRoot\OrbitDesktop.exe", [switch]$TestBuild)
$ErrorActionPreference='Stop'
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
Push-Location -LiteralPath $PSScriptRoot
try{
    $flags=@('/nologo','/optimize+','/platform:x64','/target:winexe','/codepage:65001','/win32manifest:app.manifest','/win32icon:orbit.ico',"/out:$OutFile")
    $flags+=@('/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Xaml.dll',"/r:$compiler\WPF\PresentationCore.dll","/r:$compiler\WPF\WindowsBase.dll")
    foreach($file in Get-ChildItem -Path .\vendor\Microsoft*.dll){$flags+="/r:$($file.FullName)"}
    foreach($file in Get-ChildItem -Path .\ui,.\vendor -File){$flags+="/resource:$($file.FullName),$($file.Name)"}
    foreach($file in Get-ChildItem -LiteralPath .\Wallpack -Filter '*.jpg' -File){$flags+="/resource:$($file.FullName),Dual4K.$($file.Name)"}
    if($TestBuild){$flags+='/define:QA';$flags+='Tests.cs'}
    foreach($file in Get-ChildItem -File -Filter '*.cs'){
        if($file.Name -ne 'Tests.cs'){$flags+=$file.Name}
    }
    & "$compiler\csc.exe" @flags /r:Accessibility.dll /r:System.Management.dll /r:System.Security.dll
    if($LASTEXITCODE -ne 0){throw "Build failed"}
    Get-Item -LiteralPath $OutFile | Select-Object FullName,Length
}finally{Pop-Location}
