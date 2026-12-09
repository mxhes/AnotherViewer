<#
.SYNOPSIS
  Publishes the TSM history collector and registers a per-user logon task for it.
.DESCRIPTION
  - Publishes TsmViewer.Collector (Release) to %USERPROFILE%\TsmViewer\collector
  - Registers the scheduled task "TsmViewer Collector" that starts at your logon, runs hidden,
    and restarts if it stops. No admin rights needed; read-only on the WoW folder.
  Use -Remove to unregister the task (collected history is kept).
#>
param([switch]$Remove)

$taskName = 'TsmViewer Collector'
# Not under AppData: on some Windows setups Task Scheduler cannot launch executables from there (0x80070002)
$target = Join-Path $env:USERPROFILE 'TsmViewer\collector'
$legacy = Join-Path $env:LOCALAPPDATA 'TsmViewer\collector'

if ($Remove) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed task '$taskName'. History in %APPDATA%\TsmViewer\history.db is untouched."
    return
}

$project = Join-Path $PSScriptRoot '..\TsmViewer.Collector\TsmViewer.Collector.csproj'
Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
Get-Process TsmViewer.Collector -ErrorAction SilentlyContinue | Stop-Process -Force

if (Test-Path $legacy) { Remove-Item $legacy -Recurse -Force -ErrorAction SilentlyContinue }
dotnet publish $project -c Release -o $target --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $target 'TsmViewer.Collector.exe'
$user = "$env:USERDOMAIN\$env:USERNAME"
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $target
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 5) `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
    -Description 'Saves TSM price snapshots to the TsmViewer history database.' -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host "Installed and started '$taskName'. Logs: $env:APPDATA\TsmViewer\logs\collector-*.log"
