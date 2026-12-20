# AnotherViewer: Implementation Plan v2

> **Historical (2026-12-06).** The original implementation plan, kept for its reasoning about the data file. For
> the current state see `README.md` and `BACKLOG.md`; feature designs since then are in `docs/superpowers/`.

Replaces `TSM_Auction_Data_Viewer_Plan.md`. That plan assumed a SQLite file `TSM.db` with per-auction rows. **No such file exists.** This plan is based on the real file, inspected on 2026-12-06.

## 1. Goal

A small Windows desktop app (WPF, C#) that reads the TSM desktop app's price export, shows it in a searchable and sortable table, exports it to CSV, and builds its own price history over time by saving a snapshot every time the data changes.

## 2. The data source (verified against the real file)

**File:** `C:\Program Files (x86)\World of Warcraft\_forever_\Interface\AddOns\TradeSkillMaster_AppHelper\AppData.lua`

- About 640 KB, 8 lines. The TSM desktop app rewrites it; WoW only reads it. **This app must never write to the WoW folder.**
- Other installs may use `_retail_`, `_classic_`, `_classic_era_` or `_forever_`. Do not hard-code the folder.
- There is **no** `TSM.db`, no SQLite, and no per-auction data. There is no seller, no time listed and no per-listing quantity.

### 2.1 Line format

Each line is one call:

```
select(2, ...).LoadData("<TAG>","<SCOPE>",[[return {downloadTime=<unix>,fields={"f1","f2",...},data={{...},{...}}}]]) --<TAG,SCOPE,<unix>[,<extra>]>
```

Exception: the `APP_INFO` line has a different body (`version`, `lastSync`, `message`, `news`). Parse only `lastSync` and `version` from it.

### 2.2 Datasets present

| Tag | Scope in this file | Fields after item key | Rows |
|---|---|---|---|
| `AUCTIONDB_NON_COMMODITY_DATA` | `Normal-Horde` | `minBuyout`, `numAuctions`, `marketValueRecent` | 7324 |
| `AUCTIONDB_NON_COMMODITY_SCAN_STAT` | `Normal-Horde` | `marketValue` | 7706 |
| `AUCTIONDB_NON_COMMODITY_HISTORICAL` | `Normal-Horde` | `historical` | 7748 |
| `AUCTIONDB_REGION_STAT` | `Forever-EU` | `regionMarketValue` | 7910 |
| `AUCTIONDB_REGION_HISTORICAL` | `Forever-EU` | `regionHistorical` | 7952 |
| `AUCTIONDB_REGION_SALE` | `Forever-EU` | `regionSale`, `regionSoldPerDay`, `regionSalePercent` | 7910 |
| `AUCTIONDB_COMMODITY_HISTORICAL` | `Forever-EU` | `historical` | 0 (`data={}`) |

Scopes are free-form strings from the file. Never hard-code them. The `fields` list in each line is authoritative: read it, do not assume column order.

### 2.3 Value encoding

- **Item key** (first column): either a plain decimal item ID (`25`, `15510`) or a **quoted string** such as `"i:285282::i1"` (an item variant). A few rows per dataset use the quoted form. Store the key as a string. Also store a nullable `ItemId` (int) when the key is a plain integer.
- **All other columns:** base-36 strings using digits `0-9` and uppercase `A-Z`. They are integers. Prices are in **copper** (100 copper = 1 silver, 100 silver = 1 gold).
- Values reach about 2.2e11, so use `long`. `int` will overflow.
- Known-good decodes (use as unit tests):
  - `55K` -> 6680
  - `6FU` -> 8346
  - row `15510,D4,26,HN` in `AUCTIONDB_NON_COMMODITY_DATA` -> ItemId 15510, minBuyout 472, numAuctions 78, marketValueRecent 635
- **Unverified:** `regionSoldPerDay` and `regionSalePercent` are probably scaled (for example by 1000). Store the raw integer. Show the raw value in v1 and add a code comment `TODO verify scaling against the in-game TSM tooltip`. Do not invent a scale.

### 2.4 Parsing rules

- **Do not execute the Lua and do not add a Lua interpreter.** Use a regex or a small tokenizer.
- Rows are `{...}` groups inside `data={...}`. Split each row on commas, but respect quoted strings.
- Read the file with `FileShare.ReadWrite` (the TSM app may be writing it). On `IOException`, retry 3 times with a 500 ms delay, then show a non-blocking error.
- Malformed rows are skipped and counted. Show the count in the status bar. Never crash on bad input.

## 3. Stack

- .NET 11 (`net11.0`; .NET 8 is out of support and is deliberately not used), WPF, MVVM using `CommunityToolkit.Mvvm`
- `System.Data.SQLite` for the app's **own** history database (not TSM's). `Microsoft.Data.Sqlite` caused problems in Visual Studio and is deliberately not used
- `OxyPlot.Wpf` for charts
- `CsvHelper` for CSV export
- `xUnit` for tests
- Logging: `Microsoft.Extensions.Logging` writing to a plain file in `%APPDATA%\TsmViewer\logs\`. Serilog is not needed.

Do not use: MEF or plugins, ML.NET, Excel Interop, encryption, ClickOnce or MSI, MAUI or Electron.

## 4. Solution layout

```
AnotherViewer.sln
  AnotherViewer.Core/          (class library, no UI references)
    AppDataParser.cs       parse file -> List<Dataset>
    Base36.cs
    Models/Dataset.cs, ItemRow.cs
    ItemTableBuilder.cs    merge datasets into rows per scope
    HistoryStore.cs        SQLite snapshots
    IItemNameProvider.cs, CsvItemNameProvider.cs
    PathLocator.cs         find AppData.lua
  AnotherViewer.App/           (WPF)
  AnotherViewer.Tests/
```

## 5. Data model

```csharp
record Dataset(string Tag, string Scope, long DownloadTime,
               string[] Fields, List<DatasetRow> Rows);
record DatasetRow(string ItemKey, long[] Values);   // Values aligned to Fields
```

`ItemTableBuilder` merges all datasets that share a scope into one row per item key (outer join). The row has nullable `long?` properties:

`MinBuyout, NumAuctions, MarketValueRecent, MarketValue, Historical`

Region-scoped datasets are merged separately and joined onto the same item key:

`RegionMarketValue, RegionHistorical, RegionSale, RegionSoldPerDay, RegionSalePercent`

Datasets whose tag starts with `AUCTIONDB_REGION_` are region-scoped. All others are realm-scoped. The UI has a **Realm** dropdown that lists the realm scopes found. Region data attaches to the selected realm.

`Historical` comes from `AUCTIONDB_NON_COMMODITY_HISTORICAL` and `AUCTIONDB_COMMODITY_HISTORICAL`. If both exist for a scope, prefer the one that has a value for the item.

## 6. History store (the replacement for "TSM.db")

File: `%APPDATA%\TsmViewer\history.db` (SQLite).

```sql
CREATE TABLE IF NOT EXISTS points (
  scope         TEXT    NOT NULL,
  item_key      TEXT    NOT NULL,
  field         TEXT    NOT NULL,
  download_time INTEGER NOT NULL,   -- unix seconds, from the file
  value         INTEGER NOT NULL,
  PRIMARY KEY (scope, item_key, field, download_time)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_points_item ON points (item_key, field, download_time);
```

- On every load, insert all values with `INSERT OR IGNORE` inside **one transaction**. Re-importing an unchanged file adds nothing, because `download_time` is part of the key.
- Use parameterised commands only. Reuse one command object for the batch.
- Roughly 60k rows per import, which is fast in a single transaction.
- Query for charts: `SELECT download_time, value FROM points WHERE scope=@s AND item_key=@k AND field=@f AND download_time>=@from ORDER BY download_time`.
- The `historical` field is TSM's own long-term figure, not a time series. Chart it like any other field. Real history only builds up as snapshots accumulate.

## 7. Features

### 7.1 First run and settings
- `PathLocator` checks `C:\Program Files (x86)\World of Warcraft\*\Interface\AddOns\TradeSkillMaster_AppHelper\AppData.lua` (one level of wildcard for `_retail_`, `_forever_` and so on). It returns all matches.
- One match: use it. Several: let the user pick. None: show an `OpenFileDialog` for the file.
- Persist the choice in `%APPDATA%\TsmViewer\settings.json` (`System.Text.Json`).
- A Settings dialog lets the user change the path and the optional item-names CSV path.

### 7.2 Main window
- **Toolbar:** Refresh, Export CSV, Settings. Shortcuts: `F5`, `Ctrl+E`, `Ctrl+F` (focus search).
- **Realm dropdown** and a **status bar** showing: item count, skipped-row count, and the `downloadTime` of each dataset in local time. Show a yellow "data older than 24h" notice when the newest realm dataset is stale.
- **Search box:** filters by item key, item ID or name. Debounce 250 ms.
- **DataGrid:** columns Item (name or `Item <id>`), Item key, Min Buyout, Num Auctions, Market Value (recent), Market Value, Historical, Region Market Value, Region Sold/Day, Region Sale %.
  - Click-to-sort on every column. Numeric columns sort numerically, and null sorts last.
  - Row virtualization on (`EnableRowVirtualization`, `VirtualizingPanel.IsVirtualizing`). About 8k rows must scroll smoothly.
  - Prices render as `12g 34s 56c` through a value converter. The underlying value stays in copper so sorting is correct. Null renders as an empty cell.
- **Detail panel** for the selected row:
  - *Overview* tab: every field, with the copper value and the formatted value.
  - *History* tab: OxyPlot line chart. Dropdowns for field and timeframe (7 days, 30 days, All). With fewer than 2 points, show "Not enough snapshots yet. History builds each time the data changes."
  - *Raw* tab: the dataset tags and download times that fed this row.

### 7.3 Refresh behaviour
- Watch the file with `FileSystemWatcher` (Changed event, 1 s debounce) and also support the manual Refresh. On change: parse, snapshot, rebuild the table. Run all of this off the UI thread (`async/await`). Preserve the current selection and search text.

### 7.4 CSV export
- Export the **currently filtered and sorted** view with `CsvHelper`. Prices are exported as raw copper integers in one set of columns, plus a gold-decimal column (copper / 10000). Use UTF-8 with BOM and a SaveFileDialog.

### 7.5 Item names
- The file has IDs only. Define `IItemNameProvider.TryGetName(string itemKey, out string name)`.
- v1 implementation `CsvItemNameProvider`: loads an optional `id,name` CSV configured in Settings. Missing file or missing id falls back to `Item <id>`. The app must work fully without it.
- **Decided:** names come from the WoW client's own cache (`Cache\ADB\<locale>\DBCache.bin`, read-only, partial coverage) first, then an optional user-downloaded CSV (`CompositeItemNameProvider`). No scraping and no network access in the app.

## 8. Build order (each step must pass its check before the next)

1. **Solution skeleton.** The solution builds, with the three projects. *Check:* `dotnet build` clean.
2. **`Base36` + tests.** *Check:* the three known decodes in 2.3 pass. Also test invalid characters (throws or returns false) and a value near 2.2e11.
3. **`AppDataParser` + tests.** Use a small fixture copied from the real line formats, including a quoted key row, an empty `data={}` dataset, the `APP_INFO` line and a malformed row. *Check:* parsed field lists, row counts and `downloadTime` are correct, and the malformed row is skipped and counted.
4. **Real-file smoke test (manual, not in CI).** Parse the real `AppData.lua`. *Check:* 7 datasets with the row counts in 2.2, no exceptions, 2 to 4 quoted-key rows per dataset.
5. **`ItemTableBuilder` + tests.** *Check:* item 15510 has minBuyout 472 and numAuctions 78 after the merge. An item present in only some datasets keeps the others null.
6. **`HistoryStore` + tests** (in-memory SQLite). *Check:* importing the same dataset twice leaves the row count unchanged. Importing a dataset with a new `downloadTime` adds rows. The chart query returns ordered points.
7. **`PathLocator` + settings.** *Check:* finds the `_forever_` file on this PC. Handles none, one and several matches.
8. **WPF shell:** main window, realm dropdown, DataGrid with converters and sorting. *Check:* loads the real file and scrolls 8k rows smoothly. Sorting by Min Buyout puts nulls last.
9. **Search, status bar, stale notice.**
10. **Detail panel and OxyPlot history.**
11. **File watcher, Refresh, CSV export, Settings dialog.**
12. **Logging and error messages.** Friendly messages for: file not found, file locked, parse produced zero datasets.

## 9. Rules for the implementer

- Read-only access to the WoW folder. No writes, deletes or renames there.
- No network access of any kind.
- Never execute or `dofile` the Lua.
- Do not guess scaling or units that this plan marks unverified. Store raw values and leave a `TODO`.
- Do not add features, projects or libraries that are not listed here. Ask first.
- Keep each class small. UI logic lives in view models, parsing and storage live in `AnotherViewer.Core` and are unit-tested.

## 10. Out of scope (do not build)

Plugin system, machine learning or price prediction, database encryption, per-auction listings, seller or time-listed columns, cross-platform builds, installers and auto-update, Excel Interop, Lua parser libraries.

## 11. Possible later additions

Dark theme, a comparison view between realms, price alerts when a value crosses a threshold, a better item-name source (once chosen by the user), verified scaling for the sold-per-day and sale-percent fields.
