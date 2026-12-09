<#
.SYNOPSIS
  Publishes AnotherViewer and adds Start Menu (and optionally Desktop) shortcuts, so Visual Studio is not needed.
.DESCRIPTION
  Publishes AnotherViewer.App (Release) to %USERPROFILE%\AnotherViewer\app and creates a "AnotherViewer" shortcut.
  Re-run it after pulling new code to update. Use -Remove to delete the app and shortcuts
  (settings and history in %APPDATA%\TsmViewer are kept).
#>
param([switch]$Desktop, [switch]$Remove)

$target = Join-Path $env:USERPROFILE 'AnotherViewer\app'
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AnotherViewer.lnk'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'AnotherViewer.lnk'

# Before the rename the app was installed and started as TsmViewer
$oldTarget = Join-Path $env:USERPROFILE 'TsmViewer\app'
$oldStartMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\TSM Viewer.lnk'
$oldDesktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'TSM Viewer.lnk'

Get-Process AnotherViewer.App, TsmViewer.App -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item $oldTarget, $oldStartMenu, $oldDesktopLnk -Recurse -Force -ErrorAction SilentlyContinue

if ($Remove) {
    Remove-Item $target, $startMenu, $desktopLnk -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed AnotherViewer. Settings and history in %APPDATA%\TsmViewer are untouched.'
    return
}

$project = Join-Path $PSScriptRoot '..\AnotherViewer.App\AnotherViewer.App.csproj'
dotnet publish $project -c Release -o $target --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $target 'AnotherViewer.App.exe'
$shell = New-Object -ComObject WScript.Shell
foreach ($path in @($startMenu) + $(if ($Desktop) { @($desktopLnk) })) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $target
    $lnk.Description = 'AnotherViewer'
    $lnk.Save()
}
Write-Host "Installed to $target. Start it from the Start Menu ('AnotherViewer')."
