param([string]$Exe)
# Errors the app logged, apart from Ctrl+Alt+N being taken (it is whenever your own Dogear is running).
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
# Trash, multi-select and folder sync. No mouse or keyboard: UI Automation Invoke on the test app only.
# Needs a test build whose cards always show their … button (hover can't be done without the mouse).
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Cond($prop, $v) { New-Object System.Windows.Automation.PropertyCondition($prop, $v) }
function TopWindows { $AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id)) }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (Cond $AE::NameProperty $name)) }
function WindowWith($name) { foreach ($w in TopWindows) { if (Named $w $name) { return $w } } }
function Invoke($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function WaitFor([scriptblock]$f, $tries = 40) { for ($i = 0; $i -lt $tries; $i++) { try { $r = & $f; if ($r) { return $r } } catch {}; Start-Sleep -Milliseconds 200 } }
function Anywhere($name) { foreach ($w in TopWindows) { $e = $w.FindAll($TS::Descendants, (Cond $AE::NameProperty $name)) | Where-Object { $_.Current.ClassName -ne "ToolTip" -and $_.Current.ControlType.ProgrammaticName -ne "ControlType.Text" } | Select-Object -First 1; if ($e) { return $e } } }
function MenuItem($name) { $i = WaitFor { Anywhere $name } 15; if ($i) { if ($i.GetSupportedPatterns() -contains [System.Windows.Automation.ExpandCollapsePattern]::Pattern) { $i.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } else { Invoke $i }; Start-Sleep 0.8; $true } else { $false } }
function Cards {
  $boxes = $list.FindAll($TS::Descendants, (Cond $AE::ClassNameProperty "RichEditBox")) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Width -gt 0 } | Sort-Object { $_.Current.BoundingRectangle.Top }
  ($boxes | ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1).Trim().Split(' ')[0] }) -join ','
}
function MoreButtons { $list.FindAll($TS::Descendants, (Cond $AE::NameProperty "More options")) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.ClassName -eq "Button" } | Sort-Object { $_.Current.BoundingRectangle.Top } }
function SelText { $t = $list.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty "SelectionText")); if ($t -and -not $t.Current.IsOffscreen) { $t.Current.Name } else { "" } }
function FileOf($id) { $f = Join-Path $folder "$id.json"; if (Test-Path $f) { Get-Content $f -Raw | ConvertFrom-Json } }
$fails = 0
function Check($label, $ok, $detail) { if ($ok) { "PASS  $label" } else { "FAIL  $label"; $script:fails++ }; if ($detail) { "      $detail" } }

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: test exe already running"; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$folder = Join-Path $data "OneDriveFolder"; New-Item -ItemType Directory $folder | Out-Null
$db = Join-Path $data "notes.db"
Push-Location $sp; $seeded = & dotnet run --no-cache --file "$sp\seedtrash.cs" -- $db $folder 2>$null; Pop-Location
if ($seeded -notcontains "seeded") { "SEED FAILED: $seeded"; return }
$D = "dddddddddddddddddddddddddddddddd"
'{"Id":"' + $D + '","Rtf":"{\\rtf1\\ansi Delta note\\par}","PlainText":"Delta note","Color":"Purple","Created":"2026-01-05T00:00:00Z","Modified":"2026-03-05T00:00:00Z","DeletedAt":null,"Stamp":"2026-03-05T00:00:00Z","Purged":false}' | Set-Content (Join-Path $folder "$D.json") -NoNewline
'{"Id":"x"}' | Set-Content (Join-Path $folder "$D-OTHERPC.json") -NoNewline  # a OneDrive conflict copy: ignored

$env:DOGEAR_DATA = $data
$p = Start-Process $Exe -PassThru
$list = WaitFor { WindowWith "Minimize" }
if (-not $list) { "ABORT: list didn't open"; Stop-Process -Id $p.Id -Force; return }
Start-Sleep 4

$c = Cards; Check "list: synced-in Delta shown, trashed notes not (Delta, Alpha, Bravo, Charlie)" ($c -eq "Delta,Alpha,Bravo,Charlie") $c
Check "exported: a file for each local note" ((FileOf "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") -and (FileOf "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee")) ""
Check "8-day-old trash purged (no file written for it)" (-not (FileOf "ffffffffffffffffffffffffffffffff")) ""

# Select one card from its menu, then Select all.
Invoke (MoreButtons)[1]; Start-Sleep 0.6
Check "card menu has Select" (MenuItem "Select") ""
$s = SelText; Check "selection bar: 1 selected" ($s -eq "1 selected") $s
Invoke (Named $list "Select all (Ctrl+A)"); Start-Sleep 0.5
$s = SelText; Check "Select all: 4 selected" ($s -eq "4 selected") $s
$da = Named $list "Deselect all"; Check "button becomes Deselect all" ($da -ne $null) ""
Invoke $da; Start-Sleep 0.5; Check "Deselect all clears" ((SelText) -eq "") (SelText)
Invoke (MoreButtons)[1]; Start-Sleep 0.6; $null = MenuItem "Select"
Invoke (Named $list "Select all (Ctrl+A)"); Start-Sleep 0.5

# The menu of a selected card acts on all of them: colour them all Gray.
Invoke (MoreButtons)[0]; Start-Sleep 0.6
$ok = MenuItem "Color"; $ok = $ok -and (MenuItem "Sky")
Start-Sleep 2.5
$grays = @("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","cccccccccccccccccccccccccccccccc",$D) | Where-Object { (FileOf $_).Color -eq "Sky" }
Check "selection menu: Color applies to all 4 (and syncs)" ($ok -and $grays.Count -eq 4) "$($grays.Count) gray"

# Deselect one (Cancel, then reselect three), delete the selection.
Invoke (Named $list "Cancel (Esc)"); Start-Sleep 0.5
Check "Cancel clears the selection" ((SelText) -eq "") (SelText)
Invoke (MoreButtons)[0]; Start-Sleep 0.6; $null = MenuItem "Select"
Start-Sleep 0.5; $m = MoreButtons; "      (more buttons: $($m.Count))"; Invoke $m[2]; Start-Sleep 0.6; $null = MenuItem "Select"
$s = SelText; Check "selected 2 (Delta, Bravo)" ($s -eq "2 selected") $s
Invoke (Named $list "Delete"); Start-Sleep 2.5
$c = Cards; Check "deleted 2: Alpha, Charlie left" ($c -eq "Alpha,Charlie") $c
Check "trash synced: Delta's file has deletedAt" ((FileOf $D).DeletedAt -ne $null) ""

# Trash page.
Invoke (Named $list "Trash"); Start-Sleep 1.5
$c = Cards; Check "trash: Bravo/Delta (just deleted) then Echo" (($c -eq "Delta,Bravo,Echo") -or ($c -eq "Bravo,Delta,Echo")) $c
$stamp = $list.FindAll($TS::Descendants, (Cond $AE::ClassNameProperty "TextBlock")) | Where-Object { $_.Current.Name -match "days? left" } | ForEach-Object { $_.Current.Name }
Check "days left shown (7 and 5)" (($stamp -contains "7 days left") -and ($stamp -contains "5 days left")) ($stamp -join ', ')
Invoke (MoreButtons)[2]; Start-Sleep 0.6
Check "trash menu: Restore" (MenuItem "Restore") ""
Start-Sleep 1
$c = Cards; Check "Echo restored (gone from trash)" ($c -notmatch "Echo") $c
Invoke (Named $list "Back"); Start-Sleep 1.5
$c = Cards; Check "Echo back in the list" ($c -match "Echo") $c

# Another PC edits Charlie (newer stamp): shows up here.
$f = Join-Path $folder "cccccccccccccccccccccccccccccccc.json"; $j = Get-Content $f -Raw | ConvertFrom-Json
$j.Rtf = '{\rtf1\ansi Changed elsewhere\par}'; $j.PlainText = 'Changed elsewhere'; $j.Stamp = (Get-Date).ToUniversalTime().AddMinutes(1).ToString("o")
($j | ConvertTo-Json -Compress) | Set-Content $f -NoNewline
Start-Sleep 4
$c = Cards; Check "remote edit arrives (Changed...)" ($c -match "Changed") $c

# Another PC deleted Alpha for good.
'{"Id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","Purged":true,"Stamp":"' + (Get-Date).ToUniversalTime().AddMinutes(1).ToString("o") + '"}' | Set-Content (Join-Path $folder "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.json") -NoNewline
Start-Sleep 4
$c = Cards; Check "remote purge removes Alpha" ($c -notmatch "Alpha") $c

# Empty the trash: asks, then purged files are left for other PCs.
Invoke (Named $list "Trash"); Start-Sleep 1.5
Invoke (Named $list "Empty trash"); Start-Sleep 1
$ok = MenuItem "Delete forever"
Start-Sleep 3
$c = Cards; Check "trash emptied" ($ok -and $c -eq "") $c
$et = Named $list "Nothing in the trash"; Check "'Nothing in the trash' shown after" ($et -and -not $et.Current.IsOffscreen) ""
$eb = Named $list "Empty trash"; Check "Empty trash button hidden while empty" (-not $eb -or $eb.Current.IsOffscreen) ""
Check "purged files written for Bravo and Delta" ((FileOf "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb").Purged -and (FileOf $D).Purged) ""

Check "app still running" (-not $p.HasExited) ""
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
$err = Join-Path $data 'error.log'
Check "no errors logged" ((LoggedErrors $err).Count -eq 0) ((LoggedErrors $err) -join ' ')
"failures: $fails"
