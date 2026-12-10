# History chart: typical range and model forecast — design

Agreed 2026-12-10. Backlog item 8 from the 2026-12-10 review. Short design.

## Why

The item details' history chart shows prices over time and, with **Show bands**, flat min/mean/max lines over the
visible period. It doesn't show whether today's price is unusual for the item *at that time*, and the model's prediction
(Analysis column "Model %") is not visible on the chart.

## Goals

- Checkbox **Typical range** next to *Show bands*: per shown series a shaded band of the rolling **median ± 1 standard
  deviation** and the rolling median as a thin line. Trailing window: 24 h for the 24 h and 7 d timeframes, 7 days for
  30 d, 90 d and All. A point whose window holds fewer than 4 values gets no band (gap). Off by default.
- **Model forecast** (no checkbox; shown whenever available): a dashed line on the realm's Min Buyout series from its
  newest point to (newest time + horizon, predicted price), labelled
  `Model: {price} in {h}h ({+x}%, a guess)`. Predicted price = newest min buyout × (1 + predicted return) ÷ 0.95
  (the model's return is net of the 5% cut, buying and selling at min buyout). The percentage shown is the predicted
  return.
- Hidden when: no model loaded, the item has no model score, the Min Buyout series isn't shown, **Normalize** is on
  (values are not prices), or the newest min buyout point is older than the horizon.

## Non-goals / rejected

- Replacing the flat lines (the user uses them; they stay under *Show bands*, unchanged).
- Percentile bands (need more points than the ~41 h of history).
- Forecasts for other series (the model predicts min buyout only).

## Decisions

- Rolling statistics and the forecast point are pure Core code with tests; `HistoryPlotBuilder` only draws them.
- Standard deviation: population (÷ n), matching `ChartBands`/analysis volatility conventions unless those use ÷ (n−1)
  — the builder uses whichever the existing `AnalysisEngine` volatility uses, for consistency.
- The model return and horizon come from the Analysis tab's current scores (`ItemAnalysis.ModelReturn`, model
  `HorizonHours`); the detail view is given them when an item is opened from any tab (null when not scored).

## Left to the builder

Band colour/opacity (series colour at ~20% alpha), label placement, legend entries.
