<#
  Full trial on a real Windows machine: takes snapshots, installs a small program, adds a startup app.
  It CHANGES the machine, so it only runs on a disposable one (GitHub Actions) unless -IUnderstand is given.
#>
param([Parameter(Mandatory)][string]$Exe, [switch]$IUnderstand)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS -and -not $IUnderstand) { throw 'This script installs software. Run it on a disposable machine.' }

$data = Join-Path $env:RUNNER_TEMP ("data-" + [guid]::NewGuid().ToString('N'))
function Tool { & $Exe @args --data-dir $data --lang en; if ($LASTEXITCODE -ne 0) { throw "exit code $LASTEXITCODE" } }
function Compared { (& $Exe compare --json --data-dir $data | Out-String) | ConvertFrom-Json }
function Check($ok, $what) { if ($ok) { "PASS  $what" } else { $script:failed = $true; "FAIL  $what" } }
function Read-Snapshot($folder) {
    $file = Get-ChildItem $folder -Filter 'snapshot-*.json.gz' | Sort-Object Name | Select-Object -Last 1
    $reader = [IO.StreamReader]::new([IO.Compression.GZipStream]::new([IO.File]::OpenRead($file.FullName), [IO.Compression.CompressionMode]::Decompress))
    try { $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
}

$os = Get-CimInstance Win32_OperatingSystem
"$($os.Caption) $($os.Version) $env:PROCESSOR_ARCHITECTURE, exe $([math]::Round((Get-Item $Exe).Length / 1MB, 1)) MB"

'--- Two snapshots in a row'
Tool snapshot
$first = Read-Snapshot $data
Tool snapshot
Tool compare --show-hidden
$r = Compared
Check ($r.changes.Count -eq 0) 'two snapshots in a row show no change'
Check ($first.durationMs -lt 30000) "the first snapshot, the slowest, takes less than 30 s ($($first.durationMs) ms)"
foreach ($s in $first.sources) {
    Check ($s.status -in 'ok', 'partial') "source $($s.source) was read ($($s.items.Count) items, $($s.durationMs) ms)"
}
foreach ($name in 'programs', 'drivers', 'services', 'tasks', 'disks', 'network', 'hardware', 'updates') {
    Check (($first.sources | Where-Object source -eq $name).items.Count -gt 0) "source $name is not empty"
}

'--- Install PuTTY and add a startup app that has a password in its command line'
$msi = Join-Path $env:RUNNER_TEMP 'putty.msi'
Invoke-WebRequest 'https://the.earth.li/~sgtatham/putty/0.83/w64/putty-64bit-0.83-installer.msi' -OutFile $msi
$p = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "msiexec $($p.ExitCode)" }
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run 'TrialStartupApp' 'notepad.exe --password hunter2'
$service = 'Spooler'
$mode = (Get-Service $service).StartType
Set-Service $service -StartupType $(if ($mode -eq 'Disabled') { 'Manual' } else { 'Disabled' })
schtasks /create /tn TrialTask /tr notepad.exe /sc daily /st 03:00 /f | Out-Null

Tool snapshot; Tool compare --show-hidden
& $Exe compare --data-dir $data --lang fr
$r = Compared
Check ($r.changes.change | Where-Object { $_.source -eq 'programs' -and $_.kind -eq 'added' -and $_.name -like 'PuTTY*' }) 'the installed program appears'
Check ($r.changes.change | Where-Object { $_.source -eq 'startup' -and $_.kind -eq 'added' -and $_.name -eq 'TrialStartupApp' }) 'the startup app appears'
Check ($r.changes.change | Where-Object { $_.source -eq 'services' -and $_.kind -eq 'modified' -and $_.after.key -eq $service }) 'the changed service appears'
Check ($r.changes.change | Where-Object { $_.source -eq 'tasks' -and $_.kind -eq 'added' -and $_.name -eq 'TrialTask' }) 'the scheduled task appears'
# A machine that has just started may still be installing Store apps or adjusting a service. That is real, so it is shown apart.
function By-Windows($changes) { @($changes | Where-Object { $_.change.source -eq 'storeApps' -or ($_.reason -eq 'serviceStart' -and $_.change.name -notmatch 'Spool') }) }
$own = By-Windows $r.changes
$own | ForEach-Object { "NOTE  changed by Windows itself: $($_.change.source) $($_.change.name)" }
Check ($r.changes.Count - $own.Count -eq 4) "nothing else appears ($($r.changes.Count) changes, $($own.Count) by Windows)"
Check (-not ((Read-Snapshot $data | ConvertTo-Json -Depth 20) -match 'hunter2')) 'the password is not stored'

'--- Ranking and HTML reports'
$reports = Join-Path (Get-Location) 'reports'
New-Item $reports -ItemType Directory -Force | Out-Null
$today = Get-Date -Format 'yyyy-MM-dd'
$disabled = $r.changes | Where-Object { $_.change.after.key -eq $service }
Check ($disabled.level -eq 'checkFirst' -and $disabled.reason -eq 'serviceDisabled') 'the disabled service is to check first'
& $Exe report 2 1 --since $today --lang fr --data-dir $data --out "$reports/compare-fr.html"
Check ($LASTEXITCODE -eq 0) 'the HTML report is created'
& $Exe report 2 1 --lang en --anonymous --data-dir $data --out "$reports/anonymous-en.html"
$html = Get-Content "$reports/anonymous-en.html" -Raw
Check ($html -match 'PuTTY' -and $html -notmatch [regex]::Escape($env:COMPUTERNAME) -and $html -notmatch "\b$([regex]::Escape($env:USERNAME))\b") 'the anonymous report hides the PC and the user'
& $Exe report 2 1 --data-dir $data --out "$reports/anonymous-en.html" 2>$null
Check ($LASTEXITCODE -eq 1) 'an existing file is not replaced'

'--- Without an earlier snapshot'
$empty = "$data-empty"
$watch = [Diagnostics.Stopwatch]::StartNew()
& $Exe report --data-dir $empty --lang fr --out "$reports/history-fr.html"
Check ($LASTEXITCODE -eq 0) "the first report, from Windows' history, is created ($([math]::Round($watch.Elapsed.TotalSeconds, 1)) s)"
& $Exe history --lang en --show-hidden
$h = (& $Exe history --json | Out-String) | ConvertFrom-Json
Check ($h.fromHistory) 'the report says that it comes from the history'
Check ($h.changes.change | Where-Object { $_.source -eq 'programs' -and $_.name -like 'PuTTY*' }) 'the history shows the installed program'
Check ($h.changes.change | Where-Object { $_.source -eq 'services' -and $_.after.key -eq $service }) 'the history shows the changed service'
Check ($h.missing.Count -gt 0) 'the history says what is missing'

'--- Undo everything: the PC is back to its first state'
Start-Process msiexec -ArgumentList "/x `"$msi`" /qn" -Wait
Remove-ItemProperty $run 'TrialStartupApp'
Set-Service $service -StartupType $mode
schtasks /delete /tn TrialTask /f | Out-Null
Tool snapshot; Tool compare
Check (@((Compared).changes.change | Where-Object kind -eq 'removed').Count -eq 3) 'the three removed items appear'
$r = (& $Exe compare 4 1 --json --data-dir $data | Out-String) | ConvertFrom-Json
Check ($r.changes.Count - (By-Windows $r.changes).Count -eq 0) 'nothing remains of the changes made by this trial'

'--- Daily snapshot'
function Daily-Task { Get-ScheduledTask | Where-Object TaskName -like 'pc-what-changed*' }
Check (-not (Daily-Task)) 'nothing is scheduled until the user asks'
Tool daily on
$task = Daily-Task
Check ($task -and $task.Principal.RunLevel -eq 'Limited') 'turning it on creates one task, without elevated rights'
$count = @(Get-ChildItem $data -Filter 'snapshot-*.json.gz').Count
$task | Start-ScheduledTask
$limit = (Get-Date).AddSeconds(60)
do { Start-Sleep 1 } while ((Get-Date) -lt $limit -and ((Daily-Task).State -eq 'Running' -or @(Get-ChildItem $data -Filter 'snapshot-*.json.gz').Count -eq $count))
Check (@(Get-ChildItem $data -Filter 'snapshot-*.json.gz').Count -eq $count + 1) 'the task takes a snapshot'
$status = & $Exe daily --lang en; $status
Check ($status -match 'Last run on') 'the tool tells when it last ran'
$r = Compared
Check (-not ($r.changes.change | Where-Object name -like 'pc-what-changed*') -and ($r.hidden | Where-Object reason -eq 'ownTask')) 'its own task is not shown as a change'
$copy = Join-Path $env:TEMP 'copy.exe'
Copy-Item $Exe $copy
& $copy daily on --lang en 2>&1 | Out-String
Check ($LASTEXITCODE -eq 1) 'it refuses to schedule a program that sits in a temporary folder'
Tool daily off
Check (-not (Daily-Task)) 'turning it off deletes the task'

'--- Same thing as a standard user'
$user = 'trialuser'
$password = ConvertTo-SecureString ('Aa1!' + [guid]::NewGuid().ToString('N').Substring(0, 12)) -AsPlainText -Force
New-LocalUser $user -Password $password | Out-Null
$share = Join-Path $env:SystemDrive '\trial'
New-Item $share -ItemType Directory -Force | Out-Null
icacls $share /grant "${user}:(OI)(CI)M" | Out-Null
Copy-Item $Exe (Join-Path $share 'tool.exe')
# Otherwise the other account would inherit the temporary folder of the administrator.
New-Item "$share\temp" -ItemType Directory -Force | Out-Null
$ownTemp = @{ TEMP = "$share\temp"; TMP = "$share\temp" }
$credential = [pscredential]::new("$env:COMPUTERNAME\$user", $password)
foreach ($n in 1, 2) {
    $p = Start-Process (Join-Path $share 'tool.exe') -ArgumentList "snapshot --lang en --data-dir $share\data" -Credential $credential -LoadUserProfile -Environment $ownTemp `
        -WorkingDirectory $share -Wait -PassThru -RedirectStandardOutput "$share\out$n.txt" -RedirectStandardError "$share\err$n.txt"
    Get-Content "$share\out$n.txt", "$share\err$n.txt"
    Check ($p.ExitCode -eq 0) "standard user: snapshot $n works"
}
$limited = Read-Snapshot "$share\data"
Check (-not $limited.machine.elevated) 'standard user: really without administrator rights'
foreach ($s in $limited.sources) { Check ($s.status -in 'ok', 'partial') "standard user: source $($s.source) was read ($($s.items.Count) items)" }
$r = (& $Exe compare --json --data-dir "$share\data" | Out-String) | ConvertFrom-Json
$r.changes | ForEach-Object { "NOTE  changed: $($_.change.source) $($_.change.kind) $($_.change.name) $($_.change.fields | ConvertTo-Json -Compress)" }
Check ($r.changes.Count -eq 0) 'standard user: two snapshots in a row show no change'

$p = Start-Process (Join-Path $share 'tool.exe') -ArgumentList "history --lang en" -Credential $credential -LoadUserProfile -Environment $ownTemp `
    -WorkingDirectory $share -Wait -PassThru -RedirectStandardOutput "$share\history.txt" -RedirectStandardError "$share\historyerr.txt"
Get-Content "$share\history.txt", "$share\historyerr.txt"
Check ($p.ExitCode -eq 0) 'standard user: the history works'

foreach ($word in 'on', 'off') {
    $p = Start-Process (Join-Path $share 'tool.exe') -ArgumentList "daily $word --lang en" -Credential $credential -LoadUserProfile -Environment $ownTemp `
        -WorkingDirectory $share -Wait -PassThru -RedirectStandardOutput "$share\daily.txt" -RedirectStandardError "$share\dailyerr.txt"
    Get-Content "$share\daily.txt", "$share\dailyerr.txt"
    Check ($p.ExitCode -eq 0 -and [bool](Daily-Task) -eq ($word -eq 'on')) "standard user: the daily snapshot can be turned $word"
}

if ($failed) { exit 1 }
