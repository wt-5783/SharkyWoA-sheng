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
# This updater has no WebView. Exclude the SDK's unused x64 native loaders on ARM64.
if ($Arch -eq 'arm64') {
    foreach ($relative in 'runtimes/win-x64/native/WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll') {
        $path = Join-Path $OutputDir $relative
        if (Test-Path -LiteralPath $path) {
            $bytes = [IO.File]::ReadAllBytes($path)
            if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes,60)+4) -eq 0x8664) {
                Remove-Item -LiteralPath $path
            }
        }
    }
}
