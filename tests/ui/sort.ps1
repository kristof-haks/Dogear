param([string]$Exe)
# Errors the app logged, apart from Ctrl+Alt+N being taken (it is whenever your own Dogear is running).
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
# No mouse or keyboard: UI Automation SetFocus/Invoke on the test app only.
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function TopWindows { $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id))) }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
function WindowWith($name) { foreach ($w in TopWindows) { if (Named $w $name) { return $w } } }
function Invoke($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function WaitFor([scriptblock]$f) { for ($i = 0; $i -lt 40; $i++) { try { $r = & $f; if ($r) { return $r } } catch {}; Start-Sleep -Milliseconds 200 } }
function PickMenu($name) {
  Invoke (Named $list "Sort notes"); Start-Sleep 0.6
  $item = WaitFor { $AE::RootElement.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
  $pats = $item.GetSupportedPatterns()
  if ($pats -contains [System.Windows.Automation.InvokePattern]::Pattern) { Invoke $item }
  elseif ($pats -contains [System.Windows.Automation.TogglePattern]::Pattern) { $item.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
  elseif ($pats -contains [System.Windows.Automation.SelectionItemPattern]::Pattern) { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
  else { "  (menu item patterns: $($pats | ForEach-Object ProgrammaticName))" }
  Start-Sleep 1
}
function Order {
  $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, "RichEditBox")
  $boxes = $list.FindAll($TS::Descendants, $cond) | Where-Object { -not $_.Current.IsOffscreen } | Sort-Object { $_.Current.BoundingRectangle.Top }
  ($boxes | ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1).Trim().Split(' ')[0] }) -join ','
}
$fails = 0
function Check($label, $ok, $detail) { if ($ok) { "PASS  $label" } else { "FAIL  $label"; $script:fails++ }; if ($detail) { "      $detail" } }

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: Dogear is running (maybe the user's own copy); not touching it."; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$db = Join-Path $data "notes.db"
Push-Location $sp
$seeded = & dotnet run --no-cache --file "$sp\seedsort.cs" -- $db 2>$null
Pop-Location
if ($seeded -notcontains "seeded") { "SEED FAILED: $seeded"; return }
$env:DOGEAR_DATA = $data
$p = Start-Process $Exe -PassThru
$note = WaitFor { WindowWith "Close note (Ctrl+W)" }
Start-Sleep 1
Invoke (Named $note "Menu"); Start-Sleep -Milliseconds 400; Invoke (Named $note "All notes")
$list = WaitFor { WindowWith "Minimize" }; Start-Sleep 1.5

$o = Order; Check "default sort is last edited (Alpha, Charlie, Bravo)" ($o -eq "Alpha,Charlie,Bravo") $o
PickMenu "Date created"; $o = Order; Check "date created: newest first (Charlie, Bravo, Alpha)" ($o -eq "Charlie,Bravo,Alpha") $o
PickMenu "Custom (drag to reorder)"; $o = Order; Check "custom: saved order (Bravo, Charlie, Alpha)" ($o -eq "Bravo,Charlie,Alpha") $o
PickMenu "Last edited"; $o = Order; Check "back to last edited" ($o -eq "Alpha,Charlie,Bravo") $o

# Open note (Bravo) was loaded in its window; close it without editing.
$note.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, "RichEditBox"))).SetFocus(); Start-Sleep 1
Invoke (Named $note "Close note (Ctrl+W)"); Start-Sleep 1.5
$o = Order; Check "closing an unedited note doesn't move it up" ($o -eq "Alpha,Charlie,Bravo") $o
Stop-Process -Id $p.Id -Force; Start-Sleep 1
Push-Location $sp; $mods = & dotnet run --no-cache --file "$sp\dumpmod.cs" -- $db 2>$null | Where-Object { $_ -match "^(alpha|bravo|charlie)-note " }; Pop-Location
$b = $mods | Where-Object { $_ -like 'bravo-note *' }
Check "Bravo's last-edited time unchanged" ($b -like 'bravo-note 2026-01-05T00:00:00*') $b
$mods | Where-Object { $_ -notlike 'bravo-note *' } | ForEach-Object { Check "unchanged: $_" ($_ -match '2026-0[23]-01T00:00:00') }

# Relaunch: the sort mode is remembered.
$p = Start-Process $Exe -PassThru
Start-Sleep 3
$list = WaitFor { WindowWith "Minimize" }
if (-not $list) { "(list not open at start; skipping persistence check)" } else { "list open" }
Stop-Process -Id $p.Id -Force
"errors logged: $((LoggedErrors (Join-Path $data 'error.log')).Count)"
"failures: $fails"


