<#
.SYNOPSIS
  Publishes TSM Viewer and adds Start Menu (and optionally Desktop) shortcuts, so Visual Studio is not needed.
.DESCRIPTION
  Publishes TsmViewer.App (Release) to %USERPROFILE%\TsmViewer\app and creates a "TSM Viewer" shortcut.
  Re-run it after pulling new code to update. Use -Remove to delete the app and shortcuts
  (settings and history in %APPDATA%\TsmViewer are kept).
#>
param([switch]$Desktop, [switch]$Remove)

$target = Join-Path $env:USERPROFILE 'TsmViewer\app'
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\TSM Viewer.lnk'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'TSM Viewer.lnk'

Get-Process TsmViewer.App -ErrorAction SilentlyContinue | Stop-Process -Force

if ($Remove) {
    Remove-Item $target, $startMenu, $desktopLnk -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed TSM Viewer. Settings and history in %APPDATA%\TsmViewer are untouched.'
    return
}

$project = Join-Path $PSScriptRoot '..\TsmViewer.App\TsmViewer.App.csproj'
dotnet publish $project -c Release -o $target --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $target 'TsmViewer.App.exe'
$shell = New-Object -ComObject WScript.Shell
foreach ($path in @($startMenu) + $(if ($Desktop) { @($desktopLnk) })) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $target
    $lnk.Description = 'TSM Auction Data Viewer'
    $lnk.Save()
}
Write-Host "Installed to $target. Start it from the Start Menu ('TSM Viewer')."
