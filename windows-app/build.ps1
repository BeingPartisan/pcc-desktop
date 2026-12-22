# Builds PCC for Windows (native) and packs it into an installer with Velopack.
#   .\build.ps1                 -> releases\test\  (channel "test": never offered to real PCC users)
#   .\build.ps1 -Channel win    -> releases\win\   (the real channel; only when a release is agreed)
# Output: PCC-<channel>-Setup.exe (installs to %LOCALAPPDATA%\PCC, fetches .NET 10 Desktop if missing),
# a portable zip, and the update files (.nupkg + releases.<channel>.json) to upload to a GitHub release.
# Needs: .NET 10 SDK (D:\Dev\dotnet) and the Velopack packer (D:\Dev\tools\vpk.exe, same version as the
# Velopack library in Pcc.App.csproj).
param(
    [string]$Channel = 'test',
    [string]$Version = '',
    [string]$Dotnet = 'D:\Dev\dotnet\dotnet.exe',
    [string]$Vpk = 'D:\Dev\tools\vpk.exe'
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = 'D:\Dev\nuget-packages' }

if (-not $Version) {
    $props = [xml](Get-Content "$here\Directory.Build.props")
    $Version = $props.Project.PropertyGroup.Version
}
$publish = "$here\publish\$Channel"
$out = "$here\releases\$Channel"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
# Test builds are throwaway: start the test channel fresh each time (Velopack refuses a version it has already packed).
if ($Channel -eq 'test' -and (Test-Path $out)) { Remove-Item $out -Recurse -Force }

Write-Host "Testing PCC's core..."
# With Node installed, the checks against Electron PCC's own crypto must really run.
if (Get-Command node -ErrorAction SilentlyContinue) { $env:PCC_REQUIRE_NODE = '1' }
& $Dotnet test "$here\Pcc.Tests\Pcc.Tests.csproj" -c Release -v q --nologo
if ($LASTEXITCODE) { throw 'Tests failed: nothing was packed.' }

Write-Host "Publishing PCC $Version..."
& $Dotnet publish "$here\Pcc.App\Pcc.App.csproj" -c Release -r win-x64 --self-contained false -p:Version=$Version -o $publish -v q --nologo
if ($LASTEXITCODE) { throw 'Publish failed.' }

Write-Host "Packing ($Channel)..."
& $Vpk pack --packId PCC --packVersion $Version --packDir $publish --mainExe PCC.exe `
    --packTitle 'PCC Calypso' --packAuthors 'Partisan' --icon "$here\Pcc.App\pcc.ico" `
    --framework net10.0-x64-desktop,webview2 --runtime win-x64 --channel $Channel --outputDir $out
if ($LASTEXITCODE) { throw 'Packing failed.' }

Get-ChildItem $out | Sort-Object LastWriteTime | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
