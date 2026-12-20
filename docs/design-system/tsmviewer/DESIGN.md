# TSMViewer Design System

> Category: Gaming (desktop companion app for World of Warcraft's Trade Skill Master)
> A calm, dense Windows data tool: slate surfaces, one blue accent, prices in gold/silver/copper. The numbers are the content; the chrome stays quiet.

Tokens live in `tokens.css` (default Light, Dark as `[data-theme="dark"]`). The app's source of truth is `AnotherViewer.App/Themes/Light.xaml`, `Dark.xaml` and `Controls.xaml`; these files mirror them. Sizes are WPF device-independent pixels (96 per inch). The app is called AnotherViewer in code and window titles; TSMViewer is the repository's working name.

## 1. Visual Theme & Atmosphere

- **What it is:** a WPF desktop window (default 1200 x 800, min 900 x 500) for reading TSM auction data, price history, flips, crafting profit, the player's own ledger and alerts. Plus small dialogs (Settings 500 x 545, Install, Uninstall) and a tray collector that shows Windows toasts.
- **Mood:** a spreadsheet you trust. Neutral slate greys, white or near-black surfaces, a single blue accent for focus and state. Gold appears only as the color of money, never as decoration.
- **Density:** high. Grids with 10+ columns, 26 px rows, 12 px text everywhere. Clarity comes from right-aligned numbers, column headers and color roles, not from whitespace.
- **Two themes, one layout.** Light and Dark define the same brush keys; every control picks them up live (`DynamicResource`), and the title bar follows (DWM dark mode). The setting is Follow Windows / Light / Dark. Design both; nothing may exist in only one.
- **Native feel, restyled.** Standard Windows controls (menu bar, tabs, data grid, combo box, check box, expander, status bar) with flat custom templates: 1 px edges, 5 px corners, no 3D bevels.

## 2. Color Palette & Roles

Use roles, never raw hex, in components. Values below are Light / Dark.

### Surfaces
- `--color-bg` #f4f5f8 / #14161b: window and tab content background.
- `--color-surface` #ffffff / #1b1e25 (PanelBrush): menu bar, left panel, tab strip, toolbars, status bars, popups, chart area, column headers.
- `--color-surface-2` #eef0f4 / #222630: buttons and tooltips.
- `--color-input` #ffffff / #14161b: text boxes, combo boxes, check box fill, list boxes.
- `--color-hover` #eaedf3 / #2a2f3b and `--color-pressed` #dce1ea / #343a48.
- Grid rows alternate `--color-row` and `--color-row-alt`; selection `--color-selected` #dce7fb / #22304f with `--color-selected-text`.

### Lines
- `--color-border` #dde0e7 / #2d323e: control edges and the 1 px rules that separate areas (below the menu, right of the left panel, below each toolbar, above the status bar).
- `--color-border-strong` #b9bfcb / #454c5c: hover edges, popup / menu / tooltip edges, the check box outline.

### Text
- `--color-text` #1d2330 / #e6e8ee: body, values, active tab.
- `--color-text-muted` #667085 / #8b93a3: column headers, hints, status lines, inactive tabs, the label part of "Label value" summaries, chevrons and shortcut text.
- Disabled = the same control at 50% opacity.

### Accent
- `--color-accent` #2f5fd0 / #5b8def (blue): keyboard focus edge, the 2 px active tab underline, a checked check box (fill and edge), the menu tick, the text-selection highlight, and "Loading..." / "Calculating..." text. State only, never large fills.

### Money
- Prices are drawn as three colored parts: gold #9a7200 / #f0c040, silver #6b7280 / #b9bfcb, copper #a4531c / #d98a55. A negative price starts with a minus in `--color-down`.

### Direction
- `--color-up` #18794e / #4fc38a and `--color-down` #c23a3a / #ef6b6b: profit and other signed numbers (zero stays the default text), and the trend color of sparklines (muted when level).

### Status tones (badge = bg + 1 px border + text)
- **Neutral:** data age when fresh.
- **Warn:** data age when stale; also the plain-text tone for "(modified)", chart messages and notes that need attention.
- **Bad:** collector not running.
- **OK:** collector running.
- **Info:** "new alerts" and "update available" banners (they hold a hyperlink); hyperlinks everywhere use `--color-info-text`.

### Item quality
- Item names use the game's quality colors, darkened for Light: poor #9d9d9d, uncommon #1a9a00, rare #0070dd, epic #a335ee, legendary #ff8000, artifact #b8a15a, heirloom / token #00a6d6. Common and unknown use `--color-text`. In Dark each is lifted 35% toward white (tokens give the results).

### Charts
- Series colors in order are the Okabe-Ito palette (color-blind safe): #0072b2, #d55e00, #009e73, #cc79a7, #e69f00, #56b4e9, #333333 (shown as #e6e8ee in Dark), #999999, #883366, #447733. Realm series are solid, region series dashed.
- Text in `--color-chart-text`; grid lines black at 16% (Light) or white at 19% (Dark); plot frame text color at 35%. The Typical range band is the series color at 20% with edges at 59%.
- Wealth chart: gold on hand #e69f00 (step line), net worth #0072b2 (line with 3 px circle markers).

## 3. Typography Rules

- **Face:** Segoe UI, the Windows UI font. The app sets no font of its own, so it follows Windows.
- **Scale:**
  - 11 px: the hint under the search box.
  - 12 px: everything else: grid cells, column headers, controls, menus, tabs, badges, status text.
  - 16 px bold: dialog titles.
- **Weights:** Regular for text; SemiBold for column headers, badges, "(modified)" and small headings like "Overlay fields"; Bold for panel and settings labels ("Search", "Theme:") and dialog titles.
- **Labels** end with a colon when they sit left of a control ("Realm:", "View:", "Min region sold/day:"). Sentence case for buttons and menu items ("Export CSV", "Save as...", "Copy Wowhead link"); an ellipsis marks a command that opens a dialog. Grid headers use Title Case ("Min Buyout", "Market Value") in the older grids and sentence case in the newer ones ("Avg sell", "Last sale"); prefer sentence case for new work.
- **Numbers:** prices are always `12g 34s 56c` (gold and silver omitted when zero, copper always shown), each part in its coin color. Counts, percentages (`12.3%`) and rates are plain text. All numbers and their headers are right-aligned. Dates `yyyy-MM-dd HH:mm` in local time.
- **Language:** English only, plain words, explained in tooltips.

## 4. Component Stylings

### Window
- Rows top to bottom: menu bar, main area, bottom status bar. Main area: a 260 px left panel with a 1 px border on its right, and the content to the right: a badge strip, then the selected view.
- Left panel, top to bottom: "Refresh Data" and "Settings" buttons (30 px high), the fold button, "Search" (bold label), search box and its hint, "Realm" picker, then "Views": the navigation list (icon, name, badge; 3 px accent edge on the selected one). Ctrl+B folds it to a 62 px icon column (icon buttons for refresh and settings, view icons only, no badges); the fold is remembered.
- Command palette (Ctrl+K): a 520 px panel 90 px from the top over a dark scrim, `--color-surface`, 1 px `--color-border-strong`, radius 6: a text box, then a list of results (kind muted, title, hint muted).

### Menu bar and menus
- Menu bar on `--color-surface` with a 1 px bottom border: File (Open, Export Items CSV Ctrl+E, Export Analysis / Farming / Crafting CSV, Settings, Data health..., Command palette Ctrl+K, Exit), Help (Check for updates, About, Uninstall...).
- Drop-downs and context menus: `--color-surface`, 1 px `--color-border-strong`, radius 6, 3 px padding. Items: padding 4 x 8, radius 4, `--color-hover` when highlighted, a blue tick for checked items, shortcut text muted at the right. Separators: 1 px `--color-border` with 3 px above and below.
- Grid rows have a context menu: Add to watchlist / Copy item name, Copy Wowhead link, Open on Wowhead / Copy as TSM group, Copy as TSM shopping search.

### Badge strip (top status)
- A strip on `--color-surface`, padding 5 x 10: status text, then badges 12 px apart.
- **Badge:** radius 9 (pill), padding 1 x 8, 1 px border, 12 px SemiBold text, colored by tone (see section 2). Data age (Neutral, Warn when stale), collector state (OK or Bad), new alerts and update available (Info, with a link).

### Tabs
- Views (chosen in the left panel, Ctrl+1 to Ctrl+8; the main tab control has no visible tab strip): Items, Analysis, Crafting, Farming, Watchlist, Ledger, Alerts, Details. Sub-tabs (tab strip style below): Ledger > Items, Wealth; Details > Overview, History, Raw.
- Tab strip: `--color-surface` with a 1 px bottom border, 6 px padding (none at the bottom). Tab: padding 7 x 14, 2 px gap, text muted; hover: `--color-hover` fill and text color; selected: text color and a 2 px `--color-accent` underline. No boxes, no folder shapes.

### Toolbar (filter strip)
- Top of each tab: `--color-surface` with a 1 px bottom border, padding 5-6 x 10, a wrap panel so it reflows on narrow windows.
- Groups of "Label: control" with 5 px between label and control and 20 px between groups. Controls 25 px high. Typical contents: realm and class combo boxes, view picker with Reset / Save as... / Delete, a "Columns ▾" menu of check items, search box, numeric minimum boxes (60 px), filter check boxes ("Only profitable flips", "Hide flagged"), Export CSV last.

### Status and explanation lines
- Below a toolbar: muted wrapping text, padding 6 x 10: the tab's status (counts, what is loaded), model info, and a short plain explanation of the columns. Busy states add accent "Loading..." text.

### Summary line
- "Label value" pairs in one row: label muted, value a colored price or signed number, about 3 spaces between pairs (Ledger: Revenue, Spend, Other income, Other expenses, Repair bills; Wealth: Gold, Items, 7 days, 30 days; Crafting: Materials, Product value, 5% cut).

### Data grid
- The core component. Rows 26 px alternating `--color-row` / `--color-row-alt`, no grid lines, hover `--color-hover`, selection `--color-selected`. Full-row, multi-select; columns sortable and resizable, with a minimum width each.
- Column header: `--color-surface`, SemiBold muted text, padding 6 x 8, 1 px bottom border. Number and price headers are right-aligned over their values (padding right 10).
- Cells: padding 2 x 6, vertically centered. The first column is the item name in its quality color and takes the free width (min about 200-240 px). Price columns about 105-110 px; long headers ("Market Value (recent)") 140 px.
- Special cells: price (three-color money text), signed number (up/down color), sparkline, flags text, notes.
- Double-click a row, or press Enter, to open the Details view for that item (Items, Analysis, Farming, Ledger, Alerts). A double-click on a header or scroll bar does nothing.

### Sparkline
- 90 x 18 px line of the last 7 days in a grid cell: 1.5 px stroke, round joins, a 4 px dot at the newest point. Up color when the week ends higher, down when lower, muted when level. Tooltip: first and last price, low and high.

### Buttons
- Fill `--color-surface-2`, 1 px `--color-border`, radius 5, padding 4 x 12, text 12 px. Hover: `--color-hover` and `--color-border-strong`. Pressed: `--color-pressed`. Keyboard focus: accent edge. Disabled: 50%.
- Heights: 25 in toolbars and dialogs, 30 for the left panel and History actions. Dialog buttons (OK, Cancel) are 75 px wide, right-aligned, 10 px apart. Enter presses OK and Esc presses Cancel; closing a dialog any way but OK keeps nothing. A destructive button (Uninstall) is never the default.
- Destructive actions (Clear History, Delete view, Uninstall) use the normal button and always ask to confirm in a dialog.

### Text box
- Fill `--color-input`, 1 px `--color-border`, radius 5, padding 2 x 5, text vertically centered. Focus: accent edge, accent selection. Search box 26 px high with the shortcut (Ctrl+F) in the hint below.

### Combo box
- Same box as the text box, padding 2 x 26 x 2 x 8, an 8 x 4 px muted chevron 9 px from the right. Hover: strong edge. Drop-down: `--color-surface`, strong edge, radius 6, as wide as the box; items padding 4 x 8, hover fill, selected `--color-selected`.

### Check box
- 16 px box, radius 4, fill `--color-input`, 1 px strong edge; label 7 px to the right. Checked: accent fill and edge with a 2 px round tick in `--color-on-accent`. Hover: accent edge. Filters and settings are check boxes, not switches.

### Expander
- Collapsible panel with a 1 px top border, padding 4 x 10 (the Crafting shopping list). Empty state is one muted sentence telling the user how to fill it.

### Charts
- OxyPlot inside a `--color-surface` area with 10 px margin. Legend top left outside the plot. Above the chart, a toolbar row: Timeframe combo, check boxes (Index to 100, Show min / mean / max, Typical range), a bold warn message when the data cannot be shown; then "Overlay fields (solid = realm, dashed = region):" with a wrap of check boxes; then actions (Export History CSV, Clear History).
- Extras: dotted min / mean / max lines per series, the Typical range band, and a forecast continuation in the min-buyout color.

### Bottom status bar
- `--color-surface`, 1 px top border: status text on the left (full detail in its tooltip), an indeterminate 90 x 8 px progress bar on the right while loading.

### Scrollbars
- 12 px, transparent track, no arrows. Thumb `--color-scroll-thumb`, radius 4, inset 2 px; hover `--color-scroll-thumb-hover`.

### Tooltips
- `--color-surface-2` fill, strong edge, 12 px text. Nearly every control and column has one that explains what it does or how a number is computed; this is where detail lives.

### Settings dialog
- 500 x 545, padding 10. Title 16 px bold. Stacked groups 10 px apart: bold label, then a full-width path box with Browse... / Download... buttons to its right (5 px gap), then a muted status or hint line. Then Theme (combo, 160 px), then check boxes 4-8 px apart. OK / Cancel bottom right.

### Toasts and tray
- The collector uses a tray icon (tooltip: last snapshot time) and standard Windows toasts for alerts; they take Windows' own look.

## 5. Layout Principles

- **Fixed order:** menu bar, badge strip, tabs, toolbar, status lines, grid (takes the free height), optional detail panel or summary, bottom status bar.
- **Alignment over decoration:** names left, numbers right; the same column means the same thing in every grid (Min Buyout, Market Value, Profit/day...).
- **Spacing scale:** 2, 4, 6, 8, 10, 12, 20 px. Areas pad 10; toolbar groups 20 apart; label to control 5; badges 12 apart.
- **Areas are separated by 1 px rules on `--color-surface` bands,** not by boxes or cards. Content sits on `--color-bg` / grid rows.
- **Pixel-snapped:** controls snap to device pixels so 1 px lines stay crisp at any DPI.

## 6. Depth & Elevation

- **No shadows, gradients or blur.** Depth is tone only:
  - Level 0: `--color-bg` (window, content behind grids).
  - Level 1: `--color-surface` (bands: menu, panels, toolbars, headers, status bars; popups).
  - Level 2: `--color-surface-2` (buttons, tooltips).
  - Inputs use `--color-input` (white in Light, as dark as the window in Dark, so they read as sunken there).
- Popups are set apart by the strong 1 px edge and radius 6, not by a shadow.
- Edges are 1 px; the only 2 px line is the active tab underline.

## 7. Do's and Don'ts

**Do**
- Use blue for focus and selected state, gold only for money.
- Right-align every number and its header; show prices as colored g / s / c.
- Give every control and computed column a tooltip that says what it means.
- Mark estimates and indicators as such ("Est. craft profit (estimate)", "indicators from past data, not predictions").
- Check Light and Dark, and a 900 px wide window (toolbars wrap).

**Don't**
- Don't add shadows, gradients, glass or animation (popups open without animation).
- Don't put content in cards; use bands, rules and grids.
- Don't hard-code colors; add a brush key to both Light.xaml and Dark.xaml if a role is missing.
- Don't color a number green or red unless it is signed (profit, change); zero stays neutral.
- Don't use the accent for large fills or the gold money color for anything but money.

## 8. Responsive Behavior

- Resizable window, min 900 x 500. The left panel stays 260 px (62 px folded); the content takes the rest.
- Toolbars are wrap panels: groups move to the next line instead of clipping.
- Grids keep a minimum width per column and scroll horizontally; the name column takes the free width.
- Charts fill the free height. Dialogs are fixed size.
- High DPI: device-independent units and pixel snapping keep text and 1 px lines sharp.

## 9. Agent Prompt Guide

When designing a new screen or part for TSMViewer:

1. Start from Light tokens in `tokens.css`; reference roles (`--color-surface`, `--color-accent`), never hex. Then show the same design in Dark.
2. Draw it at real size: the 1200 x 800 window with menu bar, 260 px left panel, badge strip and the view's toolbar; 12 px Segoe UI; 26 px grid rows.
3. Reuse existing parts: toolbar strip, status line, data grid with price / signed / sparkline cells, summary line, badge, button, text box, combo box, check box, expander, chart with its option row, bottom status bar.
4. Put details in tooltips and a one-line explanation under the toolbar, not in extra panels.
5. Remember the medium: WPF controls with flat templates. No shadows, blur or web-only effects; a new control should be a restyled standard control.

Example prompt: "Design a Sniper tab in TSMViewer style: tab strip with Sniper selected, a toolbar with Realm combo, Max price (gold) box, 'Only below vendor price' check box and Export CSV; a muted status line; a data grid with Name (quality color), Min Buyout, Market Value, Deal %, Flip Profit (signed), Price 7d sparkline; Light tokens, then Dark; 1200 x 800 px."
