# Analysis views (design)

Date: 2026-12-09. Status: awaiting approval.

## Intent

The user flips between a few different ways of looking at the Analysis tab (for example "quick flips" versus "high-volume items") and today has to retype the filters and cannot hide columns. A **view** is a named bundle of the filters, the sort and the visible columns. Picking a view applies all of it at once, and the user can save their own.

## Goals

- A **View** dropdown in the Analysis filter bar. Choosing a view applies its filters, sort and columns together.
- **Save as...** stores the current setup under a name; saving under an existing name of the user's own overwrites it (after a confirmation). **Delete** removes a user view.
- A **Columns** menu with a check per column to show or hide it (the Name column is always shown). Changing it changes the current setup, which can then be saved into a view.
- A few **built-in example views** that cannot be edited or deleted.
- The last view used is restored at launch.
- The view list and the last-used name persist in `%APPDATA%\TsmViewer\settings.json`.

## Non-goals

- Several Analysis tabs side by side (considered, see Approaches).
- Reordering or resizing columns as part of a view.
- Search text, selected realm and the selection are not part of a view (they are transient).
- Views for the Items tab, importing/exporting views, sharing views.

## Anti-goals

- Selecting a view must never silently lose the user's unsaved changes without them seeing that the setup differs from the view ("modified" is shown).
- A damaged or hand-edited `settings.json` must not stop the viewer from starting or break the Analysis tab: anything unknown is ignored.

## Approaches considered

- **A. Named views (chosen).** One dropdown applies filters + sort + columns together; the Columns menu edits the current setup.
- **B. Several Analysis tabs**, each with its own filters and columns. More flexible (side-by-side comparison) but each tab needs its own data, sorting and selection state: much heavier.
- **C. Filter presets and a column chooser as two separate features.** Simpler to describe, but switching views then takes two steps, which defeats the purpose.

The user chose A, with built-in examples.

## What a view contains

| Part | Details |
|---|---|
| Name | 1 to 40 characters after trimming; unique ignoring case; may not equal a built-in name |
| Filters | min region sold/day, min market value (gold), only profitable, hide flagged, class (id, or all) |
| Sort | column id (an existing sort path) and direction |
| Columns | the set of hidden column ids; Name cannot be hidden; unknown ids are ignored |

## Built-in views

Defined in code, never written to `settings.json`. Starting values (the builder may tune the numbers, keeping the intent):

- **Default**: today's behaviour: sold/day >= 10, market >= 1 g, only profitable, hide flagged, sort Flip Profit descending, all columns.
- **Quick flips**: sold/day >= 30, market >= 1 g, only profitable, hide flagged, sort Profit/day descending, history columns (24h, 7d, volatility, z-score, trend) hidden.
- **High volume**: sold/day >= 100, market >= 0, only profitable off, hide flagged, sort Sold/Day descending.
- **Dips**: sold/day >= 5, market >= 1 g, only profitable off, hide flagged, sort z-score ascending (most below its recent average first), all columns.

## Behaviour

- The dropdown lists built-in views, then the user's views. The current setup is compared with the selected view; when they differ, a "modified" marker is shown next to the dropdown.
- **Save as...** asks for a name in a small prompt (default: the selected view's name when it is a user view). A name matching a built-in is rejected with a message; a name matching one of the user's views asks to overwrite.
- **Delete** is enabled only for a user view; after deleting, the Default view is applied.
- Choosing a view whose class no longer exists falls back to "All classes"; a sort id that no longer exists falls back to Flip Profit descending.
- At launch the last-used view name is looked up; if it is gone, Default is applied.
- Persisting failures (cannot write `settings.json`) are ignored as elsewhere in the app; the views still work for the session.

## Constraints

- Core logic lives in `TsmViewer.Core` (view model, view records, validation, built-ins) and is unit-tested without WPF. The WPF layer only maps column ids to `DataGridColumn.Visibility` and shows the dropdown, Columns menu and the name prompt.
- `IUserDialogs` gets a text prompt (`PromptText`); the WPF implementation is a small modal window.
- `Settings` gains `AnalysisViews` (list) and `LastAnalysisView` (string). Old `settings.json` files without them keep working.
- The 60 ms/252k-point measurements show no performance constraint; applying a view re-filters the in-memory rows only.

## Left to the builder

The exact layout of the controls in the filter bar, the wording of messages, and tuning the built-in numbers.
