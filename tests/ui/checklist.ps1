param([string]$Exe)
# Errors the app logged, apart from Ctrl+Alt+N being taken (it is whenever your own Dogear is running).
function LoggedErrors($f) { if (Test-Path $f) { @(Get-Content $f | Where-Object { $_ -and $_ -notmatch 'shortcut is already in use' }) } else { @() } }
# The bullet button cycles plain -> bullets -> checklist -> plain. No mouse or keyboard: UI Automation only, on the
# test app's own windows. The editor's text is read back through UIA's TextPattern.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$fails = 0
function Check($ok, $msg) { if ($ok) { "PASS  $msg" } else { "FAIL  $msg"; $script:fails++ } }
function Named($root, $name) { $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
function Press($el) {
    try { $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
    catch { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    Start-Sleep -Milliseconds 600
}
function EditorText($root) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::IsTextPatternAvailableProperty, $true)
    foreach ($e in $root.FindAll($TS::Descendants, $cond)) {
        if ($e.Current.ClassName -eq "RichEditBox" -and $e.Current.IsKeyboardFocusable) {
            return $e.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1).TrimEnd("`r", "`n")
        }
    }
}

if (Get-Process Dogear -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) { "ABORT: Dogear is running (maybe the user's own copy); not touching it."; return }
$data = Join-Path $env:TEMP "DogearUiTest"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory $data -Force | Out-Null
$env:DOGEAR_DATA = $data
$p = Start-Process $Exe -PassThru
$env:DOGEAR_DATA = $null
try {
    Start-Sleep 5
    $list = $AE::RootElement.FindFirst($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))
    $new = Named $list "New note (Ctrl+N)"
    $new.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    $button = Named $list "Bullets / checklist"
    Check ($null -ne $button) "bullet button is labelled 'Bullets / checklist'"
    Press $button
    Check ((EditorText $list) -eq "") "1st press: a bullet (no text added)"
    Press $button
    Check ((EditorText $list) -eq "$([char]0x2610) ") "2nd press: a checklist box"
    Press $button
    Check ((EditorText $list) -eq "") "3rd press: back to a plain line"
    Check (-not $p.HasExited) "app still running"
    Check ((LoggedErrors (Join-Path $data "error.log")).Count -eq 0) "no errors logged"
}
finally {
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
    Start-Sleep 1
    Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
}
"failures: $fails"
