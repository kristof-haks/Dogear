param([string]$Exe)
# Errors the app logged, apart from Ctrl+Alt+N being taken (it is whenever your own Dogear is running).
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
# No mouse or keyboard input: only UI Automation Invoke, SetWindowPos and ShowWindow on the test app's own windows.
$ErrorActionPreference = 'Stop'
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
function Scale($w) { [W]::GetDpiForWindow((HwndOf $w)) / 96.0 }
function Resize($w, $wDip, $hDip) { $s = Scale $w; $r = [W]::Rect((HwndOf $w)); [W]::SetWindowPos((HwndOf $w), [IntPtr]::Zero, $r.L, $r.T, [int]($wDip * $s), [int]($hDip * $s), 0x14) | Out-Null; Start-Sleep -Milliseconds 700 }
function SizeDip($w) { $s = Scale $w; $r = [W]::Rect((HwndOf $w)); "{0:N0} x {1:N0}" -f (($r.R - $r.L) / $s), (($r.B - $r.T) / $s) }

# Checks a toolbar: every button visible inside the window, and the width/gap of the buttons.
function Toolbar($w, $names, $label) {
    $s = Scale $w; $wr = $w.Current.BoundingRectangle
    $rects = foreach ($n in $names) { $e = Named $w $n; if (-not $e) { Check $false "$label '$n' found"; return }; $e.Current.BoundingRectangle }
    $inside = @($rects | Where-Object { $_.Width -gt 0 -and $_.Left -ge $wr.Left -and $_.Right -le $wr.Right + 1 }).Count
    Write-Host (Check ($inside -eq $names.Count) "$label all $($names.Count) buttons inside the window ($inside visible)")
    $width = [math]::Round($rects[0].Width / $s, 1); $gap = [math]::Round(($rects[1].Left - $rects[0].Right) / $s, 1)
    Write-Host "      window $(SizeDip $w) DIP, button width $width, gap $gap"
    return @{ Width = $width; Gap = $gap }
}

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: Dogear is running (maybe the user's own copy); not touching it."; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
$env:DOGEAR_DATA = $data
$p = Start-Process $Exe -PassThru
try {
    $list = WaitFor { WindowWith "Minimize" }
    Check ($null -ne $list) "notes list opened with a Minimize button"
    if (-not $list) { return }

    # ---- list: inline editor toolbar adapts ----
    Invoke (Named $list "New note (Ctrl+N)"); Start-Sleep 1
    $card = @("Bold (Ctrl+B)", "Italic (Ctrl+I)", "Underline (Ctrl+U)", "Strikethrough", "Bullets / checklist", "Add image", "Add a screenshot", "Done (Esc)")
    Resize $list 200 600
    $s = Scale $list; $r = [W]::Rect((HwndOf $list))
    Check (($r.R - $r.L) / $s -ge 279) "list can't go below 280 DIP wide (asked 200, got $(SizeDip $list))"
    $null = Toolbar $list @("Trash", "Sort notes") "list narrow search row:"
    $t = Toolbar $list $card "list narrow:"
    Check ($t.Width -le 30 -and $t.Gap -le 1) "list narrow: buttons tightened"
    Resize $list 600 600
    $t = Toolbar $list $card "list wide:"
    Check ($t.Width -ge 31 -and $t.Gap -ge 3.5) "list wide: buttons spread out (32 wide, 4 gap)"
    Resize $list 360 600

    # ---- note window: min size and toolbar ----
    Invoke (Named $list "Open on the desktop")
    $note = WaitFor { WindowWith "Close note (Ctrl+W)" }
    Check ($null -ne $note) "desktop note opened"
    [W]::SetForegroundWindow((HwndOf $note)) | Out-Null; Start-Sleep -Milliseconds 700
    $nb = @("Bold (Ctrl+B)", "Italic (Ctrl+I)", "Underline (Ctrl+U)", "Strikethrough (Ctrl+T)", "Bullets / checklist (Ctrl+Shift+L)", "Add image", "Add a screenshot")
    Resize $note 100 100
    $s = Scale $note; $r = [W]::Rect((HwndOf $note))
    Check ((($r.R - $r.L) / $s -ge 239) -and (($r.B - $r.T) / $s -ge 159)) "note min size 240x160 (asked 100x100, got $(SizeDip $note))"
    Check ((($r.R - $r.L) / $s -lt 300) -and (($r.B - $r.T) / $s -lt 250)) "note shrinks below the old 340x350"
    $t = Toolbar $note $nb "note narrow:"
    if ($t) { Check ($t.Gap -le 1) "note narrow: gaps closed up" }
    Resize $note 500 350
    $t = Toolbar $note $nb "note wide:"
    if ($t) { Check ($t.Width -ge 31 -and $t.Gap -ge 13) "note wide: buttons spread out (32 wide, 14 gap)" }

    # ---- minimize, then bring the list back from a note's menu ----
    Invoke (Named $list "Minimize"); Start-Sleep 1
    Check ([W]::IsIconic((HwndOf $list))) "Minimize minimizes the list"
    Invoke (Named $note "Menu"); Start-Sleep -Milliseconds 800
    Invoke (Named $note "All notes"); Start-Sleep 1
    Check (-not [W]::IsIconic((HwndOf $list))) "Notes list (from a note's menu) restores the minimized list"

    # ---- docked: minimize frees the strip, restore takes it back ----
    $full = [W]::Work((HwndOf $list)); $fullW = $full.R - $full.L
    $floating = New-Object W+RECT; [W]::GetWindowRect((HwndOf $list), [ref]$floating) | Out-Null
    Invoke (Named $list "Dock to the side of the screen"); Start-Sleep -Milliseconds 800
    $item = WaitFor { AnyNamed "Dock to right side" }
    Invoke $item; Start-Sleep 1
    $wk = [W]::Work((HwndOf $list)); Check (($wk.R - $wk.L) -lt $fullW) "docked: screen work area shrinks ($fullW -> $($wk.R - $wk.L) px)"
    Invoke (Named $list "Minimize"); Start-Sleep 1
    $wk = [W]::Work((HwndOf $list)); Check ([W]::IsIconic((HwndOf $list)) -and ($wk.R - $wk.L) -eq $fullW) "docked + minimized: strip given back ($($wk.R - $wk.L) px)"
    Start-Sleep 3
    Check ([W]::IsIconic((HwndOf $list))) "docked + minimized: stays minimized"
    [W]::ShowWindow((HwndOf $list), 9) | Out-Null; Start-Sleep 1   # SW_RESTORE, like clicking it on the taskbar
    $wk = [W]::Work((HwndOf $list)); Check ((-not [W]::IsIconic((HwndOf $list))) -and ($wk.R - $wk.L) -lt $fullW) "restored: docked again ($($wk.R - $wk.L) px)"
    # Minimized another way (the taskbar button, Win+Down): the same.
    [W]::ShowWindow((HwndOf $list), 6) | Out-Null; Start-Sleep 2   # SW_MINIMIZE, like clicking it on the taskbar
    $wk = [W]::Work((HwndOf $list)); Check ([W]::IsIconic((HwndOf $list)) -and ($wk.R - $wk.L) -eq $fullW) "minimized from the taskbar: strip given back ($($wk.R - $wk.L) px)"
    [W]::ShowWindow((HwndOf $list), 9) | Out-Null; Start-Sleep 1
    $wk = [W]::Work((HwndOf $list)); Check ((-not [W]::IsIconic((HwndOf $list))) -and ($wk.R - $wk.L) -lt $fullW) "restored from the taskbar: docked again ($($wk.R - $wk.L) px)"
    Invoke (Named $list "Dock to the side of the screen"); Start-Sleep -Milliseconds 800
    Invoke (WaitFor { AnyNamed "Undock" }); Start-Sleep 1
    $wk = [W]::Work((HwndOf $list)); Check (($wk.R - $wk.L) -eq $fullW) "undocked: work area back to full"
    $back = New-Object W+RECT; [W]::GetWindowRect((HwndOf $list), [ref]$back) | Out-Null
    Check ($back.L -eq $floating.L -and $back.T -eq $floating.T -and $back.R -eq $floating.R -and $back.B -eq $floating.B) "undocked: back where it was before docking ($($floating.L),$($floating.T) -> $($back.L),$($back.T))"
    Check (-not $p.HasExited) "app still running"
    $log = Join-Path $data "error.log"
    Check ((LoggedErrors $log).Count -eq 0) "no errors logged"
    if (Test-Path $log) { Get-Content $log | Select-Object -First 20 }
} finally {
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
    "failures: $script:fails"
}

