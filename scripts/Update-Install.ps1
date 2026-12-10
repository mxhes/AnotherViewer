<#
.SYNOPSIS
  Swaps a downloaded AnotherViewer release into the installed viewer (and collector) folders.
.DESCRIPTION
  Run by the viewer from the unpacked update ("staging") folder after the viewer closed. It waits for the viewer to
  exit, stops the collector, replaces the installed folders with the staged ones, restarts what was running and
  deletes the leftovers. If anything fails the old folders are put back (exit code 1) so the old version keeps working.
  Settings, history and logs in %APPDATA%\TsmViewer are never touched.
.PARAMETER ViewerPid   Process id of the viewer; the swap starts once it has exited (60 s limit).
.PARAMETER AppDir      The installed viewer folder (replaced by StagingDir\app).
.PARAMETER StagingDir  The unpacked release: holds app\ and, optionally, collector\.
.PARAMETER CollectorDir The installed collector folder; replaced only when it exists and the release has one.
.PARAMETER Restart     Start the viewer again after the swap.
.PARAMETER LogPath     Where to write the log (default: %APPDATA%\TsmViewer\logs\update-<date>.log).
.PARAMETER SkipTask    Do not touch the collector's scheduled task or process (used by the tests).
#>
param(
    [Parameter(Mandatory = $true)][int]$ViewerPid,
    [Parameter(Mandatory = $true)][string]$AppDir,
    [Parameter(Mandatory = $true)][string]$StagingDir,
    [string]$CollectorDir,
    [switch]$Restart,
    [string]$LogPath,
    [switch]$SkipTask
)

$ErrorActionPreference = 'Stop'
$taskName = 'AnotherViewer Collector'

if (-not $LogPath) {
    $LogPath = Join-Path $env:APPDATA ('TsmViewer\logs\update-{0}.log' -f (Get-Date -Format 'yyyyMMdd'))
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $LogPath) | Out-Null

function Write-Log([string]$message) {
    Add-Content -Path $LogPath -Value ('{0} {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'), $message)
}

function Remove-Folder([string]$path) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Log "Update started: app '$AppDir', collector '$CollectorDir', staging '$StagingDir'"

# 1. wait for the viewer to close
$viewer = Get-Process -Id $ViewerPid -ErrorAction SilentlyContinue
if ($viewer) {
    Write-Log "Waiting for the viewer (pid $ViewerPid) to exit"
    if (-not $viewer.WaitForExit(60000)) {
        Write-Log 'The viewer did not exit within 60 s; nothing was changed'
        exit 1
    }
}

# 2. stop the collector, remembering whether it ran
$collectorWasRunning = $false
if (-not $SkipTask) {
    $collectorWasRunning = [bool](Get-Process -Name 'AnotherViewer.Collector' -ErrorAction SilentlyContinue)
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Get-Process -Name 'AnotherViewer.Collector' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Write-Log "Collector running before the update: $collectorWasRunning"
}

# 3. swap the folders (each installed folder is renamed to <name>.old first)
$jobs = @(@{ Name = 'app'; Target = $AppDir; Source = (Join-Path $StagingDir 'app') })
if ($CollectorDir -and (Test-Path -LiteralPath $CollectorDir) -and (Test-Path -LiteralPath (Join-Path $StagingDir 'collector'))) {
    $jobs += @{ Name = 'collector'; Target = $CollectorDir; Source = (Join-Path $StagingDir 'collector') }
}
$started = @()
try {
    foreach ($job in $jobs) {
        $old = $job.Target + '.old'
        Remove-Folder $old
        Write-Log "Replacing $($job.Name): $($job.Target)"
        Move-Item -LiteralPath $job.Target -Destination $old
        $started += $job
        New-Item -ItemType Directory -Path $job.Target | Out-Null
        Copy-Item -Path (Join-Path $job.Source '*') -Destination $job.Target -Recurse -Force
    }
}
catch {
    Write-Log "Update failed: $($_.Exception.Message); rolled back"
    foreach ($job in $started) {
        Remove-Folder $job.Target
        $old = $job.Target + '.old'
        if (Test-Path -LiteralPath $old) { Move-Item -LiteralPath $old -Destination $job.Target }
    }
    if ($collectorWasRunning) { Start-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue }
    exit 1
}

# 4. restart what was running, then clean up
if ($collectorWasRunning) {
    Start-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Write-Log 'Collector restarted'
}
if ($Restart) {
    Start-Process -FilePath (Join-Path $AppDir 'AnotherViewer.App.exe') -WorkingDirectory $AppDir
    Write-Log 'Viewer restarted'
}
foreach ($job in $jobs) { Remove-Folder ($job.Target + '.old') }
Remove-Folder $StagingDir
Write-Log 'Update finished: updated'
exit 0
