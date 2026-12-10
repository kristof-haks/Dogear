param([string]$Exe)
# The docked list comes back on the monitor it was docked on (not where its floating window was). Needs two monitors;
# skipped with one. No mouse or keyboard: settings are seeded, windows moved with SetWindowPos.
$sp = Split-Path $MyInvocation.MyCommand.Path
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
 [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
 [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cb; public RECT rcMonitor, rcWork; public uint flags; }
 public static RECT Work(IntPtr h){ var i=new MONITORINFO(); i.cb=Marshal.SizeOf(i); GetMonitorInfo(MonitorFromWindow(h,2), ref i); return i.rcWork; }
 public static RECT Rect(IntPtr h){ RECT r; GetWindowRect(h, out r); return r; }
}
"@
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$script:fails = 0
function Check($ok, $msg) { if ($ok) { "PASS  $msg" } else { "FAIL  $msg"; $script:fails++ } }
function WaitFor([scriptblock]$f, [int]$ms = 8000) {
    $end = (Get-Date).AddMilliseconds($ms)
    do { try { $r = & $f; if ($r) { return $r } } catch {}; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end)
    return $null
}
function TopWindows { $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id))) }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
function WindowWith($name) { foreach ($w in TopWindows) { if (Named $w $name) { return $w } } }
function AnyNamed($name) { foreach ($w in TopWindows) { $e = Named $w $name; if ($e) { return $e } } }
function Invoke($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function HwndOf($w) { [IntPtr]$w.Current.NativeWindowHandle }
Add-Type -AssemblyName System.Windows.Forms
$screens = [System.Windows.Forms.Screen]::AllScreens
if ($screens.Count -lt 2) { "SKIP: needs two monitors"; "failures: 0"; return }
if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: test exe already running"; return }
$first = $screens | Where-Object Primary | Select-Object -First 1
$second = $screens | Where-Object { -not $_.Primary } | Select-Object -First 1
$b = $second.Bounds
$data = Join-Path $env:TEMP "DogearDockMonitorTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$db = Join-Path $data "notes.db"
Push-Location $sp
& dotnet run --no-cache --file "$sp\seedsample.cs" -- $db light no 2>$null | Out-Null
# Docked on the right of the second monitor last time; the floating window was on the first one.
& dotnet run --no-cache --file "$sp\setsetting.cs" -- $db listOpen true 2>$null | Out-Null
& dotnet run --no-cache --file "$sp\setsetting.cs" -- $db listDock right 2>$null | Out-Null
& dotnet run --no-cache --file "$sp\setsetting.cs" -- $db dockMonitor "$($b.X),$($b.Y),$($b.Width),$($b.Height)" 2>$null | Out-Null
& dotnet run --no-cache --file "$sp\setsetting.cs" -- $db listBounds "$($first.Bounds.X + 200),200,400,600" 2>$null | Out-Null
Pop-Location
function Launch { $env:DOGEAR_DATA = $data; $script:p = Start-Process $Exe -PassThru; $env:DOGEAR_DATA = $null; WaitFor { WindowWith "Minimize" } 10000 }
try {
  $list = Launch; Start-Sleep 2
  $r = [W]::Rect((HwndOf $list))
  Check ($r.R -ge $b.Right - 2 -and $r.R -le $b.Right + 10 -and $r.L -ge $b.Left) "starts docked on the right of the second monitor (pane $($r.L)-$($r.R), monitor $($b.Left)-$($b.Right))"
  $wk = [W]::Work((HwndOf $list))
  Check ($wk.R -le $r.L + 10 -and $wk.R -gt $b.Left) "second monitor's work area stops at the pane (work area ends $($wk.R), pane starts $($r.L))"

  # Moved (dragged) to the first monitor: it docks there, and comes back there next time.
  $f = $first.Bounds
  [W]::SetWindowPos((HwndOf $list), [IntPtr]::Zero, $f.X + 300, $f.Y + 100, $r.R - $r.L, $r.B - $r.T, 0x14) | Out-Null; Start-Sleep 2
  $r = [W]::Rect((HwndOf $list))
  Check ($r.R -ge $f.Right - 2 -and $r.R -le $f.Right + 10) "dragged to the first monitor: docks on its right ($($r.L)-$($r.R))"
  Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null; Start-Sleep 1
  $list = Launch; Start-Sleep 2
  $r = [W]::Rect((HwndOf $list))
  Check ($r.R -ge $f.Right - 2 -and $r.R -le $f.Right + 10) "after a restart: docked on the first monitor again ($($r.L)-$($r.R))"
}
finally {
  if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null }
  $errors = LoggedErrors (Join-Path $data "error.log")
  Check ($errors.Count -eq 0) "no errors logged"
  Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
}
"failures: $script:fails"
