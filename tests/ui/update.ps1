# What the installer does to a running Dogear before an upgrade: asks Windows Restart Manager to close it (not forced,
# like Inno Setup's CloseApplications). Runs on a test copy with its own data, in two states: with notes and the list
# open, and with every window closed (tray only). No mouse or keyboard.
param([string]$Exe)
$ui = Split-Path $MyInvocation.MyCommand.Path
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class RM {
 [StructLayout(LayoutKind.Sequential)] public struct UNIQUE_PROCESS { public int pid; public System.Runtime.InteropServices.ComTypes.FILETIME start; }
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct PROCESS_INFO {
  public UNIQUE_PROCESS Process; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string AppName;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string ServiceShortName; public int AppType; public uint AppStatus; public uint TSSessionId; [MarshalAs(UnmanagedType.Bool)] public bool Restartable; }
 [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] public static extern int RmStartSession(out uint h, int flags, System.Text.StringBuilder key);
 [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] public static extern int RmRegisterResources(uint h, uint nFiles, string[] files, uint nApps, IntPtr apps, uint nSvc, string[] svc);
 [DllImport("rstrtmgr.dll")] public static extern int RmGetList(uint h, out uint needed, ref uint count, [In, Out] PROCESS_INFO[] info, out uint reasons);
 [DllImport("rstrtmgr.dll")] public static extern int RmShutdown(uint h, uint flags, IntPtr cb);
 [DllImport("rstrtmgr.dll")] public static extern int RmEndSession(uint h);
 public static string Close(string file) {
  uint h; var key = new System.Text.StringBuilder(64); RmStartSession(out h, 0, key);
  try {
   RmRegisterResources(h, 1, new[] { file }, 0, IntPtr.Zero, 0, null);
   uint needed, count = 0, reasons; RmGetList(h, out needed, ref count, null, out reasons);
   var info = new PROCESS_INFO[needed]; count = needed; RmGetList(h, out needed, ref count, info, out reasons);
   string apps = ""; foreach (var i in info) apps += i.AppName + " (type " + i.AppType + ") ";
   int r = RmShutdown(h, 0, IntPtr.Zero);
   return "found: " + apps + "| shutdown result " + r;
  } finally { RmEndSession(h); }
 }
}
"@
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$fails = 0
function Check($name, $ok, $detail = "") { if ($ok) { "PASS  $name $detail" } else { "FAIL  $name $detail"; $script:fails++ } }
function Wins($p) { @($AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))) }

foreach ($state in 'windows open', 'tray only') {
  "-- $state"
  if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: test exe already running"; return }
  $data = Join-Path $env:TEMP 'DogearRmTest'; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data | Out-Null
  $db = Join-Path $data 'notes.db'
  Push-Location $ui; & dotnet run --no-cache --file "$ui\seedsample.cs" -- $db light yes 2>$null | Out-Null; Pop-Location
  $env:DOGEAR_DATA = $data; $p = Start-Process $Exe -PassThru; $env:DOGEAR_DATA = $null
  Start-Sleep 6
  if ($state -eq 'tray only') { foreach ($w in Wins $p) { $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }; Start-Sleep 2 }
  $p.Refresh(); "running: $(-not $p.HasExited), windows: $((Wins $p).Count)"
  $t = [Diagnostics.Stopwatch]::StartNew()
  [RM]::Close($Exe)
  $exited = $p.WaitForExit(15000)
  Check "Restart Manager closed it" $exited "($([int]$t.Elapsed.TotalSeconds) s)"
  if (-not $exited) { Stop-Process -Id $p.Id -Force; Start-Sleep 1 }
  # Notes that were open should open again next time (closing for an update is not the user closing them).
  Push-Location $ui; $open = & dotnet run --no-cache --file "$ui\dumpmod.cs" -- $db 2>$null; Pop-Location
  $stillOpen = @($open | Where-Object { $_ -match 'open=1' } | ForEach-Object { $_.Substring(0, 4) }) -join ','
  if ($state -eq 'windows open') { Check "open notes stay open for next time" ($stillOpen -eq '1111,3333') "($stillOpen)" }
  else { Check "closed notes stay closed" ($stillOpen -eq '') "($stillOpen)" }
}
Remove-Item -Recurse -Force (Join-Path $env:TEMP 'DogearRmTest') -ErrorAction SilentlyContinue
"failures: $fails"
