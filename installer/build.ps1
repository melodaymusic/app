# Builds the Meloday Music release: clean publish (self-contained x64) and the per-user installer.
# Output: artifacts\final\MelodayMusic-Setup-<version>-x64.exe
# The version comes from Directory.Build.props (the one place it is set) unless one is passed.
param([string]$Version = "")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content (Join-Path $root "Directory.Build.props"))).SelectSingleNode("/Project/PropertyGroup/Version").InnerText.Trim() }
Write-Host "Building Meloday Music $Version"
& (Join-Path $root 'tools/engine/download.ps1')
$publish = [IO.Path]::GetFullPath((Join-Path $root "artifacts\publish\x64"))

if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
dotnet publish (Join-Path $root "src\MelodayMusic.App") -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:Version=$Version -p:MelodayLocalBuild=false -o $publish
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }
if (-not (Test-Path (Join-Path $publish "MelodayMusic.pri"))) { throw "MelodayMusic.pri missing from publish output" }
if (-not (Test-Path (Join-Path $publish "MelodayMusic.exe"))) { throw "MelodayMusic.exe missing from publish output" }

# The sound analysis engine (onnxruntime) needs the Visual C++ runtime, which a fresh Windows install doesn't have.
# Microsoft allows these files to ship next to the app, so the newest ones from the build machine's Visual Studio go in.
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw "vswhere.exe not found, so the Visual C++ runtime can't be bundled" }
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$crt = Get-ChildItem (Join-Path $vs "VC\Redist\MSVC\*\x64\Microsoft.VC14*.CRT") -Directory -ErrorAction SilentlyContinue |
    Sort-Object { [version]($_.Parent.Parent.Name -replace '[^\d.]', '') } -Descending | Select-Object -First 1
if (-not $crt) { throw "The Visual C++ runtime wasn't found in Visual Studio's redistributables" }
foreach ($file in "msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll") {
    Copy-Item -LiteralPath (Join-Path $crt.FullName $file) -Destination $publish -Force
}
Write-Host "Bundled the Visual C++ runtime from $($crt.Parent.Parent.Name)"
& (Join-Path $PSScriptRoot 'verify-publish.ps1') -PublishPath $publish -LoadNative

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 (ISCC.exe) not found" }

& $iscc "/DAppVersion=$Version" (Join-Path $PSScriptRoot "MelodayMusic.iss")
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
$installer = Join-Path $root "artifacts\final\MelodayMusic-Setup-$Version-x64.exe"
if (-not (Test-Path -LiteralPath $installer)) { throw "Installer output missing" }
(Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash | Set-Content -LiteralPath ($installer + ".sha256")
