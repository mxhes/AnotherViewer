# History Chart Typical Range and Forecast Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A rolling median ± 1 sd band per series and a dashed model forecast on the Min Buyout series of the item history chart.

**Architecture:** Pure `RollingRange` and `ChartForecast` in Core compute what to draw; `ItemDetailViewModel` carries a `ShowTypicalRange` flag and the item's model forecast input; `HistoryPlotBuilder` draws an `AreaSeries` band, a median line and a dashed forecast line.

**Tech Stack:** .NET 11, WPF, OxyPlot, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-chart-range-forecast-design.md`

## Global Constraints

- Window: `Last24Hours`, `Last7Days` → 24 h; `Last30Days`, `Last90Days`, `All` → 7 days. Trailing (points with time in `(t − window, t]`).
- Minimum 4 values in a window; otherwise no band value at that point (break the area there).
- Std dev convention: the same as `AnalysisEngine`'s volatility (check it: population or sample) — state which in a code comment.
- Forecast price = `round(newestMinBuyout × (1 + modelReturn) / 0.95)`; time = newest point + `HorizonHours`.
- Forecast label: `Model: {PriceFormatter.Format(price)} in {h}h ({sign}{percent:0}%, a guess)` with percent = modelReturn × 100.
- Forecast hidden when: modelReturn null, horizon ≤ 0, no realm min buyout series (`Field == "minBuyout"` with the item's own scope) among the shown series, normalize on, or newest point older than `now − horizon`.

## Review Focus

- A series with 3 points: no band, no exception (Task 1).
- Gaps of several days in history (collector off): band breaks where windows have < 4 values instead of bridging (Task 1).
- Negative predicted return: label shows `-x%`, line goes down (Task 1).
- Item opened from the Items or Watchlist tab (no Analysis row): no forecast, no exception (Task 2).
- Normalize on: no forecast (Task 2).

---

### Task 1: Rolling range and forecast (Core)

**Files:**
- Create: `AnotherViewer.Core/RollingRange.cs`, `AnotherViewer.Core/ChartForecast.cs`
- Test: `AnotherViewer.Tests/RollingRangeTests.cs`, `AnotherViewer.Tests/ChartForecastTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record RangePoint(double UnixSeconds, double Median, double Low, double High);`
  - `public static class RollingRange` — `TimeSpan WindowFor(HistoryTimeframe timeframe)`; `IReadOnlyList<RangePoint?> For(ChartSeries series, TimeSpan window)` (one entry per series point, null = gap).
  - `public sealed record ForecastLine(double FromUnixSeconds, double FromValue, double ToUnixSeconds, double ToValue, string Label);`
  - `public static class ChartForecast` — `ForecastLine? For(IReadOnlyList<ChartSeries> shown, string realmScope, double? modelReturn, int horizonHours, bool normalized, DateTimeOffset now)`.

- [ ] **Step 1: Write the failing tests**
  - `WindowFor_MatchesTheTimeframes`.
  - `For_FewerThan4ValuesInWindow_IsNull`, `For_ComputesMedianAndSd` (hand-checked values, odd and even counts), `For_GapLongerThanTheWindow_Breaks`.
  - `Forecast_PriceAndLabel` (buyout 10000, return 0.14 → `round(10000 × 1.14 / 0.95)` = 12000, label `Model: 1g 20s 0c in 24h (+14%, a guess)`).
  - `Forecast_NegativeReturn_ShowsMinus`, `Forecast_HiddenWhenNormalizedNoScoreNoMinBuyoutOrStale`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter "FullyQualifiedName~RollingRangeTests|FullyQualifiedName~ChartForecastTests"` — build error.
- [ ] **Step 3: Implement** (two-pointer window over the time-sorted points; median by sorting the window's values — series are at most a few thousand points).
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** — `git commit -m "feat: rolling typical range and model forecast for the history chart"`

---

### Task 2: View model and chart

**Files:**
- Modify: `AnotherViewer.Core/ViewModels/ItemDetailViewModel.cs` (`ShowTypicalRange` like `ShowBands`; `SetModelForecast(double? modelReturn, int horizonHours)` raising `ChartChanged`; read-only `Forecast` computed with `ChartForecast.For` from the current series, `Normalize` state and `DateTimeOffset.UtcNow`)
- Modify: `AnotherViewer.Core/ViewModels/AnalysisViewModel.cs` (expose `int ModelHorizonHours` — 0 without a model)
- Modify: `AnotherViewer.Core/ViewModels/MainViewModel.cs` (wherever an item's details are opened: look up the item in `Analysis` results; call `Detail.SetModelForecast(analysis?.ModelReturn, Analysis.ModelHorizonHours)`)
- Modify: `AnotherViewer.App/HistoryPlotBuilder.cs` (`Build(..., bool showBands = false, bool showTypicalRange = false, ForecastLine? forecast = null)`: an `AreaSeries` per series between Low and High at ~20% alpha of the series colour, breaking at nulls; a thin median `LineSeries`; a dashed `LineSeries` for the forecast with the label as its title), `AnotherViewer.App/MainWindow.xaml` (checkbox next to *Show bands*), `AnotherViewer.App/MainWindow.xaml.cs` (pass the new arguments)
- Modify: `README.md` (item details: typical range, forecast and its meaning)
- Test: extend `AnotherViewer.Tests/ItemDetailViewModelTests.cs`

- [ ] **Step 1: Write the failing tests**: `ShowTypicalRange_RaisesChartChanged`, `Forecast_NullWithoutScore`, `Forecast_NullWhenNormalized`, `Forecast_ComputedFromTheMinBuyoutSeries`.
- [ ] **Step 2–3:** fail, implement, chart, XAML, README.
- [ ] **Step 4: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 5: Check in the app** — open an item with history: *Typical range* shades a band around each line; with a trained model, opening an item from Analysis shows the dashed forecast and its label; ticking Normalize hides it.
- [ ] **Step 6: Commit** — `git commit -m "feat: typical range and forecast on the history chart"`
