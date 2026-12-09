<#
.SYNOPSIS
  Publishes the TSM history collector and registers a per-user logon task for it.
.DESCRIPTION
  - Publishes AnotherViewer.Collector (Release) to %USERPROFILE%\AnotherViewer\collector
  - Registers the scheduled task "AnotherViewer Collector" that starts at your logon, runs hidden,
    and restarts if it stops. No admin rights needed; read-only on the WoW folder.
  Use -Remove to unregister the task (collected history is kept).
#>
param([switch]$Remove)

$taskName = 'AnotherViewer Collector'
# Not under AppData: on some Windows setups Task Scheduler cannot launch executables from there (0x80070002)
$target = Join-Path $env:USERPROFILE 'AnotherViewer\collector'
$legacy = Join-Path $env:LOCALAPPDATA 'TsmViewer\collector'
# Before the rename the task, process and install folder were called TsmViewer
$oldTask = 'TsmViewer Collector'
$oldTarget = Join-Path $env:USERPROFILE 'TsmViewer\collector'

if ($Remove) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $oldTask -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed task '$taskName'. History in %APPDATA%\TsmViewer\history.db is untouched."
    return
}

$project = Join-Path $PSScriptRoot '..\AnotherViewer.Collector\AnotherViewer.Collector.csproj'
Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
Get-Process AnotherViewer.Collector -ErrorAction SilentlyContinue | Stop-Process -Force

Stop-ScheduledTask -TaskName $oldTask -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $oldTask -Confirm:$false -ErrorAction SilentlyContinue
Get-Process TsmViewer.Collector -ErrorAction SilentlyContinue | Stop-Process -Force
foreach ($old in @($legacy, $oldTarget)) {
    if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
}
dotnet publish $project -c Release -o $target --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $target 'AnotherViewer.Collector.exe'
$user = "$env:USERDOMAIN\$env:USERNAME"
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $target
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 5) `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
    -Description 'Saves TSM price snapshots to the AnotherViewer history database.' -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host "Installed and started '$taskName'. Logs: $env:APPDATA\TsmViewer\logs\collector-*.log"
