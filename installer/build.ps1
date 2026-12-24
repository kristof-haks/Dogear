# Builds the downloads for a release into dist\:
#   Dogear-Setup-<version>.exe   installer (current user, no admin prompt)
#   Dogear-<version>-portable.zip  unzip anywhere and run Dogear.exe
#   SHA256SUMS.txt               their SHA-256 hashes (the app checks the installer against it before updating)
# Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
# The version comes from <Version> in Dogear.csproj unless -Version is given (the release workflow passes the tag).
param([string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$proj = Join-Path $root 'Dogear.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')" }

$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'
Remove-Item -Recurse -Force $dist -ErrorAction SilentlyContinue

# Build from a copy of the source, so the build doesn't overwrite bin\ and obj\ in the repo (a copy of Dogear run
# from bin\ would otherwise turn into this build, with this version number).
$src = Join-Path $dist 'src'
robocopy $root $src /MIR /XD bin obj dist .git .github tests /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying the source failed" }
dotnet publish (Join-Path $src 'Dogear.csproj') -c Release -p:Platform=x64 -r win-x64 --self-contained -p:Version=$Version -o $publish
if ($LASTEXITCODE) { throw "dotnet publish failed" }
Remove-Item -Recurse -Force $src

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }
& $iscc /Q "/DAppVersion=$Version" "/DSourceDir=$publish" "/DOutputDir=$dist" (Join-Path $PSScriptRoot 'Dogear.iss')
if ($LASTEXITCODE) { throw "Inno Setup failed" }

Compress-Archive -Path "$publish\*" -DestinationPath (Join-Path $dist "Dogear-$Version-portable.zip") -CompressionLevel Optimal
Remove-Item -Recurse -Force $publish
@(Get-ChildItem $dist -File) | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name } |
    Set-Content (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Get-ChildItem $dist | ForEach-Object { "{0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB) }
