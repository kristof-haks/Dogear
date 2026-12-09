# The whole update, end to end: installs Dogear 0.0.1, then uses its "Update" button to install 0.0.2 from a release
# served on this machine (never GitHub). Runs only on a GitHub runner (.github/workflows/upgrade.yml), because it
# installs and replaces Dogear. No mouse or keyboard: buttons are invoked through UI Automation.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw "Runs only on a GitHub runner: it installs and replaces Dogear on this PC." }
$root = Split-Path (Split-Path $PSScriptRoot)
$ui = Join-Path $root 'tests\ui'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$fails = 0
function Check($name, $ok, $detail = "") { if ($ok) { "PASS  $name $detail" } else { "FAIL  $name $detail"; $script:fails++ } }
function Wins($p) { @($AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))) }
function Named($p, $pattern) { foreach ($w in Wins $p) { foreach ($e in $w.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) { if ($e.Current.Name -like $pattern) { return $e } } } }
function Invoke($e) { if ($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } }
function Version($exe) { (Get-Item $exe).VersionInfo.FileVersion }
function Running($exe) { Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Select-Object -First 1 }

$work = Join-Path $env:RUNNER_TEMP 'upgrade'; New-Item -ItemType Directory $work -Force | Out-Null
$dist = Join-Path $root 'dist'
$installed = Join-Path $env:LOCALAPPDATA 'Programs\Dogear\Dogear.exe'

# 1. Dogear 0.0.1, installed the normal way.
& (Join-Path $root 'installer\build.ps1') -Version 0.0.1 | Out-Null
Copy-Item (Join-Path $dist 'Dogear-Setup-0.0.1.exe') $work
Start-Process (Join-Path $work 'Dogear-Setup-0.0.1.exe') '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait
Check "0.0.1 installed" ((Version $installed) -like '0.0.1*') "($(Version $installed))"

# 2. Dogear 0.0.2, published as a fake release on this machine.
& (Join-Path $root 'installer\build.ps1') -Version 0.0.2 | Out-Null
$port = 8731; $base = "http://127.0.0.1:$port"
@{ tag_name = 'v0.0.2'; html_url = "$base/release"; assets = @(
    @{ name = 'Dogear-Setup-0.0.2.exe'; browser_download_url = "$base/Dogear-Setup-0.0.2.exe" },
    @{ name = 'SHA256SUMS.txt'; browser_download_url = "$base/SHA256SUMS.txt" }) } |
  ConvertTo-Json -Depth 4 | Set-Content (Join-Path $dist 'latest.json') -Encoding utf8
$sums = Join-Path $dist 'SHA256SUMS.txt'
$goodSums = Get-Content $sums -Raw
$server = Start-Process python -ArgumentList '-m', 'http.server', $port, '--bind', '127.0.0.1', '--directory', "`"$dist`"" -WindowStyle Hidden -PassThru
Start-Sleep 2

# 3. The installed 0.0.1 runs with two notes open, finds 0.0.2 and offers to update.
$data = Join-Path $work 'data'; New-Item -ItemType Directory $data -Force | Out-Null
Push-Location $ui; & dotnet run --no-cache --file "$ui\seedsample.cs" -- (Join-Path $data 'notes.db') light yes 2>$null | Out-Null; Pop-Location
$env:DOGEAR_DATA = $data; $env:DOGEAR_UPDATE_URL = "$base/latest.json"
$p = Start-Process $installed -PassThru
Start-Sleep 12
$windowsBefore = (Wins $p).Count
Check "0.0.1 offers 0.0.2" ([bool](Named $p 'Dogear 0.0.2 is available'))
Check "installed copy: button says Update" ([bool](Named $p 'Update'))

try {
  # 4. A download that doesn't match its SHA-256 is refused: nothing runs, 0.0.1 keeps running.
  ($goodSums -replace '(?m)^[0-9a-f]{64}(?=  Dogear-Setup)', ('0' * 64)) | Set-Content $sums -NoNewline -Encoding ascii
  Invoke (Named $p 'Update'); Start-Sleep 15
  Check "bad checksum: says it couldn't download" ([bool](Named $p "Couldn't download*"))
  $p.Refresh()
  Check "bad checksum: still 0.0.1 and running" (-not $p.HasExited -and (Version $installed) -like '0.0.1*')

  # 5. The real download: Dogear quits, the installer updates it and opens it again with the same notes open.
  Set-Content $sums $goodSums -NoNewline -Encoding ascii
  Invoke (Named $p 'Update')
  Check "0.0.1 quits for the update" ($p.WaitForExit(60000))
  $new = $null; $deadline = (Get-Date).AddSeconds(120)
  while (-not $new -and (Get-Date) -lt $deadline) { Start-Sleep 2; $new = Running $installed }
  Check "Dogear opens again after the update" ([bool]$new)
  Check "0.0.2 installed" ((Version $installed) -like '0.0.2*') "($(Version $installed))"
  if ($new) {
    Start-Sleep 12
    Check "same windows open as before" ((Wins $new).Count -eq $windowsBefore) "($windowsBefore -> $((Wins $new).Count))"
    Check "0.0.2 offers nothing" (-not (Named $new 'Dogear * is available'))
  }
}
finally {
  $env:DOGEAR_DATA = $null; $env:DOGEAR_UPDATE_URL = $null
  Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $installed } | Stop-Process -Force
  Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
  if (Test-Path (Join-Path $data 'error.log')) { "error.log:"; Get-Content (Join-Path $data 'error.log') | Where-Object { $_ -notmatch 'shortcut is already in use' } }
}
"failures: $fails"
if ($fails) { exit 1 }
