<#
  Uses the window like a person would, through UI Automation, and takes screenshots.
  It CHANGES the machine, so it only runs on a disposable one (GitHub Actions).
#>
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This script changes the machine. Run it on a disposable one.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
'@
[Native.Window]::SetProcessDPIAware() | Out-Null

$shots = Join-Path (Get-Location) 'reports'
New-Item $shots -ItemType Directory -Force | Out-Null
$data = Join-Path $env:RUNNER_TEMP ('gui-' + [guid]::NewGuid().ToString('N') + '\snapshots')
$UIA = [Windows.Automation.AutomationElement]
$Descendants = [Windows.Automation.TreeScope]::Descendants

function Check($ok, $what) { if ($ok) { "PASS  $what" } else { $script:failed = $true; "FAIL  $what" } }
function Wait-For([scriptblock]$test, $what, $seconds = 60) {
    $limit = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $limit) { $found = & $test; if ($found) { return $found }; Start-Sleep -Milliseconds 250 }
    Save-Shot 'timeout'
    throw "Timeout: $what"
}
function Find($id) { $script:window.FindFirst($Descendants, [Windows.Automation.PropertyCondition]::new($UIA::AutomationIdProperty, $id)) }
function Get-Texts {
    $condition = [Windows.Automation.PropertyCondition]::new($UIA::ControlTypeProperty, [Windows.Automation.ControlType]::Text)
    ($script:window.FindAll($Descendants, $condition) | ForEach-Object { $_.Current.Name }) -join "`n"
}
function Selected($id) { ((Find $id).GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() | ForEach-Object { $_.Current.Name }) -join '' }
function Push($id) { (Find $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Save-Shot($name) {
    if (-not $script:process -or $script:process.HasExited) { return }
    $r = $script:window.Current.BoundingRectangle
    $image = [Drawing.Bitmap]::new([int]$r.Width, [int]$r.Height)
    $graphics = [Drawing.Graphics]::FromImage($image)
    $dc = $graphics.GetHdc()
    $renderFullContent = 2
    [Native.Window]::PrintWindow($script:process.MainWindowHandle, $dc, $renderFullContent) | Out-Null
    $graphics.ReleaseHdc($dc)
    $image.Save("$shots/window-$name.png")
}
function Open-Tool($language) {
    $script:process = Start-Process $Exe -ArgumentList "--lang $language --data-dir $data" -PassThru
    $limit = (Get-Date).AddSeconds(60)
    while ($script:process.MainWindowHandle -eq 0 -or -not $script:process.MainWindowTitle) {
        if ($script:process.HasExited) { throw "The program stopped, exit code $($script:process.ExitCode)" }
        if ((Get-Date) -gt $limit) { throw 'No window' }
        Start-Sleep -Milliseconds 250; $script:process.Refresh()
    }
    [Native.Window]::SetWindowPos($script:process.MainWindowHandle, 0, 0, 0, 980, 740, 0) | Out-Null
    [Native.Window]::SetForegroundWindow($script:process.MainWindowHandle) | Out-Null
    $script:window = $UIA::FromHandle($script:process.MainWindowHandle)
    Start-Sleep -Milliseconds 800
}
function Wait-Idle { Start-Sleep -Milliseconds 400; Wait-For { (Find 'Search').Current.IsEnabled } 'end of work' | Out-Null }

$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
try {
    Open-Tool 'fr'
    Check ($process.MainWindowTitle -eq "Qu'est-ce qui a changé sur ce PC ?") 'the window opens in French'
    Save-Shot '1-start-fr'

    function Click-Daily { (Find 'Daily').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Seconds 2 }
    function Is-Ticked { (Find 'Daily').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }
    function Is-Scheduled { [bool](Get-ScheduledTask | Where-Object TaskName -like 'pc-what-changed*') }
    Check (-not (Is-Ticked) -and -not (Is-Scheduled)) 'the daily snapshot is off at first'
    Click-Daily
    Check ((Is-Ticked) -and (Is-Scheduled)) "ticking the box creates the task ($((Find 'DailyText').Current.Name))"
    Save-Shot '1b-daily-fr'
    Click-Daily
    Check (-not (Is-Ticked) -and -not (Is-Scheduled)) 'clearing the box deletes it'

    (Find 'More').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    Push 'Snapshot'; Wait-Idle
    Check ((Find 'Message').Current.Name -match 'enregistré') "a snapshot can be taken ($((Find 'Message').Current.Name))"
    Check (@(Get-ChildItem $data -Filter 'snapshot-*.json.gz').Count -eq 1) 'the snapshot is stored'

    Set-ItemProperty $run 'TrialWindowApp' 'notepad.exe --password hunter2'
    Set-Service Spooler -StartupType Disabled
    Push 'Search'; Wait-Idle
    $texts = Get-Texts
    Check ($texts -match 'TrialWindowApp') 'the startup app appears'
    Check ($texts -match 'Print Spooler|Spouleur') 'the disabled service appears'
    Check ($texts -match 'Pourquoi ici') 'each change says why it is there'
    Check ($texts -match 'Le premier relevé utilisable') 'the window says what it cannot show'
    Check ($texts -notmatch 'hunter2') 'the password is hidden'
    Check ($texts -notmatch '(?m)^(gui|report|reason|level|event|field|value|missing|when|sign)\.\w') 'no raw text key is visible'
    (Find 'More').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    Start-Sleep -Milliseconds 500
    Save-Shot '2-result-fr'

    (Find 'More').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    Push 'Compare'; Wait-Idle
    $texts = Get-Texts
    Check ((Find 'Message').Current.Name -eq '') "the comparison by hand gives no error ($((Find 'Message').Current.Name))"
    Check ($texts -match 'TrialWindowApp' -and $texts -notmatch 'Le premier relevé utilisable') 'two snapshots can be compared by hand'
    Check ((Selected 'First') -and (Selected 'Second') -and (Selected 'First') -ne (Selected 'Second')) "the two lists show two snapshots ($(Selected 'First') / $(Selected 'Second'))"

    Push 'Language'; Start-Sleep -Milliseconds 800
    $process.Refresh()
    Check ($process.MainWindowTitle -eq 'What changed on this PC?') 'the language can be switched'
    Check ((Selected 'First') -and (Selected 'Second') -and (Selected 'First') -ne (Selected 'Second')) "the two lists keep their choice ($(Selected 'First') / $(Selected 'Second'))"
    Check ((Get-Texts) -match 'Why here' -and (Get-Texts) -notmatch 'Pourquoi ici') 'the results follow the language'
    Save-Shot '3-result-en'
    (Find 'More').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    Push 'Search'; Wait-Idle
    Start-Sleep -Seconds 1
    Save-Shot '3b-search-en'

    (Find 'HideNames').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    $file = Join-Path $shots 'window-export.html'
    Push 'Export'
    $dialogClass = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new($UIA::ClassNameProperty, '#32770'), [Windows.Automation.PropertyCondition]::new($UIA::ProcessIdProperty, $process.Id))
    $dialog = Wait-For { $UIA::RootElement.FindFirst($Descendants, $dialogClass) } 'save dialog' 30
    # The proposed name and folder are kept, and no key is used: another window may hold the keyboard on a test machine.
    $save = Wait-For { $dialog.FindFirst($Descendants, [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new($UIA::AutomationIdProperty, '1'), [Windows.Automation.PropertyCondition]::new($UIA::ClassNameProperty, 'Button'))) } 'save button' 20
    Start-Sleep -Seconds 1
    $click = 0x00F5
    [Native.Window]::PostMessage($save.Current.NativeWindowHandle, $click, 0, 0) | Out-Null
    $saved = Wait-For { if ((Find 'Message').Current.Name -match 'Report saved: (.+)$') { $Matches[1] } } 'exported report' 20
    Copy-Item $saved $file
    Start-Sleep -Milliseconds 800
    $html = Get-Content $file -Raw
    Check ($html -match 'TrialWindowApp' -and $html -notmatch [regex]::Escape($env:COMPUTERNAME)) 'the report is saved, without the PC name'
    Check ((Find 'Open') -ne $null) 'the saved report can be opened'

    $process.CloseMainWindow() | Out-Null
    Check ($process.WaitForExit(10000) -and $process.ExitCode -eq 0) 'the window closes'

    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme 0 -Type DWord -Force
    Open-Tool 'fr'
    (Find 'DateUnknown').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Push 'Search'; Wait-Idle
    Start-Sleep -Seconds 1
    Save-Shot '4-dark-fr'
    Check ((Get-Texts) -match 'TrialWindowApp') 'the search works without a date, in dark mode'
}
finally {
    if ($process -and -not $process.HasExited) { $process.Kill() }
    Remove-ItemProperty $run 'TrialWindowApp' -ErrorAction SilentlyContinue
    Set-Service Spooler -StartupType Automatic
}
if ($failed) { exit 1 }
