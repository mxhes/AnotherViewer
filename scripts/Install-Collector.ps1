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
# Stop-Process returns before the process is gone; its files stay locked until it is
$running = @(Get-Process AnotherViewer.Collector -ErrorAction SilentlyContinue)
$running | Stop-Process -Force -ErrorAction SilentlyContinue
$running | ForEach-Object { $null = $_.WaitForExit(10000) }

Stop-ScheduledTask -TaskName $oldTask -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $oldTask -Confirm:$false -ErrorAction SilentlyContinue
Get-Process TsmViewer.Collector -ErrorAction SilentlyContinue | Stop-Process -Force
foreach ($old in @($legacy, $oldTarget)) {
    if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
}
# Publish next to the install and swap it in: publishing over the old folder would leave stale files behind (for example
# the self-contained host files of a release install, which make Windows look for .NET inside the folder and fail), and a
# failed publish must not destroy the working install.
$staging = "$target.publish"
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $project -c Release -o $staging --nologo
if ($LASTEXITCODE -ne 0) { Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue; throw 'dotnet publish failed' }
Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
if (Test-Path $target) { throw "Could not clear $target (is something still running from it?)" }
Move-Item $staging $target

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
