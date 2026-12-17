param(
    [switch]$Test,
    [string]$OutputDir = "$PSScriptRoot\bin"
)
$ErrorActionPreference = 'Stop'
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$native = "$env:windir\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe"
if (Test-Path $native) { $csc = $native }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$common = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Net.Http.dll',
    '/r:System.Runtime.Serialization.dll', '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll', "$PSScriptRoot\Updater.cs", "$PSScriptRoot\Release.cs")
& $csc /target:winexe "/win32manifest:$PSScriptRoot\Updater.manifest" "/out:$OutputDir\WOA-Update.exe" @common
if ($LASTEXITCODE) { throw 'Checker compilation failed' }
if ($Test) {
    & $csc /target:exe /main:Smoke "/out:$OutputDir\Smoke.exe" @common "$PSScriptRoot\tests\Smoke.cs"
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & "$OutputDir\Smoke.exe"
    if ($LASTEXITCODE) { throw 'Updater checks failed' }
}
