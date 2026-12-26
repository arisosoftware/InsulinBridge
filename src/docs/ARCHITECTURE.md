# ARCHITECTURE.md

## InsulinBridge System Architecture

### Overview

InsulinBridge is a layered .NET Blazor Web App structured into four distinct boundaries plus a verification harness:

1. **Domain & Storage Layer (`InsulinBridge.Core`)**: Contains zero UI dependencies. `InsulinCalculator` provides deterministic math for deduplication keys, 1U-stepped × 15-minute multi-dimensional insulin release matrices, multi-bolus superposition, active Insulin-on-Board (IOB) decay curves, forward 15-minute blood glucose prediction, residual/regression fitting, and merged bolus dose calculations. `SqliteLogStore` implements `IInjectionStore` using SQLite in Write-Ahead Logging (WAL) mode with legacy SQLite (< 3.24) compatibility (`UPDATE`-then-`INSERT` upserts, explicit column lists) for concurrent read/write safety, versioned release matrix storage, prediction residual logging, and precomputed daily metric caching.
2. **Presentation & Host Layer (`InsulinBridge.Blazor`)**: `Program.cs` configures dependency injection (including `TimeZoneService`) and exposes Minimal API endpoints (`/export`, `/import`, `/events`, `/summary`). `App.razor` and `Routes.razor` bootstrap the application into `MainLayout.razor`, which hosts global KPIs, language switching, global IANA time-zone selection, and navigation. `Home.razor` orchestrates the four domain panels (`Calc`, `Injections`, `Report`, `Settings`) alongside shared UI widgets (`IobHoverBadge`, `DailySummaryBar`).
3. **Application Services (`InsulinBridge.Blazor/Services`)**: `ServerEventBus` acts as an in-process pub/sub broker bridging UI mutations to real-time KPI updates and Server-Sent Events (SSE). `LocalizationService` provides runtime bilingual switching (`zh`/`en`) from a flat CSV dictionary. `TimeZoneService` manages global IANA time-zone state (`America/Toronto` default with cross-platform fallback) and UTC/local conversions. `TabulatorInterop` encapsulates `IJSRuntime` lifecycle management for data grids, including column selection hooks for curve editing.
4. **Static Assets & JS Interop (`InsulinBridge.Blazor/wwwroot`)**: Isolates browser-specific DOM behaviors, including datetime-local input synchronization, clipboard timestamp parsing, Tabulator 6.x matrix/grid management, and unified Chart.js rendering (Luxon time-scale monitoring with `spanGaps`, stacked multi-bolus IOB area charts, cubic-spline observed BG interpolation, and `chartjs-plugin-dragdata` curve editors).

### Core Mathematical & Data-Flow Extensions

- **1U × 15-Min Release Matrix (`DoseReleaseMatrix`)**: Each integer dose tier (e.g., `1U`–`15U`+) holds its own 15-minute release schedule until depletion (capped up to configured horizon, e.g., 8h), supporting per-tier editing without forcing a single proportional formula.
- **Multi-Bolus Superposition & Forward BG Simulation**: Each injection is mapped onto the 15-minute grid, summed across concurrent boluses to compute `ActiveReleaseRate` and `RemainingIob`, and combined with current BG, carbs, basal rate, and glucose-interpolated ISF to project `PredictedBg`.
- **Residuals & Auto-Regression**: Aligns `ObservedBg` to the 15-minute grid, computes `Residual = PredictedBg - ObservedBg`, persists audit records, and supports constrained auto-regression (preview before applying) alongside manual curve dragging.
- **Visualization Pipeline**: Report charts render observed BG points (with dashed gap connections over `spanGapMs`), target BG line, bolus dose bars, and an **estimated total IOB area curve** sampled on a 15-minute grid (with an extra 8-hour historical lookback buffer to preserve left-edge accuracy). Stacked per-injection IOB areas, natural cubic-spline interpolation, predicted BG overlays, and residual indicators build on this same pipeline.

### Directory Tree

```text
InsulinBridge/
└── src/
    ├── InsulinBridge.Core/
    │   ├── Models.cs
    │   ├── IInjectionStore.cs
    │   ├── InsulinCalculator.cs
    │   └── SqliteLogStore.cs
    ├── InsulinBridge.Blazor/
    │   ├── Program.cs
    │   ├── App.razor
    │   ├── _Imports.razor
    │   ├── Components/
    │   │   ├── Routes.razor
    │   │   ├── Layout/
    │   │   │   └── MainLayout.razor
    │   │   ├── Pages/
    │   │   │   └── Home.razor
    │   │   ├── Shared/
    │   │   │   ├── IobHoverBadge.razor
    │   │   │   └── DailySummaryBar.razor
    │   │   ├── Injections/
    │   │   │   ├── InjectionPanel.razor
    │   │   │   └── InjectionForm.razor
    │   │   ├── Calc/
    │   │   │   └── CalcPanel.razor
    │   │   ├── Report/
    │   │   │   └── ReportPanel.razor
    │   │   └── Settings/
    │   │       └── SettingsPanel.razor
    │   ├── Services/
    │   │   ├── LocalizationService.cs
    │   │   ├── TimeZoneService.cs
    │   │   ├── ServerEventBus.cs
    │   │   └── TabulatorInterop.cs
    │   └── wwwroot/
    │       ├── i18n/
    │       │   └── lang.csv
    │       ├── js/
    │       │   ├── datetime-interop.js
    │       │   ├── tabulator-interop.js
    │       │   └── chartjs-interop.js
    │       └── css/
    │           └── app.css
    └── InsulinBridge.TestConsole/



    File Path Descriptions
Domain & Storage Layer (InsulinBridge.Core)
./src/InsulinBridge.Core/Models.cs — Domain entities: InjectionRecord, RecordTypes, DailySummary, IobDetailItem, CalculationConfig, CurvePoint, TimeSeriesPointDto, release matrix/simulation DTOs, and residual records.

./src/InsulinBridge.Core/IInjectionStore.cs — Storage contract: CRUD, QueryRange(recordType), GetOrComputeDailySummary/Recompute, config/release-matrix persistence, and residual history queries.

./src/InsulinBridge.Core/InsulinCalculator.cs — Pure math engine: BuildDedupeKey, InterpolatePolyline, EstimateIobDetailed (last-3h stacking breakdown + decay rate), multi-bolus release superposition, 15-min PredictedBg & Residual calculation, cubic-spline helper, constrained auto-regression optimizer, and CalculateMergedDose.

./src/InsulinBridge.Core/SqliteLogStore.cs — SQLite persistence (Injections, DailySummaries, CalcConfigs, release matrix versions, and prediction residuals in WAL mode using legacy-compatible SQL).

Presentation & Host Layer (InsulinBridge.Blazor)
./src/InsulinBridge.Blazor/Program.cs — App entry point, DI container (including TimeZoneService), rate limiting, and Minimal APIs (/export, /import, /events, /summary).

./src/InsulinBridge.Blazor/App.razor — Root HTML document shell, HeadOutlet, global CSS/JS asset links (Tabulator, Chart.js, Luxon, adapter, dragdata plugin).

./src/InsulinBridge.Blazor/_Imports.razor — Shared @using namespaces across all Razor components.

./src/InsulinBridge.Blazor/Components/Routes.razor — Blazor router & fallback handling.

./src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor — App shell: top KPI header (IOB hint), language toggle, global time-zone selector, and tab navigation.

./src/InsulinBridge.Blazor/Components/Pages/Home.razor — Primary workspace composing Calc, Injections, Report, and Settings.

./src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor — Reusable IOB tooltip/popover displaying active insulin decay details.

./src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor — Date stepper (Prev/Next day) + cached daily summary metrics.

./src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor — Entry form integration + Tabulator grid + Import/Export.

./src/InsulinBridge.Blazor/Components/Injections/InjectionForm.razor — Entry/edit form (no separate time Confirm button; last-3h stacking injection list with remaining IOB when calc.stackingWarn triggers).

./src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor — Merged bolus dose calculator with live IOB deduction and stacking warning details.

./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Time-window monitoring (3H–72H), KPI bar (including live estimated IOB), 15-min estimated total IOB curve (8h lookback buffer), BG/target/dose overlays, plus planned cubic-spline BG, predicted BG, residuals, and auto-regression preview/apply.

./src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — Unified Chart.js interop: draggable parameter curves (chartjs-plugin-dragdata), Luxon time-scale monitoring (spanGaps + dashed gap segments), right-axis bolus bars & estimated IOB area curve, and cubic-spline overlays.


./src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — System parameter persistence, Tabulator 1U × 15-min release matrix DataGrid with column-click selection, linked Chart.js curve editor, ISF/dose-duration curves, and SSE broadcast.

Application Services (InsulinBridge.Blazor/Services)
./src/InsulinBridge.Blazor/Services/LocalizationService.cs — CSV-backed i18n provider (CurrentLang state + change notifications).

./src/InsulinBridge.Blazor/Services/TimeZoneService.cs — Global IANA time-zone state, cross-platform fallback resolution, and UTC/local formatting.

./src/InsulinBridge.Blazor/Services/ServerEventBus.cs — In-process pub/sub event bus bridging component updates & SSE streams.

./src/InsulinBridge.Blazor/Services/TabulatorInterop.cs — Scoped IJSRuntime wrapper managing Tabulator 6.x lifecycle, filtering, matrix editing, and column-selection callbacks.

Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot)
./src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv — Bilingual dictionary (key,zh,en, including calc.stackingWarn).

./src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js — Native datetime-local DOM sync, blur() triggers, clipboard time parser.

./src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js — Tabulator 6.x initialization, time-zone-aware column definitions, matrix grid, and DotNetObjectReference hooks.

./src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — Unified Chart.js interop: draggable parameter curves (chartjs-plugin-dragdata), Luxon time-scale monitoring (spanGaps), stacked multi-bolus IOB areas, and cubic-spline overlays.

./src/InsulinBridge.Blazor/wwwroot/css/app.css — 2-column form grid, full-width textarea rules, IOB tooltip styles, and matrix/chart layout rules.

Verification Layer (InsulinBridge.TestConsole)
./src/InsulinBridge.TestConsole/ — Standalone CLI harness for calculator math, release-matrix superposition, residual/auto-regression checks, and SQLite store verification.
