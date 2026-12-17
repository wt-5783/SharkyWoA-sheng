param(
    [switch]$Test,
    [ValidateSet('arm64','x64')][string]$Arch = 'arm64',
    [string]$OutputDir = "$PSScriptRoot\bin\publish"
)
$ErrorActionPreference = 'Stop'
if ($Test) {
    dotnet run --project "$PSScriptRoot\tests\Checks.csproj" -c Release
    if ($LASTEXITCODE) { throw 'Update policy checks failed' }
}
$platform = if ($Arch -eq 'arm64') { 'ARM64' } else { 'x64' }
dotnet publish "$PSScriptRoot\ForkUpdater.csproj" -c Release -r "win-$Arch" "-p:Platform=$platform" -o $OutputDir
if ($LASTEXITCODE) { throw 'WinUI 3 publish failed' }
$exe = Join-Path $OutputDir 'WOA-Update.exe'
$pe = [IO.File]::ReadAllBytes($exe)
$expected = if ($Arch -eq 'arm64') { 0xaa64 } else { 0x8664 }
if ([BitConverter]::ToUInt16($pe, [BitConverter]::ToInt32($pe,60)+4) -ne $expected) { throw "Unexpected architecture" }
