# Builds the downloads for a release into dist\:
#   StickyNotes-Setup-<version>.exe   installer (current user, no admin prompt)
#   StickyNotes-<version>-portable.zip  unzip anywhere and run StickyNotes.exe
# Needs the .NET 8 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
# The version comes from <Version> in StickyNotes.csproj unless -Version is given (the release workflow passes the tag).
param([string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$proj = Join-Path $root 'StickyNotes.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')" }

$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'
Remove-Item -Recurse -Force $dist -ErrorAction SilentlyContinue

dotnet publish $proj -c Release -p:Platform=x64 -r win-x64 --self-contained -p:Version=$Version -o $publish
if ($LASTEXITCODE) { throw "dotnet publish failed" }

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }
& $iscc /Q "/DAppVersion=$Version" "/DSourceDir=$publish" "/DOutputDir=$dist" (Join-Path $PSScriptRoot 'StickyNotes.iss')
if ($LASTEXITCODE) { throw "Inno Setup failed" }

Compress-Archive -Path "$publish\*" -DestinationPath (Join-Path $dist "StickyNotes-$Version-portable.zip") -CompressionLevel Optimal
Remove-Item -Recurse -Force $publish
Get-ChildItem $dist | ForEach-Object { "{0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB) }
