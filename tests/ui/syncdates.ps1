param([string]$Exe)
# Sync files that carry a wrong date, or delete a note, can't cost you your notes: a date in the future counts as the
# time the file was written, and a note deleted by another PC goes to the trash first. No mouse or keyboard.
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Cond($prop, $v) { New-Object System.Windows.Automation.PropertyCondition($prop, $v) }
function TopWindows { $AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id)) }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (Cond $AE::NameProperty $name)) }
function WindowWith($name) { foreach ($w in TopWindows) { if (Named $w $name) { return $w } } }
function WaitFor([scriptblock]$f, $tries = 40) { for ($i = 0; $i -lt $tries; $i++) { try { $r = & $f; if ($r) { return $r } } catch {}; Start-Sleep -Milliseconds 200 } }
function Invoke($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Cards {
  ($list.FindAll($TS::Descendants, (Cond $AE::ClassNameProperty "RichEditBox")) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Width -gt 0 } |
    ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1).Trim().Split(' ')[0] } | Sort-Object) -join ','
}
function FileOf($id) { $f = Join-Path $folder "$id.json"; if (Test-Path $f) { Get-Content $f -Raw | ConvertFrom-Json } }
function Utc($days) { (Get-Date).ToUniversalTime().AddDays($days).ToString("o") }
function Plant($id, $fields) {
  $j = @{ Id = $id; Rtf = ""; PlainText = ""; Color = "Lemon"; Created = "2026-01-01T00:00:00Z"; Modified = "2026-03-01T00:00:00Z" }
  foreach ($k in $fields.Keys) { $j[$k] = $fields[$k] }
  $j | ConvertTo-Json | Set-Content (Join-Path $folder "$id.json")
}
function StartApp {
  $script:p = Start-Process $Exe -PassThru
  $script:list = WaitFor { WindowWith "Minimize" }
  Start-Sleep 4
}
function StopApp { Stop-Process -Id $p.Id -Force; $p.WaitForExit() }
$fails = 0
function Check($label, $ok, $detail) { if ($ok) { "PASS  $label" } else { "FAIL  $label"; $script:fails++ }; if ($detail) { "      $detail" } }

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: test exe already running"; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$folder = Join-Path $data "OneDriveFolder"; New-Item -ItemType Directory $folder | Out-Null
Push-Location $sp; $seeded = & dotnet run --no-cache --file "$sp\seedtrash.cs" -- (Join-Path $data "notes.db") $folder 2>$null; Pop-Location
if ($seeded -notcontains "seeded") { "SEED FAILED: $seeded"; return }
$A = 'a' * 32; $B = 'b' * 32; $C = 'c' * 32; $E = 'e' * 32
$env:DOGEAR_DATA = $data

# Files from another PC, all dated 2099: an edit of Alpha, Bravo deleted for good, Echo (in the trash here) deleted for
# good. And Charlie, put in the trash long ago according to its file.
Plant $A @{ Rtf = "{\rtf1\ansi Edited elsewhere\par}"; PlainText = "Edited elsewhere"; Stamp = "2099-01-01T00:00:00Z" }
Plant $B @{ Purged = $true; Stamp = "2099-01-01T00:00:00Z" }
Plant $E @{ Purged = $true; Stamp = "2099-01-01T00:00:00Z" }
Plant $C @{ Rtf = "{\rtf1\ansi Charlie note\par}"; PlainText = "Charlie note"; DeletedAt = "2026-01-01T00:00:00Z"; Stamp = (Utc 0) }
StartApp
if (-not $list) { "ABORT: list didn't open"; StopApp; return }
$c = Cards; Check "the edit arrives, deleted notes leave the list" ($c -eq "Edited") $c
Invoke (Named $list "Trash"); Start-Sleep 1.5
$c = Cards; Check "deleted notes are all in the trash" ($c -eq "Bravo,Charlie,Echo") $c
StopApp

# The trash is emptied of old notes at every start: the ones above only just got there. The files still say 2099.
StartApp
Invoke (Named $list "Trash"); Start-Sleep 1.5
$c = Cards; Check "still in the trash after a restart" ($c -eq "Bravo,Charlie,Echo") $c
Check "the files that deleted them are left alone" ((FileOf $B).Purged -and (FileOf $E).Purged) ""
Invoke (Named $list "Back"); Start-Sleep 1

# A later edit wins over the one dated 2099, here and in the folder. (Written straight to the database,
# as if typed with sync turned off.)
StopApp
Push-Location $sp; & dotnet run --no-cache --file "$sp\editnote.cs" -- (Join-Path $data "notes.db") $A "Mine again" 2>$null | Out-Null; Pop-Location
StartApp
$c = Cards; Check "a later edit isn't undone by the file dated 2099" ($c -eq "Mine") $c
Check "and is written to the folder" ((FileOf $A).PlainText -eq "Mine again") (FileOf $A).PlainText

# Two PCs that both saved a date in 2099 (from before it was corrected) settle on one copy, instead of each writing its
# own over the other's again and again.
StopApp
$data2 = Join-Path $data "pc2"; New-Item -ItemType Directory $data2 | Out-Null
Push-Location $sp; & dotnet run --no-cache --file "$sp\editnote.cs" -- (Join-Path $data "notes.db") $A "Same on both" "2099-01-01T00:00:00.0000000Z" 2>$null | Out-Null; Pop-Location
Copy-Item (Join-Path $data "notes.db*") $data2
Plant $A @{ Rtf = "{\rtf1\ansi Same on both\par}"; PlainText = "Same on both"; Stamp = "2099-01-01T00:00:00Z" }
StartApp
$env:DOGEAR_DATA = $data2; $p2 = Start-Process $Exe -PassThru; Start-Sleep 12
$file = Get-Item (Join-Path $folder "$A.json"); $writes = 0; $last = $file.LastWriteTimeUtc
for ($i = 0; $i -lt 60; $i++) { Start-Sleep -Milliseconds 200; $file.Refresh(); if ($file.LastWriteTimeUtc -ne $last) { $writes++; $last = $file.LastWriteTimeUtc } }
Check "two PCs with a saved date in 2099 stop rewriting the file" ($writes -eq 0) "$writes writes in 12 seconds"
Check "second PC still running" (-not $p2.HasExited) ""
Stop-Process -Id $p2.Id -Force -ErrorAction SilentlyContinue
Check "second PC: no errors logged" ((LoggedErrors (Join-Path $data2 'error.log')).Count -eq 0) ""

Check "app still running" (-not $p.HasExited) ""
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
$err = Join-Path $data 'error.log'
Check "no errors logged" ((LoggedErrors $err).Count -eq 0) ((LoggedErrors $err) -join ' ')
"failures: $fails"
