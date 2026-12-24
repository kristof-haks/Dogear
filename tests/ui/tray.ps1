param([string]$Exe)
# Errors the app logged, apart from Ctrl+Alt+N being taken (it is whenever your own Dogear is running).
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
# Tray and Ctrl+Alt+N. No mouse or keyboard: the shortcut is simulated by posting WM_HOTKEY to the app's own hidden
# window, and windows are closed through UI Automation.
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class TW3 {
 public delegate bool EnumProc(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
 public static IntPtr Find(uint pid, string cls) {
  IntPtr found = IntPtr.Zero;
  EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); var sb = new System.Text.StringBuilder(256); GetClassName(h, sb, 256);
   if (p == pid && sb.ToString() == cls) { found = h; return false; } return true; }, IntPtr.Zero);
  return found;
 }
}
"@
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$fails = 0
function Check($name, $ok, $detail = "") { if ($ok) { "PASS  $name $detail" } else { "FAIL  $name $detail"; $script:fails++ } }
function Wins($p) { @($AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))) }
function HiddenWindow($p) { [TW3]::Find([uint32]$p.Id, "Dogear.Background") }
# One window at a time, each gone before the next: Windows App SDK 2.7 drops a close request sent to another window in the
# few milliseconds after a note that UI Automation has looked into (its editor, below) is closed.
function CloseAll($p) {
  foreach ($w in Wins $p) {
    $left = (Wins $p).Count - 1
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    for ($i = 0; $i -lt 25 -and (Wins $p).Count -gt $left; $i++) { Start-Sleep -Milliseconds 200 }
  }
  Start-Sleep 2
}

function Launch([string]$tray) {
  $data = Join-Path $env:TEMP "DogearTrayTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data -Force | Out-Null
  Push-Location $sp; $s = & dotnet run --no-cache --file "$sp\seedsample.cs" -- (Join-Path $data "notes.db") light yes 2>$null; Pop-Location
  if ($tray -eq "off") { Push-Location $sp; & dotnet run --no-cache --file "$sp\setsetting.cs" -- (Join-Path $data "notes.db") trayIcon false 2>$null | Out-Null; Pop-Location }
  $env:DOGEAR_DATA = $data
  $p = Start-Process $Exe -PassThru
  $env:DOGEAR_DATA = $null
  Start-Sleep 6
  return $p
}

# --- tray on (default) ---
$p = Launch "on"
$beforeWins = Wins $p; $before = $beforeWins.Count; $beforeHandles = $beforeWins | ForEach-Object { $_.Current.NativeWindowHandle }
$h = HiddenWindow $p
Check "hidden window exists" ($h -ne [IntPtr]::Zero)
[TW3]::PostMessage($h, 0x0312, [IntPtr]1, [IntPtr]::Zero) | Out-Null; Start-Sleep 2
$afterWins = Wins $p; $after = $afterWins.Count
Check "Ctrl+Alt+N (WM_HOTKEY) opens a new note" ($after -eq $before + 1) "($before -> $after windows)"
# It opens at the mouse pointer: the pointer is on the new note (unless it's off the work area, e.g. on the taskbar).
$new = $afterWins | Where-Object { $_.Current.NativeWindowHandle -notin $beforeHandles } | Select-Object -First 1
$pt = New-Object TW3+POINT; [TW3]::GetCursorPos([ref]$pt) | Out-Null
$r = New-Object TW3+RECT; [TW3]::GetWindowRect([IntPtr]$new.Current.NativeWindowHandle, [ref]$r) | Out-Null
$wa = [System.Windows.Forms.Screen]::FromPoint((New-Object System.Drawing.Point($pt.X, $pt.Y))).WorkingArea
$onNote = $pt.X -ge $r.L -and $pt.X -lt $r.R -and $pt.Y -ge $r.T -and $pt.Y -lt $r.B
Check "new note opens at the pointer" ($onNote -or -not $wa.Contains($pt.X, $pt.Y)) "(pointer $($pt.X),$($pt.Y); note $($r.L),$($r.T)-$($r.R),$($r.B))"
Check "new note fully on screen" ($r.L -ge $wa.Left -and $r.T -ge $wa.Top -and $r.R -le $wa.Right -and $r.B -le $wa.Bottom) "(work area $($wa.Left),$($wa.Top)-$($wa.Right),$($wa.Bottom))"
# In front and ready to type into.
$fg = [TW3]::GetForegroundWindow()
$ed = $new.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, "RichEditBox"))) | Select-Object -First 1
Check "new note is in front" ($fg -eq [IntPtr]$new.Current.NativeWindowHandle)
Check "new note's editor has the keyboard focus" ($ed -and $ed.Current.HasKeyboardFocus)
CloseAll $p
$p.Refresh()
Check "tray on: app keeps running after every window is closed" (-not $p.HasExited) "(windows left: $((Wins $p).Count))"
[TW3]::PostMessage($h, 0x0312, [IntPtr]1, [IntPtr]::Zero) | Out-Null; Start-Sleep 2
Check "shortcut works with no windows open" ((Wins $p).Count -eq 1)
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }

# --- tray off ---
$p = Launch "off"
CloseAll $p
Start-Sleep 2; $p.Refresh()
Check "tray off: app quits after the last window closes" $p.HasExited
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }

"errors logged: $((LoggedErrors (Join-Path $env:TEMP 'DogearTrayTest\error.log')).Count)"
Remove-Item -Recurse -Force (Join-Path $env:TEMP "DogearTrayTest") -ErrorAction SilentlyContinue
"failures: $fails"
