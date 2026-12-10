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
