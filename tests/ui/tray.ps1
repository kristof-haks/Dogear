param([string]$Exe)
# Tray and Ctrl+Alt+N. No mouse or keyboard: the shortcut is simulated by posting WM_HOTKEY to the app's own hidden
# window, and windows are closed through UI Automation.
$sp = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class TW3 {
 public delegate bool EnumProc(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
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
function CloseAll($p) { foreach ($w in Wins $p) { $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }; Start-Sleep 2 }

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
$before = (Wins $p).Count
$h = HiddenWindow $p
Check "hidden window exists" ($h -ne [IntPtr]::Zero)
[TW3]::PostMessage($h, 0x0312, [IntPtr]1, [IntPtr]::Zero) | Out-Null; Start-Sleep 2
$after = (Wins $p).Count
Check "Ctrl+Alt+N (WM_HOTKEY) opens a new note" ($after -eq $before + 1) "($before -> $after windows)"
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

"error.log=$(Test-Path (Join-Path $env:TEMP 'DogearTrayTest\error.log'))"
Remove-Item -Recurse -Force (Join-Path $env:TEMP "DogearTrayTest") -ErrorAction SilentlyContinue
"failures: $fails"
