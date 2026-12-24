param([string]$Exe)
# Links in formatted text show one thing and can open another, so notes keep only their text. Notes arrive through a sync
# folder. No mouse or keyboard, except for the paste check, which uses the clipboard and so only runs on a GitHub runner.
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Cond($prop, $v) { New-Object System.Windows.Automation.PropertyCondition($prop, $v) }
function TopWindows { $AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id)) }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (Cond $AE::NameProperty $name)) }
function WindowWith($name) { foreach ($w in TopWindows) { if (Named $w $name) { return $w } } }
function WaitFor([scriptblock]$f, $tries = 40) { for ($i = 0; $i -lt $tries; $i++) { try { $r = & $f; if ($r) { return $r } } catch {}; Start-Sleep -Milliseconds 200 } }
function Editors($root) { $root.FindAll($TS::Descendants, (Cond $AE::ClassNameProperty "RichEditBox")) }
function Doc($el) { $el.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange }
function Card($start) { foreach ($e in Editors $list) { if ((Doc $e).GetText(-1).StartsWith($start)) { return Doc $e } } }
$fails = 0
function Check($label, $ok, $detail) { if ($ok) { "PASS  $label" } else { "FAIL  $label"; $script:fails++ }; if ($detail) { "      $detail" } }
function CheckCard($label, $start, $text) {
  $d = WaitFor { Card $start } 15
  if (-not $d) { Check $label $false "no card starts with '$start'"; return }
  $t = $d.GetText(-1).Trim(); $links = $d.GetChildren().Count
  Check $label ($t -eq $text -and $links -eq 0) "'$t', links: $links"
}

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: test exe already running"; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$folder = Join-Path $data "OneDriveFolder"; New-Item -ItemType Directory $folder | Out-Null
Push-Location $sp; $seeded = & dotnet run --no-cache --file "$sp\seedtrash.cs" -- (Join-Path $data "notes.db") $folder 2>$null; Pop-Location
if ($seeded -notcontains "seeded") { "SEED FAILED: $seeded"; return }
function Plant($digit, $rtf) {
  $id = $digit * 32; $now = (Get-Date).ToUniversalTime().ToString("o")
  @{ Id = $id; Rtf = "{\rtf1\ansi $rtf\par}"; PlainText = "note"; Color = "Lemon"; Created = $now; Modified = $now; Stamp = $now } | ConvertTo-Json | Set-Content (Join-Path $folder "$id.json")
}
Plant '1' 'One {\field{\*\fldinst{HYPERLINK "https://example.com/hidden"}}{\fldrslt{\b shown}}} end'
Plant '2' 'Two {\field{\fldinst HYPERLINK "https://example.com/hidden"}{\fldrslt shown}} end'
Plant '3' ('Three {\field{\*' + "`r`n" + '\fldinst {HYPERLINK "https://example.com/hidden"}}{\fldrslt shown}} end')
Plant '4' 'Four typed \\fldinst end'

$env:DOGEAR_DATA = $data
$p = Start-Process $Exe -PassThru
$list = WaitFor { WindowWith "Minimize" }
if (-not $list) { "ABORT: list didn't open"; Stop-Process -Id $p.Id -Force; return }
Start-Sleep 4
CheckCard "synced link: only its text is kept" "One" "One shown end"
CheckCard "same, written without \*" "Two" "Two shown end"
CheckCard "same, split over two lines" "Three" "Three shown end"
CheckCard "a note about \fldinst keeps its text" "Four" "Four typed \fldinst end"

if ($env:GITHUB_ACTIONS -eq 'true') {
  (Named $list "New note (Ctrl+N)").GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
  $editor = WaitFor { Editors $list | Where-Object { $_.Current.HasKeyboardFocus } }
  [System.Windows.Forms.Clipboard]::SetText('{\rtf1\ansi Pasted {\field{\*\fldinst{HYPERLINK "https://example.com/hidden"}}{\fldrslt{shown}}} end}', 'Rtf')
  if ($editor) { [System.Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep 2 }
  CheckCard "pasted link: only its text is kept" "Pasted" "Pasted shown end"
} else { "SKIP  pasted link (it would replace what's on your clipboard)" }

Check "app still running" (-not $p.HasExited) ""
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
$err = Join-Path $data 'error.log'
Check "no errors logged" ((LoggedErrors $err).Count -eq 0) ((LoggedErrors $err) -join ' ')
"failures: $fails"
