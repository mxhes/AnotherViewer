# TSM Auction Data Viewer

A WPF application for viewing Trade Skill Master auction data.

## Features

- View auction item data from TSM's AppData.lua files
- Search and filter items by name
- Detailed item information display
- Gold/silver/copper price formatting
- Responsive UI with data binding

## Project Structure

```
TsmViewer.sln
├── TsmViewer.Core/    parsing (AppDataParser, Base36), ItemTableBuilder, HistoryStore (SQLite),
│                      PathLocator, SettingsManager, item-name providers
├── TsmViewer.Collector/ headless background collector (saves snapshots while the viewer is closed)
├── TsmViewer.App/     WPF UI (MainWindow, SettingsDialog, converters, FileLogger)
└── TsmViewer.Tests/   xUnit tests (incl. a real-file smoke test that skips without a WoW install)
```

## Requirements

- .NET SDK matching the projects' target framework (currently `net11.0`)
- Windows (WPF)

## Usage

The app auto-detects `AppData.lua` under `C:\Program Files (x86)\World of Warcraft\*\Interface\AddOns\TradeSkillMaster_AppHelper\`
(you pick one if several exist), or use File > Open / Settings. Pick a realm, search by name or item ID,
sort by any column, export the current view to CSV (raw copper plus gold-decimal columns).
The file is watched and reloaded automatically; every load saves a snapshot to `%APPDATA%\TsmViewer\history.db`
so the History tab's price chart builds up over time. Logs: `%APPDATA%\TsmViewer\logs\`.
The app only ever reads the WoW folder.

## Background collection

History only builds while something records snapshots. `TsmViewer.Collector` does this without the viewer:
`powershell -File scripts\Install-Collector.ps1` publishes it and starts it at every logon (`-Remove` uninstalls it).
It logs to `%APPDATA%\TsmViewer\logs\collector-*.log`.

History is thinned automatically (once a day, by the collector): the last 7 days stay at full resolution, up to 90 days keep one point per day, and older data keeps one point per week. Change the day counts with `HistoryFullResolutionDays` / `HistoryDailyDays` in `%APPDATA%\TsmViewer\settings.json`.

## Starting the app without Visual Studio

```powershell
.\scripts\Install-App.ps1 -Desktop   # publishes to %USERPROFILE%\TsmViewerpp and adds shortcuts
```

Then start **TSM Viewer** from the Start Menu (or Desktop). Re-run the script after updating the code; `-Remove` uninstalls (settings and history are kept).

## Analysis tab

Shows, for the selected realm: **Deal %** (how far the minimum buyout is below market value), **Flip Profit** (market value after the 5% auction house cut minus the minimum buyout), margin, gap to the region value, region sold/day and sale rate. Once the collector has gathered at least 6 snapshots of an item it also shows 24h/7d change, volatility, a z-score against the 7-day average and the trend per day. Filters hide illiquid, very cheap and unprofitable items. Everything is an indicator computed from past data, not a prediction. Double-click a row to open the item's details and price history.

