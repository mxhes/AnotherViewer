# AnotherViewer

A WPF application for viewing Trade Skill Master auction data.

## Features

- View auction item data from TSM's AppData.lua files; search by name or item ID, sort by any column, export to CSV
- Gold/silver/copper price formatting, item names, quality colours, class filter and vendor price
- **History:** every load is saved, with a price chart per item (optional min / mean / max lines per series, optional *Typical range* band); a background collector keeps recording while the viewer is closed
- **Analysis:** deal %, flip profit, vendor flips, disenchant value, profit/day, trust flags, trend and z-score indicators
- **Ledger:** what you actually sold and bought per item, and your net worth over time, from TSM's own accounting data
- **Watchlist and alerts:** price rules and a deal scan, recorded by the collector and shown as in-app alerts and Windows toasts
- **Crafting and Farming:** recipe profit with craft-or-buy intermediates and a shopping list; value per day of gathered materials
- **Updates:** signed releases, installed from inside the viewer

## Project Structure

```
AnotherViewer.sln
├── AnotherViewer.Core/       everything that is not WPF (net11.0, builds on any OS):
│   ├── *.cs                  parsing (AppDataParser, Base36), ItemTableBuilder, HistoryStore (SQLite),
│   │                         SnapshotCollector, PathLocator, SettingsManager, FileLogger, item-name providers
│   ├── ViewModels/           one view model per tab (MainViewModel owns the others), command palette, saved views
│   ├── Analysis/ Alerts/ Crafting/ Farming/ Disenchant/ Ledger/   the numbers behind each tab
│   ├── Training/             features, backtest and the tree model the viewer reads (model.json)
│   └── Updates/              update check, download, signature check, installer
├── AnotherViewer.App/        WPF UI (MainWindow, dialogs, Themes/, converters, chart builders)
├── AnotherViewer.Collector/  headless background collector with a tray icon (snapshots, thinning, alerts, ledger import)
├── AnotherViewer.Research/   console tool: info, export, backtest, train, score, keygen
├── AnotherViewer.Tests/      xUnit tests (incl. a real-file smoke test that skips without a WoW install)
├── scripts/                  Install-App.ps1, Install-Collector.ps1 (from source), Update-Install.ps1 (used by updates)
└── docs/                     design system, feature specs and plans (docs/superpowers), early plans
```

## Requirements

- .NET 11 SDK (the projects target `net11.0` / `net11.0-windows`)
- Windows for the viewer and the collector (WPF, toasts, tray icon). Core, Research and the tests also build on Linux
  or macOS, where the tests that start `cmd.exe` or `powershell.exe` or use Windows paths fail.

## Build and test

```powershell
dotnet build AnotherViewer.sln
dotnet test AnotherViewer.Tests
```

CI (`.github/workflows/test.yml`) runs both on Windows for every pull request and push to `main`.

## Install for friends

1. Download the release zip from the GitHub releases page and extract it (right-click, *Extract all*); keep the `app` and `collector` folders together.
2. Double-click `app\AnotherViewer.App.exe`. Windows SmartScreen may say it protected your PC because the files are not signed: click *More info*, then *Run anyway*.
3. Press **Install**. The viewer copies itself to `%USERPROFILE%\AnotherViewer`, adds a Start Menu and a Desktop shortcut and starts the background collector at every logon (untick what you do not want), then starts the installed copy. No administrator rights are needed. Windows' "downloaded from the internet" mark is removed from the copied files, only after you pressed Install, so the installed viewer starts without another SmartScreen prompt.
4. Later releases update the installed viewer from inside (see *Updates*). Unzipping a newer release and starting it offers to update the installed copy; *Don't ask again* is remembered per folder and version.

To remove it: **Help > Uninstall…** removes the install folder, the shortcuts and the collector task. Settings, history and logs in `%APPDATA%\TsmViewer` stay unless you tick the box to delete them too.

## Usage

The app auto-detects `AppData.lua` under `C:\Program Files (x86)\World of Warcraft\*\Interface\AddOns\TradeSkillMaster_AppHelper\`
(you pick one if several exist), or use File > Open / Settings. Pick a realm, search by name or item ID,
sort by any column, export the current view to CSV (raw copper plus gold-decimal columns).
The file is watched and reloaded automatically; every load saves a snapshot to `%APPDATA%\TsmViewer\history.db`
so the History tab's price chart builds up over time. Logs: `%APPDATA%\TsmViewer\logs\`.
The app only ever reads the WoW folder.

## Background collection

History only builds while something records snapshots. `AnotherViewer.Collector` does this without the viewer:
`powershell -File scripts\Install-Collector.ps1` publishes it and starts it at every logon (`-Remove` uninstalls it).
The collector shows a tray icon (hover: last snapshot time). Double-click opens the viewer; the right-click menu has the status line, **Open viewer**, **Check now**, **Windows notifications** (the same switch as in the viewer's settings), **Pause collecting** (no snapshots, thinning or alerts until unticked or the collector restarts; not saved), **Open logs folder** and **Exit** (stops the collector until the next logon). `--no-tray` runs it without an icon; `--once` and `--test-toast` never show one. Re-run `scripts\Install-Collector.ps1` after updating to deploy it.
It logs to `%APPDATA%\TsmViewer\logs\collector-*.log`; log files not written to for 30 days are deleted. It re-reads `settings.json` before every collection, so choosing another `AppData.lua`, new item names or new retention settings in the viewer takes effect without restarting it, and if no `AppData.lua` exists yet at logon it keeps looking instead of exiting.

History is thinned automatically (once a day, by the collector): the last 7 days stay at full resolution, up to 90 days keep one point per day, and older data keeps one point per week. Change the day counts with `HistoryFullResolutionDays` / `HistoryDailyDays` in `%APPDATA%\TsmViewer\settings.json`.

## Starting the app without Visual Studio (for developers)

These scripts build from source; friends use the release zip (see *Install for friends*).

```powershell
.\scripts\Install-App.ps1 -Desktop   # publishes to %USERPROFILE%\AnotherViewer\app and adds shortcuts
```

Then start **AnotherViewer** from the Start Menu (or Desktop). Re-run the script after updating the code; `-Remove` uninstalls (settings and history are kept).

## Updates

The viewer looks for a newer release on GitHub 10 seconds after it starts and then once a day (**Help > Check for updates** does it on demand). It sends one plain request to `api.github.com` with a generic user agent; nothing about you is sent. When a newer release exists, a banner appears next to the data-age badge ("Version 1.2.0 is available - Update now"). Pressing it downloads the release, checks its SHA-256 and its signature, closes the viewer, replaces the viewer and (if you installed it) the collector, and starts both again. Your settings, history and logs in `%APPDATA%\TsmViewer` are never touched, and a failed swap puts the old version back (see `%APPDATA%\TsmViewer\logs\update-*.log`).

Two settings (Settings dialog): **Check for updates** (on by default) and **Install updates automatically** (off by default), which downloads in the background and installs when you next close the viewer, so it never interrupts you.

Updates only replace a real install (the viewer running from the `app` folder of `%USERPROFILE%\AnotherViewer`, as `Install-App.ps1` and the installer lay it out). An unzipped release is not an install: it offers to install itself instead. A viewer started from Visual Studio or `bin\Debug` shows the banner but opens the release page instead. A viewer installed from source reports version `0.0.0-dev`, so it is always offered the newest release.

**Signatures.** Every release carries `AnotherViewer-vX.Y.Z-win-x64.zip.sig`, an ECDSA P-256 signature of the zip made by the release workflow with a private key kept as a GitHub secret. The viewer has the matching public key(s) built in (`UpdateSignature.TrustedKeys`) and installs an update only when the signature verifies; there is no setting to skip the check. If the signature is missing or wrong, the viewer shows "This update is not signed by the AnotherViewer maintainer and was not installed." and logs the details; nothing is staged or swapped. The same applies to automatic installs on close.

Limits: the exe files themselves are not Authenticode-signed (Windows may warn on a manual first download), and the signature does not help if someone takes over the GitHub account and changes the workflow.

**Releasing (maintainer):** `git tag v1.1.0 && git push origin v1.1.0`. The `release` workflow runs the tests, publishes the viewer and collector self-contained for win-x64, and attaches `AnotherViewer-v1.1.0-win-x64.zip` and its `.sha256` to a GitHub Release. Prereleases and drafts are ignored by the viewer. A manual run of the workflow (Actions tab) builds the zip without publishing it, and signs it when the secret exists.

*One-time key setup:* run `dotnet run --project AnotherViewer.Research -- keygen --out $env:USERPROFILE\anotherviewer-signing.pem` (it refuses to overwrite a file and prints only the public key), then `Get-Content -Raw $env:USERPROFILE\anotherviewer-signing.pem | gh secret set RELEASE_SIGNING_KEY`, then delete the file (or keep it only in a password manager). The printed public key goes into `UpdateSignature.TrustedKeys` (done for the current key). A tagged release fails before publishing when the secret is missing.

*Key rotation:* make a new key the same way and add its public key to `TrustedKeys` next to the old one in a release signed with the old key; once that release is out, replace the secret with the new key. Viewers accept a signature from any listed key.
## Data health and backup

**File > Data health** (also Ctrl+K) shows how much history is stored: snapshots, the longest gap between two, snapshots per day for the last two weeks, stored values, database size and its growth per day, and whether thinning is on. Gaps appear when the PC is off or TSM did not scan. **Back up database...** copies `history.db` (history, watchlist and alerts) to a file you choose; it is safe while the collector runs. Reading the statistics takes a few seconds on a large database.

**Export:** File > Export Farming CSV and Export Crafting CSV work like the Analysis export: the highlighted rows if two or more are selected, otherwise everything shown.

**Your history with an item:** when the Ledger has records for it, an item's Overview tab also lists your last sale and last purchase (price each, quantity, date) and your totals. Sales between your own characters are left out, as in the Ledger tab.

## Research tools (training data and backtest)

`AnotherViewer.Research` is a console tool that works on a copy of the history for model experiments. It never needs the WoW folder.

```powershell
dotnet run --project AnotherViewer.Research -- info                          # scopes and fields in history.db
dotnet run --project AnotherViewer.Research -- export --horizon 24 --out training.csv
dotnet run --project AnotherViewer.Research -- backtest --horizon 24 --top 20
```

The `train` and `score` commands are described below.

Options: `--db file` (default: your history.db), `--realm` / `--region` scope (auto-detected when there is only one), `--horizon` hours (default 24), `--step` hours between snapshots used (default 1), `--top`, `--test-fraction`, `--min-sold`.

**Rows:** one per item and snapshot. The features use only data from that snapshot and earlier (deal % against each reference price, region sales, trailing returns, z-scores, volatility, hour and weekday). The label `net_return` is `min buyout one horizon later x 0.95 / min buyout now - 1`; rows without a snapshot near the horizon have an empty label.

**Backtest:** the newest snapshots are held out (with a gap of one horizon so no training label contains test prices). At each test snapshot a strategy "buys" its top N candidates among items that sell at least `--min-sold` a day, have at least 3 auctions and cost at least 0.5g, and is scored on the realized return (capped at +200%). It is compared with the average candidate and with simple rules (deal %, flip profit/day, mean reversion, random). A trained model has to beat these to be worth anything.

**LightGBM:** `backtest` also trains a LightGBM regression (Microsoft.ML, CPU, a few seconds) on the earlier snapshots and ranks the test candidates by its predicted return. It only trains on rows that pass the same filters as the backtest, uses the capped return as target, holds out the newest training snapshots for early stopping, and prints which features it relied on. It scores nothing until it has about 500 eligible training rows. Turn it off with `--lightgbm false`. It lives in the research tool only; nothing in the viewer or collector uses it yet.

**Using the model in the viewer:** `train` fits the LightGBM model on every row with a known outcome and writes `%APPDATA%\TsmViewer\model.json` (a small JSON file; the viewer needs no machine-learning library to read it):

```powershell
dotnet run --project AnotherViewer.Research -- train --horizon 24
dotnet run --project AnotherViewer.Research -- score --top 15      # what the viewer will show, as a list
```

When that file exists, the Analysis tab gets a **Model %** column: the predicted return after the model's horizon (after the 5% cut), computed for the newest snapshot. It is sorted and hidden like any other column, and the line under the table says when the model was trained. Items the model was not trained on (thin or very cheap markets) get no score. Retrain now and then (the viewer notices a new or deleted file within a minute); a model trained on less than two weeks of history is a guess. Delete the file to switch the column off.

**Chart range and forecast:** in an item's details, **Typical range** shades, per line, the rolling median ± 1 standard deviation (24 hours back for the 24 h and 7 d ranges, 7 days back for the longer ones; no band where fewer than 4 points fall in the window). With a model, an item opened from a row that has a Model % also gets a dashed line from its newest minimum buyout to the predicted price after the horizon, labelled e.g. `Model: 1g 20s 0c in 24h (+14%, a guess)`. The price is the newest minimum buyout × (1 + Model %) ÷ 0.95, so it is what the model expects the item to sell for, not a promise. It is hidden when the item has no score, when *Index to 100* is on, or when the newest point is older than the horizon.

**Limits to keep in mind:** the label assumes you could buy at the snapshot's minimum buyout, but cheap listings are often sniped within minutes of a scan, so deal-based strategies look better than they would be in practice. Items with no listing at the horizon are left out, and a few days of hourly data say very little: wait for weeks of history (see *Keep full history*).

## Left panel

The views (Items, Analysis, Crafting, Farming, Watchlist, Ledger, Alerts, Details) are listed in the left panel; **Ctrl+1** to **Ctrl+8** open them, and the viewer opens on the one you used last. The realm picker above the list applies to every view. The search box (**Ctrl+F**) searches the view that is open and each view keeps its own text; Watchlist, Alerts and Details have nothing to search. Small badges show the number of watched items, unread alerts and the item shown in Details. **Ctrl+B** (or the button at the top) folds the panel to icons; it stays folded the next time you start. **Ctrl+K** opens the command palette: type part of a view, action or item name (or an item ID), pick with the arrow keys and press Enter; Esc closes it. In the Items, Analysis, Farming, Ledger and Alerts grids, **Enter** or a double-click on a row opens it in Details. **F5** reloads the data file and **Ctrl+E** exports the Items grid to CSV.

## Analysis tab

Shows, for the selected realm: **Deal %** (how far the minimum buyout is below market value), **Flip Profit** (market value after the 5% auction house cut minus the minimum buyout), margin, gap to the region value, region sold/day and sale rate. Once the collector has gathered at least 6 snapshots of an item it also shows 24h/7d change, volatility, a z-score against the 7-day average and the trend per day. Filters hide illiquid, very cheap and unprofitable items. Everything is an indicator computed from past data, not a prediction. **Deposit** is the listing deposit for one unit (an assumed 20% of the vendor price: the rates are fan-measured, not published by Blizzard, and which listing length takes which rate is unconfirmed) and **Profit After Deposit** is Flip Profit minus the deposit you would expect to lose on unsold stock (deposit x chance of not selling, using the region sale rate; the whole deposit when that is unknown). The deposit comes back when an item sells, so it only costs you on stock that does not. Items without a vendor price have no deposit. `backtest` shows the same adjustment as an *after dep.* column. Double-click a row to open the item's details and price history.

## Item data (quality, class, vendor price)

In Settings, **Download...** fetches the item names and, from the same wago.tools source, quality, class and vendor price for your game build (`item_names.csv` and `item_meta.csv` in `%APPDATA%\TsmViewer`). It only runs when you click it and sends nothing but the build number. Items the downloaded tables lack (the client is sent some separately) get their quality and vendor price from the WoW client cache when *Use WoW client cache* is on; they have no class, so the class filter skips them. With the data loaded, item names are coloured by quality, the Items and Analysis tabs get a class filter and the item details show the vendor price.

## Analysis: vendor flips

**Vendor Price** is what a vendor pays for the item and **Vendor Profit** is that price minus the minimum buyout, shown only when positive: buying that listing and selling it to a vendor is a sure profit (no auction house cut, no limit). Both need the item data (Settings > Download...); an item without a vendor price or without auctions has no Vendor Profit. **Only vendor flips** keeps just the items with a Vendor Profit, and the built-in **Vendor flips** view shows them best first, thin markets included. Only the cheapest listing is known to be below the vendor price; the viewer sees the number of auctions, not their prices.

## Analysis: disenchant value

**DE Value** is what disenchanting an armour or weapon piece (green and better) is expected to yield: for each material, the expected amount times its price on the realm (market value, else minimum buyout), summed. **DE Profit** is that value after the 5% auction house cut minus the item's minimum buyout, shown only when positive. **Only disenchant flips** keeps just those items and the built-in **Disenchant flips** view shows them best first; an item's details list the materials. A value stays blank when the item can't be disenchanted, has no known item level, or any of its materials has no price on the realm, so a missing price never counts as zero.

The expected amounts come from TradeSkillMaster's own disenchant tables, which the viewer reads at run time from your TSM install (`Interface\AddOns\TradeSkillMaster\LibTSMData`, read-only; nothing is copied or shipped with the viewer). Item levels come from the item data: if your item data was downloaded before this feature, download it again in Settings. The view's status line tells you when TSM's data or the item levels are missing.

## Analysis: profit/day and flags

**Profit/day** is flip profit x region sales per day (an upper bound: it uses region volume). **Flags** warn when numbers may mislead: *ThinMarket* (fewer than 3 auctions or under 1 sale per day), *Spike* / *Dip* (price far above / below its 7-day average), *InflatedValue* (market value over 1.5x the 7-day median buyout) and *RegionFallback* (market value missing, region value used). "Hide flagged" (on by default) hides thin, spiking and inflated items.

## Watchlist and alerts

Add items from the right-click menu on the Items, Analysis or Farming grid, or the **Add to watchlist** button in an item's details, then set a price below and/or above (in gold) on the **Watchlist** tab. Optionally enable the **scan rule** to be told about any item whose deal % and region sales per day pass your minimums. It skips the same items the Analysis tab's *Hide flagged* hides (thin markets, spikes and inflated market values, judged on the last 7 days of history).

The collector checks the rules after every snapshot. While it is not running, the viewer checks them itself for the data it loads (each snapshot once), so alerts still arrive while the viewer is open; for alerts while it is closed the collector must be running (see *Background collection*; re-run `scripts\Install-Collector.ps1` after updating to deploy the new version). An alert fires once when a condition becomes true and again only after it has gone back to false. Alerts appear in the **Alerts** tab with an unread banner, and - unless you turn off *Windows notifications for alerts* in Settings - as Windows toasts (at most 5 at a time plus a summary). `AnotherViewer.Collector.exe --test-toast` shows a test toast. Read alerts are removed after 30 days, unread ones after 180.

**Vendor flip alerts:** tick **Alert on vendor flips** on the Watchlist tab and set the smallest profit per item (in gold, default 0.1). It alerts when an item's minimum buyout is at least that far below the price a vendor pays (the vendor takes no cut), and again only after the item has stopped being a flip. It needs the item data (Settings > Download...; the background collector reads the same `item_meta.csv`); items without a vendor price or without auctions are never flips. Only the cheapest listing is known to be below the vendor price: the viewer sees the number of auctions, not their prices, so a profit per item says nothing about how many can be bought.

**Model alerts:** with a trained `model.json` (see *Research tools*), tick **Alert on model picks** on the Watchlist tab and set the minimum predicted return. After each snapshot the collector scores every item and raises an alert for items whose predicted return reaches the minimum. To keep the list readable it adds at most the set number of new alerts per update, best predictions first (the rest wait their turn), and an item alerts again only after it has dropped below the minimum. The collector reads the model file at every snapshot, so retraining takes effect at the next update; with the rule on but no usable model it logs a warning and raises nothing. The prediction is a guess: judge the model with the backtest before relying on its alerts.

## Farming tab

The **Farming** tab lists only items that are gathered or dropped: herbs, ore and stone, leather, meat, cloth, elemental materials and fishing catches (fish, shellfish, crates, chests; these are listed by item id because the game files them under several item classes). It has the same price and history numbers as the Analysis tab (minimum buyout, market value, difference to the region, auctions, region sales per day, sale rate, 24h and 7d change, volatility, z-score, trend, 7-day sparkline, flags) plus **Value/day**: market value after the 5% cut times region sales per day, a measure of how much money is in the item. Filter by category, minimum sales per day and minimum market value; right-click for the watchlist and Wowhead entries. The categories come from the item data (download it in Settings). Items that a known recipe makes (bars, bolts) are left out when the recipe data is downloaded. **Drop chances are not included yet**: neither TSM nor the game tables have them, and classic loot data does not match the Forever game. The *Usual source* column is the typical source of the category (mining, herbalism, skinning, fishing, drops), not a per-item fact.

## Crafting tab

The **Crafting** tab ranks recipes by profit for the selected realm: what the materials cost at the auction house, what the product sells for, the profit after the 5% cut, the margin, and profit per day (an upper bound: profit per item x the product's region sales per day). Select a row to see each material with its count, unit price and line total. The search box finds a recipe by recipe, product or material name, or by item id.

The recipes come from wago.tools for your game build: open **Settings** and use **Download...** under *Crafting Recipes File Path* (it asks first, shows what is fetched and where it is saved, and only sends your build number). The result is a small `recipes.csv` in `%APPDATA%\TsmViewer`. Until you download it, the tab says so.

*Materials at* chooses whether materials are priced at the minimum buyout (default, what you would pay now) or the market value. The product is valued at its market value, falling back to the region value. A recipe with a material that has no auction house price is **incomplete**: it is hidden by default (and its profit is never shown), because a missing price must not look cheap. Items that only vendors sell have no auction price, so such recipes show up as incomplete. Filters work like the Analysis tab (minimum region sales per day, only profitable, hide flagged, profession). Not covered: skill levels, quality tiers and concentration (the game is Classic-era).

**Craft intermediates when cheaper** (on by default): each material is costed at the cheaper of buying it and crafting it from its own materials (recursively, using the cheapest complete recipe; a tie buys). This changes recipe cost, profit and margin. The material list shows `craft 1s 0c (buy 1s 65c)` or `buy ...`; select a crafted material to see what it is made from. Recipes with a cooldown are never crafted as intermediates, and a loop in the recipe data is bought instead. Turn it off to cost every material at its auction price only.

**Only recipes I know** reads TradeSkillMaster's file (`TradeSkillMaster.lua`, read-only) and shows only recipes a character of the selected realm and faction knows; intermediates are then crafted only through known recipes. If the file is not found the grid is empty and the status says so.

**Shopping list**: select a recipe, enter the number of crafts and press *Add to shopping list*. The list (saved in your settings) shows what to **craft first** (intermediates, ingredients before what they make) and what to **buy**: needed, owned (bags, bank and mail of your characters on the selected realm and faction, from TSM's file; auction listings do not count), to buy, unit price and cost, with a total. Owned intermediates are used before crafting more. *Copy as TSM shopping search* puts the materials to buy on the clipboard, each at its unit price as the max price.

## Ledger

The **Ledger** tab shows what actually happened, from the accounting data TSM keeps in its SavedVariables file (`WTF\Account\<account>\SavedVariables\TradeSkillMaster.lua`, found next to the AppData file; choose another one in Settings under *TSM SavedVariables*). The file is only read, never changed.

- **Items:** per item for the selected realm and period (last 7 days, last 30 days, all): units sold and bought, revenue, spend, **net cash**, average sell and buy price, sell-through (units sold at auction out of units sold plus expired and cancelled auctions), last sale and sale sources. Filter by source (auction, vendor, other), character and name. Double-click a row to open the item. Above the grid: revenue, spend, net cash, other gold income and expenses, and repair bills.
- **Prices are already after the auction house cut** (TSM records what you received), so nothing is subtracted again. Trades between your own characters (selling to or buying from your bank character, gold transfers) are left out everywhere, because they are neither income nor spend.
- **Est. craft profit (estimate):** for items that are the product of a recipe (see *Crafting tab*): units sold x (average sell price - the material cost per item at today's minimum buyout, cheapest complete recipe). TSM does not record which craft used which materials, so this is a guess and is blank when there is no recipe or a material has no price.
- **Wealth:** your gold over time (all characters of the realm plus the warbank) and your net worth: gold plus what you carry in bags, bank, mail and auctions, valued at the realm market value, else the region market value, else the vendor price. Items with none of these count as 0 and are listed as unpriced. A table shows where the value sits per character. The 7- and 30-day changes appear once there are points that far back.

The viewer copies the records into `history.db` (the collector does this whenever the TSM file changes, the viewer when it loads data and no collector is running), so the history is kept even after TSM trims its own records, and clearing the price history leaves it alone. Importing the same file again adds nothing. For the collector to import while the viewer is closed, re-run `scripts\Install-Collector.ps1` after updating. TSM only writes its file at logout or `/reload`, so net worth builds up from the first import on, with one point on each day TSM wrote its file.

## Export to TSM

Right-click selected rows in the Items, Analysis, Crafting or Watchlist grid and choose **Copy as TSM group** or **Copy as TSM shopping search**. The text goes to the clipboard and the status bar says what was copied. Without a multi-selection (or when you right-click a row outside it) only the clicked row is used.

- **Group**: paste it in TSM under *Groups > Import*. The items land in the group `AnotherViewer` > `<name>`, where the name is `Items`, `Analysis - <view>`, `Crafting - <first recipe>` (plus `and N more`) or `Watchlist`.
- **Shopping search**: paste it in TSM's *Shopping* search box; only auctions at or below each item's max price are shown. The max price per grid: Items none; Analysis the market value (the region's when the realm has none) times 0.95, the flip break-even; Crafting the unit price each material was costed at (the Crafting grid exports the *materials* of the selected recipes); Watchlist the "Alert below" price.

Pets and anything else TSM cannot import are skipped; if nothing is exportable, nothing is copied. Nothing is written to the WoW folder: the app only reads it.

## Items views

The Items tab has the same **View** dropdown. An Items view stores the search text, the class filter, the sort and which columns are shown (the realm and the selected item are not part of it). **Save as...**, **Reset**, **Delete** and **Columns** work as in the Analysis tab; the only built-in view is *Default* (no search, all classes, unsorted, every column). Your views and the last one used are kept in `%APPDATA%\TsmViewer\settings.json`, separately from the Analysis views. A saved class that the loaded data does not contain falls back to "All classes" and the view then shows "(modified)".

## Analysis views

A **view** is a named setup of the Analysis tab: the filters (min sold/day, min market value, only profitable, only vendor/disenchant flips, hide flagged, class), the sort and which columns are shown. Pick one from the **View** dropdown to apply all of it at once; "(modified)" appears when you have changed something since, and **Reset** puts the view back as saved. **Save as...** stores the current setup under a name (saving over one of your own views asks first), **Delete** removes one of yours (after asking), and **Columns** shows or hides columns (the Name column is always shown). Built-in examples: *Default*, *Quick flips*, *High volume*, *Dips*, *Vendor flips* and *Disenchant flips*; they cannot be changed or deleted. Your views and the last one used are kept in `%APPDATA%\TsmViewer\settings.json`; search text and the realm are not part of a view.

The Analysis grid's **Price 7d** column draws a small line of the item's minimum buyout over the last 7 days (at most 24 points): green when the week ends higher than it began, red when lower. Hover for the first, last, low and high price. It needs history, so it fills in as the collector records snapshots; it can be hidden from the Columns menu like any other column.

## Themes and colours

**Settings > Theme** switches between Light, Dark and Follow Windows (the default); the choice previews straight away and Cancel (or closing the dialog without OK) undoes it, like every other change in the dialog. Prices are drawn as gold, silver and copper in their own colours, item names keep their quality colour (lightened on the dark theme), and gains and losses in the Analysis grid are green and red. The colours live in `AnotherViewer.App/Themes/Light.xaml` and `Dark.xaml`; the control styles in `Controls.xaml` read them, so a new theme is one more dictionary.

## Renaming note

The project used to be called TsmViewer. Settings, history and logs still live in `%APPDATA%\TsmViewer` so nothing has to be moved. Re-run `scripts\Install-App.ps1` and `scripts\Install-Collector.ps1` once: they replace the old install, the old "TsmViewer Collector" scheduled task and the old shortcuts.
