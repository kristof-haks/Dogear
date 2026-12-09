param([string]$Exe)
# Update check and offer, against a fake "latest release" served on this PC (DOGEAR_UPDATE_URL), never GitHub.
# No mouse or keyboard: buttons and menu items are invoked through UI Automation, and the tray menu is opened by
# posting the icon's right-click message to the app's own hidden window. Installing an update is tested on a clean
# GitHub runner instead (.github/workflows/update-e2e.yml), because it replaces the installed Dogear.
$sp = Split-Path $MyInvocation.MyCommand.Path
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class TW4 {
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
 [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
 [DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr menu);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetMenuString(IntPtr menu, uint item, System.Text.StringBuilder sb, int n, uint flags);
 // The items of an open popup menu (its window answers MN_GETHMENU; menus can be read from another process).
 public static string[] MenuItems(IntPtr popup) {
  var menu = SendMessage(popup, 0x01E1, IntPtr.Zero, IntPtr.Zero);
  int n = GetMenuItemCount(menu); var items = new string[Math.Max(n, 0)];
  for (int i = 0; i < n; i++) { var sb = new System.Text.StringBuilder(256); GetMenuString(menu, (uint)i, sb, 256, 0x400); items[i] = sb.ToString(); }
  return items;
 }
}
"@
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$fails = 0
function Check($name, $ok, $detail = "") { if ($ok) { "PASS  $name $detail" } else { "FAIL  $name $detail"; $script:fails++ } }
function Cond($prop, $value) { New-Object System.Windows.Automation.PropertyCondition($prop, $value) }
function Wins($p) { @($AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id))) }
function Named($p, $pattern) { foreach ($w in Wins $p) { foreach ($e in $w.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) { if ($e.Current.Name -like $pattern) { return $e } } } }
function Invoke($e) { if ($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } }
function Banner($p) { (Named $p "Dogear * is available")?.Current.Name }

# The tray menu's items: opened by posting WM_TRAY/WM_RBUTTONUP to the app's hidden window, closed with WM_CANCELMODE.
function TrayMenu($p) {
  $h = [TW4]::Find([uint32]$p.Id, "Dogear.Background")
  [TW4]::PostMessage($h, 0x0401, [IntPtr]::Zero, [IntPtr]0x0205) | Out-Null
  $popup = [IntPtr]::Zero; $deadline = (Get-Date).AddSeconds(5)
  while ($popup -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300; $popup = [TW4]::Find([uint32]$p.Id, "#32768") }
  $names = if ($popup -ne [IntPtr]::Zero) { [TW4]::MenuItems($popup) } else { @() }
  [TW4]::PostMessage($h, 0x001F, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 1
  return , @($names | Where-Object { $_ })
}
# The banner's own close button (the window has another button named Close).
function BannerClose($p) {
  foreach ($w in Wins $p) {
    $bar = $w.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty "UpdateBar"))
    if ($bar) { return $bar.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition((Cond $AE::ControlTypeProperty $CT::Button), (Cond $AE::NameProperty "Close")))) }
  }
}

# --- the fake release server (python's built-in one, on this PC only) ---
$port = Get-Random -Minimum 20000 -Maximum 40000
$site = Join-Path $env:TEMP "DogearUpdateSite"; Remove-Item -Recurse -Force $site -ErrorAction SilentlyContinue; New-Item -ItemType Directory $site | Out-Null
$requests = Join-Path $env:TEMP "DogearUpdateRequests.log"
$base = "http://127.0.0.1:$port"
function Serve($version) {
  @{ tag_name = "v$version"; html_url = "$base/release"; assets = @(
      @{ name = "Dogear-Setup-$version.exe"; browser_download_url = "$base/Dogear-Setup-$version.exe" },
      @{ name = "SHA256SUMS.txt"; browser_download_url = "$base/SHA256SUMS.txt" }) } |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $site 'latest.json') -Encoding utf8
}
function StartServer { Start-Process python -ArgumentList "-m", "http.server", $port, "--bind", "127.0.0.1", "--directory", "`"$site`"" -RedirectStandardError $requests -WindowStyle Hidden -PassThru }
function Requests { if (Test-Path $requests) { @(Select-String -Path $requests -Pattern 'GET /latest.json' -ErrorAction SilentlyContinue).Count } else { 0 } }
$server = StartServer; Start-Sleep 2

$data = Join-Path $env:TEMP "DogearUpdateTest"
$db = Join-Path $data "notes.db"
function Seed { Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
  Push-Location $sp; & dotnet run --no-cache --file "$sp\seedsample.cs" -- $db light yes 2>$null | Out-Null; Pop-Location }
function SetSetting($k, $v) { Push-Location $sp; & dotnet run --no-cache --file "$sp\setsetting.cs" -- $db $k $v 2>$null | Out-Null; Pop-Location }
function Launch([string]$url = "$base/latest.json") {
  $env:DOGEAR_DATA = $data; $env:DOGEAR_UPDATE_URL = $url
  $p = Start-Process $Exe -PassThru
  $env:DOGEAR_DATA = $null; $env:DOGEAR_UPDATE_URL = $null
  Start-Sleep 9 # starts, then checks 3 s later
  return $p
}
function Stop($p) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null } }
$current = (Get-Item $Exe).VersionInfo.FileVersion -replace '^(\d+\.\d+\.\d+).*', '$1'

try {
  # A newer version: banner, tray menu item (a test copy isn't installed, so it offers the download page).
  Seed; Serve "9.9.9"
  $p = Launch
  Check "asks the (fake) release server" ((Requests) -ge 1) "($(Requests) requests)"
  Check "newer version: banner shows" ((Banner $p) -eq "Dogear 9.9.9 is available") "($(Banner $p))"
  Check "not installed: button says Download" ([bool](Named $p "Download"))
  Check "What's new link" ([bool](Named $p "What's new"))
  $menu = TrayMenu $p
  Check "tray menu offers it" ($menu -contains "Download Dogear 9.9.9") "($($menu -join ' | '))"

  # Closing the banner hides it for this version, even after a restart; the tray menu still offers the update.
  $close = BannerClose $p
  if ($close) { Invoke $close; Start-Sleep 1 }
  Check "closing the banner hides it" ($close -and -not (Banner $p))
  $menu = TrayMenu $p
  Check "tray menu still offers it after closing the banner" ($menu -contains "Download Dogear 9.9.9") "($($menu -join ' | '))"
  Invoke (Named $p "Settings"); Start-Sleep 1
  Check "Settings still offers it after closing the banner" ([bool](Named $p "Download Dogear 9.9.9"))
  Stop $p
  $before = Requests
  $p = Launch
  Check "after a restart: banner stays closed" (-not (Banner $p))
  Check "after a restart: tray menu still offers it" ((TrayMenu $p) -contains "Download Dogear 9.9.9")
  Check "no new check within a day" ((Requests) -eq $before) "($before -> $(Requests) requests)"
  Stop $p

  # An even newer version brings the banner back.
  Serve "9.9.10"; SetSetting lastUpdateCheck ""
  $p = Launch
  Check "newer again: banner comes back" ((Banner $p) -eq "Dogear 9.9.10 is available") "($(Banner $p))"
  Stop $p

  # Up to date: no banner, nothing in the tray menu, and the earlier offer is forgotten.
  Serve $current; SetSetting lastUpdateCheck ""
  $p = Launch
  Check "same version ($current): no banner" (-not (Banner $p))
  $menu = TrayMenu $p
  Check "same version: no tray menu item" (-not ($menu | Where-Object { $_ -like "*Dogear 9*" }) -and $menu.Count -gt 0) "($($menu -join ' | '))"
  Stop $p

  # Switched off: no request at all.
  Serve "9.9.9"; SetSetting lastUpdateCheck ""; SetSetting autoUpdate false; SetSetting updateLatest ""
  $before = Requests
  $p = Launch
  Check "switched off: never asks" ((Requests) -eq $before) "($before -> $(Requests) requests)"
  Check "switched off: no banner" (-not (Banner $p))
  Stop $p
  SetSetting autoUpdate true

  # Offline: nothing logged; "Check for updates" in Settings says it couldn't connect.
  Stop-Process -Id $server.Id -Force; Start-Sleep 1
  SetSetting lastUpdateCheck ""
  Remove-Item (Join-Path $data "error.log") -ErrorAction SilentlyContinue
  $p = Launch
  Check "offline: nothing logged" ((LoggedErrors (Join-Path $data "error.log")).Count -eq 0)
  Invoke (Named $p "Settings"); Start-Sleep 1
  Check "About shows the version" ([bool](Named $p "Dogear $current. *"))
  Invoke (Named $p "Check for updates"); Start-Sleep 3
  Check "offline: manual check says so" ([bool](Named $p "Couldn't reach GitHub*"))
  Check "up to date: Settings offers no update" (-not (Named $p "Download Dogear *"))
  Stop $p
}
finally {
  Get-Process python -ErrorAction SilentlyContinue | Where-Object { $_.Id -eq $server.Id } | Stop-Process -Force
  $errors = LoggedErrors (Join-Path $data "error.log")
  "errors logged: $($errors.Count)"; $errors | Select-Object -First 5; if ($errors.Count) { $fails++ }
  Remove-Item -Recurse -Force $data, $site, $requests -ErrorAction SilentlyContinue
}
"failures: $fails"
