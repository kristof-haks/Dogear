# Builds Dogear into a temp folder and runs the UI tests against it.
#
#   .\tests\run.ps1            all tests
#   .\tests\run.ps1 tray sort  just these
#
# Each test starts its own copy of the app with a separate data folder (DOGEAR_DATA), so your notes are never touched.
# The tests use UI Automation only (no mouse or keyboard input), but the app's windows do appear on screen while they
# run. The helper scripts need the .NET 10 SDK (for `dotnet run --file`).
param([Parameter(ValueFromRemainingArguments)][string[]]$Only)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$ui = Join-Path $PSScriptRoot 'ui'
$work = Join-Path $env:TEMP 'DogearTests'

# Two builds: the normal app, and one whose note cards always show their buttons (UI Automation can't hover, and the
# trash test needs the "More options" button).
$builds = @{ normal = Join-Path $work 'app'; buttons = Join-Path $work 'app-buttons' }
foreach ($kind in 'normal', 'buttons') {
    $src = Join-Path $work "src-$kind"
    robocopy $repo $src /MIR /XD bin obj dist .git tests /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($kind -eq 'buttons') {
        $x = Join-Path $src 'Controls\NoteCard.xaml'
        (Get-Content $x -Raw) -replace '(x:Name="CardButtons"[\s\S]*?)Visibility="Collapsed"', '$1Visibility="Visible"' | Set-Content $x -NoNewline
        $c = Join-Path $src 'Controls\NoteCard.xaml.cs'
        (Get-Content $c -Raw) -replace 'CardButtons\.Visibility = _hovering \? Visibility\.Visible : Visibility\.Collapsed;', 'CardButtons.Visibility = Visibility.Visible;' `
            -replace 'CardButtons\.Visibility = Visibility\.Collapsed;', 'CardButtons.Visibility = Visibility.Visible;' | Set-Content $c -NoNewline
    }
    Write-Host "Building ($kind)..."
    Remove-Item -Recurse -Force $builds[$kind] -ErrorAction SilentlyContinue
    dotnet publish (Join-Path $src 'Dogear.csproj') -c Release -r win-x64 --self-contained -o $builds[$kind] -nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($kind)" }
}

$tests = [ordered]@{ windows = 'normal'; sort = 'normal'; checklist = 'normal'; tray = 'normal'; trash = 'buttons'; update = 'normal'; autoupdate = 'normal'; dockmonitor = 'normal' }
$failed = @()
foreach ($name in $tests.Keys) {
    if ($Only -and $name -notin $Only) { continue }
    Write-Host "`n== $name"
    $out = & (Join-Path $ui "$name.ps1") -Exe (Join-Path $builds[$tests[$name]] 'Dogear.exe') 2>&1 | Out-String -Stream
    $out | Write-Host
    if (-not ($out -match '^failures: 0$') -or ($out -match '^ABORT')) { $failed += $name }
}

Write-Host ""
if ($failed) { Write-Host "Failed: $($failed -join ', ')"; exit 1 }
Write-Host "All tests passed."
