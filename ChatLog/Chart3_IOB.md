
Conversation with Gemini
估算 IOB 曲线



我需要在chart/report哪里加一条估算IOB的曲线。

"src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor"

请给我相关代码，并更新docs/ARCHITECTURE.md



估算 IOB 曲线



我需要在chart/report哪里加一条估算IOB的曲线。

"src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor"

请给我相关代码，并更新docs/ARCHITECTURE.md



============================================================

FILE: docs/ARCHITECTURE.md

============================================================

# ARCHITECTURE.md



## InsulinBridge System Architecture



### Overview



InsulinBridge is a layered .NET Blazor Web App structured into four distinct boundaries plus a verification harness:



**Domain & Storage Layer (`InsulinBridge.Core`)**: Contains zero UI dependencies. `InsulinCalculator` provides deterministic math for deduplication keys, 1U-stepped × 15-minute multi-dimensional insulin release matrices, multi-bolus superposition, active Insulin-on-Board (IOB) decay curves, forward 15-minute blood glucose prediction, residual/regression fitting, and merged bolus dose calculations. `SqliteLogStore` implements `IInjectionStore` using SQLite in Write-Ahead Logging (WAL) mode with legacy SQLite (< 3.24) compatibility (`UPDATE`-then-`INSERT` upserts, explicit column lists) for concurrent read/write safety, versioned release matrix storage, prediction residual logging, and precomputed daily metric caching.
**Presentation & Host Layer (`InsulinBridge.Blazor`)**: `Program.cs` configures dependency injection (including `TimeZoneService`) and exposes Minimal API endpoints (`/export`, `/import`, `/events`, `/summary`). `App.razor` and `Routes.razor` bootstrap the application into `MainLayout.razor`, which hosts global KPIs, language switching, global IANA time-zone selection, and navigation. `Home.razor` orchestrates the four domain panels (`Calc`, `Injections`, `Report`, `Settings`) alongside shared UI widgets (`IobHoverBadge`, `DailySummaryBar`).
**Application Services (`InsulinBridge.Blazor/Services`)**: `ServerEventBus` acts as an in-process pub/sub broker bridging UI mutations to real-time KPI updates and Server-Sent Events (SSE). `LocalizationService` provides runtime bilingual switching (`zh`/`en`) from a flat CSV dictionary. `TimeZoneService` manages global IANA time-zone state (`America/Toronto` default with cross-platform fallback) and UTC/local conversions. `TabulatorInterop` encapsulates `IJSRuntime` lifecycle management for data grids, including column selection hooks for curve editing.
**Static Assets & JS Interop (`InsulinBridge.Blazor/wwwroot`)**: Isolates browser-specific DOM behaviors, including datetime-local input synchronization, clipboard timestamp parsing, Tabulator 6.x matrix/grid management, and unified Chart.js rendering (Luxon time-scale monitoring with `spanGaps`, stacked multi-bolus IOB area charts, cubic-spline observed BG interpolation, and `chartjs-plugin-dragdata` curve editors).


### Core Mathematical & Data-Flow Extensions



**1U × 15-Min Release Matrix (`DoseReleaseMatrix`)**: Each integer dose tier (e.g., `1U`–`15U`+) holds its own 15-minute release schedule until depletion (capped up to configured horizon, e.g., 8h), supporting per-tier editing without forcing a single proportional formula.
**Multi-Bolus Superposition & Forward BG Simulation**: Each injection is mapped onto the 15-minute grid, summed across concurrent boluses to compute `ActiveReleaseRate` and `RemainingIob`, and combined with current BG, carbs, basal rate, and glucose-interpolated ISF to project `PredictedBg`.
**Residuals & Auto-Regression**: Aligns `ObservedBg` to the 15-minute grid, computes `Residual = PredictedBg - ObservedBg`, persists audit records, and supports constrained auto-regression (preview before applying) alongside manual curve dragging.
**Visualization Pipeline**: Report charts render stacked per-injection IOB areas plus a total IOB curve, natural cubic-spline interpolation across observed BG points (retaining raw markers), predicted BG overlays, and residual indicators.


### Directory Tree



```text

InsulinBridge/

└── src/

├── InsulinBridge.Core/

│ ├── Models.cs

│ ├── IInjectionStore.cs

│ ├── InsulinCalculator.cs

│ └── SqliteLogStore.cs

├── InsulinBridge.Blazor/

│ ├── Program.cs

│ ├── App.razor

│ ├── _Imports.razor

│ ├── Components/

│ │ ├── Routes.razor

│ │ ├── Layout/

│ │ │ └── MainLayout.razor

│ │ ├── Pages/

│ │ │ └── Home.razor

│ │ ├── Shared/

│ │ │ ├── IobHoverBadge.razor

│ │ │ └── DailySummaryBar.razor

│ │ ├── Injections/

│ │ │ ├── InjectionPanel.razor

│ │ │ └── InjectionForm.razor

│ │ ├── Calc/

│ │ │ └── CalcPanel.razor

│ │ ├── Report/

│ │ │ └── ReportPanel.razor

│ │ └── Settings/

│ │ └── SettingsPanel.razor

│ ├── Services/

│ │ ├── LocalizationService.cs

│ │ ├── TimeZoneService.cs

│ │ ├── ServerEventBus.cs

│ │ └── TabulatorInterop.cs

│ └── wwwroot/

│ ├── i18n/

│ │ └── lang.csv

│ ├── js/

│ │ ├── datetime-interop.js

│ │ ├── tabulator-interop.js

│ │ └── chartjs-interop.js

│ └── css/

│ └── app.css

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



./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Time-window monitoring (3H–72H), stacked per-injection IOB area + IOB curve, cubic-spline observed BG, predicted BG, residuals, and auto-regression preview/apply.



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

============================================================

FILE: InsulinBridge.Blazor/App.razor

============================================================

@namespace InsulinBridge.Blazor.Components

<!DOCTYPE html>

<html lang="zh">

<head>

<meta charset="utf-8" />

<meta name="viewport" content="width=device-width, initial-scale=1.0" />

<title>InsulinBridge v2</title>

<link rel="stylesheet" href="https://unpkg.com/tabulator-tables@6.3.0/dist/css/tabulator.min.css" />

<link rel="stylesheet" href="css/app.css" />

<link rel="stylesheet" href="InsulinBridge.Blazor.styles.css" />

<HeadOutlet @rendermode="RenderMode.InteractiveServer" />

</head>

<body>

<Routes @rendermode="RenderMode.InteractiveServer" />

<script src="https://cdn.jsdelivr.net/npm/luxon@3.5.0/build/global/luxon.min.js"></script>

<script src="https://cdn.jsdelivr.net/npm/chart.js@4.4.7/dist/chart.umd.min.js"></script>

<script src="https://cdn.jsdelivr.net/npm/chartjs-adapter-luxon@1.3.1/dist/chartjs-adapter-luxon.umd.min.js"></script>

<script src="https://cdn.jsdelivr.net/npm/chartjs-plugin-dragdata@2.2.5/dist/chartjs-plugin-dragdata.min.js"></script>

<script src="https://unpkg.com/tabulator-tables@6.3.0/dist/js/tabulator.min.js"></script>

<script src="js/datetime-interop.js"></script>

<script src="js/tabulator-interop.js"></script>

<script src="js/chartjs-interop.js"></script>

<script src="_framework/blazor.web.js"></script>

</body>

</html>



============================================================

FILE: InsulinBridge.Blazor/Components/Report/ReportPanel.razor

============================================================

@implements IDisposable

@inject IJSRuntime JS

@inject LocalizationService Lang

@inject TimeZoneService Tz

@inject ICurrentUserContext UserCtx

@inject IInjectionStore Store

@inject ServerEventBus Bus



<div class="ib-card">

<div class="report-header">

<h3 class="report-title">@Lang.T("tab.report")</h3>

<div class="report-actions">

@foreach (var h in _windows)

{

<button type="button"

class="ib-btn @(_windowHours == h ? "ib-btn-primary" : "")"

@onclick="() => SetWindowAsync(h)">

@(h)H

</button>

}

<button type="button" class="ib-btn" @onclick="LoadChartAsync">Refresh</button>

</div>

</div>



<div class="ib-kpi-group report-kpis">

<span>Samples: <b>@_count</b></span>

<span>Avg BG: <b>@_avgBg.ToString("0.0")</b></span>

<span>TIR (4.0-10.0): <b>@_tir.ToString("0.0")%</b></span>

<span>Total Units: <b>@_totalUnits.ToString("0.0") U</b></span>

<span>TZ: <b>@Tz.CurrentTimeZoneId</b></span>

</div>



<div class="ib-chart-wrap report-chart">

<canvas id="ib-monitor-canvas"></canvas>

</div>

</div>



@code {

private readonly int[] _windows = [3, 6, 12, 24, 48, 72];

private int _windowHours = 24;



private List<InjectionRecord> _cachedRecords = [];

private DateTimeOffset _lastFetchUtc = DateTimeOffset.UtcNow;



private int _count;

private double _avgBg;

private double _tir;

private double _totalUnits;

private IDisposable? _sub;



protected override void OnInitialized()

{

Tz.OnTimeZoneChanged += OnTzChanged;

_sub = Bus.Subscribe(e =>

{

if (e.Type is "injection.created" or "injection.updated" or "injection.deleted" or "data.imported")

{

_ = InvokeAsync(LoadChartAsync);

}

});

}



protected override async Task OnAfterRenderAsync(bool firstRender)

{

if (firstRender)

{

await LoadChartAsync();

}

}



private void OnTzChanged()

{

_ = InvokeAsync(async () =>

{

await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-monitor-canvas", _windowHours, Tz.CurrentTimeZoneId);

StateHasChanged();

});

}



private async Task SetWindowAsync(int hours)

{

_windowHours = hours;

RecalculateKpis();

await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-monitor-canvas", hours, Tz.CurrentTimeZoneId);

}



private void RecalculateKpis()

{

var cutoffUtc = _lastFetchUtc.AddHours(-_windowHours);

var windowRecords = _cachedRecords

.Where(r => r.TimestampUtc >= cutoffUtc)

.ToList();



var bgList = windowRecords

.Where(r => r.GlucoseMmol > 0)

.ToList();



_count = windowRecords.Count;

_avgBg = bgList.Count > 0 ? bgList.Average(r => r.GlucoseMmol) : 0;

_tir = bgList.Count > 0

? 100.0 * bgList.Count(r => r.GlucoseMmol is >= 4.0 and <= 10.0) / bgList.Count

: 0;

_totalUnits = windowRecords

.Where(r => r.RecordType == RecordTypes.InsulinInject)

.Sum(r => r.Units);

}



private async Task LoadChartAsync()

{

var pid = UserCtx.Current.PatientId;

var cfg = await Store.GetConfigAsync(pid);



_lastFetchUtc = DateTimeOffset.UtcNow;

var fromUtc = _lastFetchUtc.AddHours(-72);



_cachedRecords = (await Store.QueryRangeAsync(pid, fromUtc, _lastFetchUtc, "all", dedupe: true))

.OrderBy(r => r.TimestampUtc)

.ToList();



RecalculateKpis();



var bgList = _cachedRecords.Where(r => r.GlucoseMmol > 0).ToList();

var bgPts = bgList

.Select(r => new TimeSeriesPointDto(r.TimestampUtc, r.GlucoseMmol, r.RecordType, r.Purpose))

.ToList();

var targetPts = bgList

.Select(r => new TimeSeriesPointDto(r.TimestampUtc, cfg.TargetGlucoseMmol))

.ToList();

var doseBars = _cachedRecords

.Where(r => r.RecordType == RecordTypes.InsulinInject && r.Units > 0)

.Select(r => new TimeSeriesPointDto(r.TimestampUtc, r.Units, r.RecordType, r.Purpose))

.ToList();



await JS.InvokeVoidAsync("ibChartJs.initTimeSeriesMonitor", "ib-monitor-canvas", new

{

timeZone = Tz.CurrentTimeZoneId,

windowHours = _windowHours,

spanGapMs = 1000 * 60 * 30,

connectGapsWithDash = true,

dashPattern = new[] { 5, 5 },

bgLabel = "BG (mmol/L)",

targetLabel = $"Target ({cfg.TargetGlucoseMmol:0.0})",

doseLabel = "Dose (U)",

glucosePoints = bgPts,

targetPoints = targetPts,

doseBars = doseBars

});



StateHasChanged();

}



public async Task OnActivatedAsync() => await LoadChartAsync();



public void Dispose()

{

Tz.OnTimeZoneChanged -= OnTzChanged;

_sub?.Dispose();

}

}



============================================================

FILE: InsulinBridge.Blazor/Components/Report/ReportPanel.razor.css

============================================================

.report-header {

display: flex;

justify-content: space-between;

align-items: center;

flex-wrap: wrap;

gap: 8px;

}



.report-title {

margin: 0;

border: none;

padding: 0;

}



.report-actions {

display: flex;

gap: 6px;

flex-wrap: wrap;

}



.report-kpis {

margin: 10px 0;

}



.report-chart {

height: 360px;

}



============================================================

FILE: InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js

============================================================

window.ibChartJs = (function () {

const curveCharts = new Map();

const monitorCharts = new Map();



function destroyIfExists(map, id) {

if (map.has(id)) {

map.get(id).destroy();

map.delete(id);

}

}



return {

// 模块 1：可拖拽参数曲线调节器（Chart.js + chartjs-plugin-dragdata）

initDraggableCurve: function (canvasId, options, dotNetRef, callbackMethod) {

const canvas = document.getElementById(canvasId);

if (!canvas || typeof Chart === "undefined") return;

destroyIfExists(curveCharts, canvasId);



const labels = options.labels || [];

const data = (options.values || []).slice();

const minVal = options.min ?? 0;

const maxVal = options.max ?? 10;

const lockLastToZero = !!options.lockLastToZero;

const enforceMonotonic = options.monotonic || "none"; // "none" | "inc" | "dec"



const chart = new Chart(canvas.getContext("2d"), {

type: "line",

data: {

labels: labels,

datasets: [{

label: options.label || "Curve",

data: data,

borderColor: options.color || "#0284c7",

backgroundColor: options.fillColor || "rgba(2,132,199,0.16)",

fill: true,

tension: options.stepped ? 0 : (options.tension ?? 0.35),

stepped: !!options.stepped,

pointRadius: 6,

pointHoverRadius: 8,

pointBackgroundColor: "#ffffff",

pointBorderColor: options.color || "#0284c7",

pointBorderWidth: 2

}]

},

options: {

responsive: true,

maintainAspectRatio: false,

animation: false,

scales: {

y: { min: minVal, max: maxVal, grid: { color: "#e2e8f0" } },

x: { grid: { color: "#f1f5f9" } }

},

plugins: {

legend: { display: false },

dragData: {

round: options.round ?? 2,

showTooltip: true,

dragX: false,

onDragStart: function (e, datasetIndex, index) {

if (lockLastToZero && index === data.length - 1) return false;

return true;

},

onDrag: function (e, datasetIndex, index, value) {

let clamped = Math.max(minVal, Math.min(maxVal, value));

if (lockLastToZero && index === data.length - 1) clamped = 0;

chart.data.datasets[datasetIndex].data[index] = clamped;

return clamped;

},

onDragEnd: function (e, datasetIndex, index, value) {

const arr = chart.data.datasets[datasetIndex].data;

if (lockLastToZero && arr.length > 0) arr[arr.length - 1] = 0;

if (enforceMonotonic === "inc") {

for (let i = 1; i < arr.length; i++) {

if (arr[i] < arr[i - 1]) arr[i] = arr[i - 1];

}

} else if (enforceMonotonic === "dec") {

for (let i = 1; i < arr.length; i++) {

if (arr[i] > arr[i - 1]) arr[i] = arr[i - 1];

}

}

chart.update();

if (dotNetRef && callbackMethod) {

dotNetRef.invokeMethodAsync(callbackMethod, arr.map(Number));

}

}

}

}

}

});



curveCharts.set(canvasId, chart);

},



// 模块 2：时序监控报表（Chart.js + Luxon Time Scale + 虚线预测连接）

initTimeSeriesMonitor: function (canvasId, payload) {

const canvas = document.getElementById(canvasId);

if (!canvas || typeof Chart === "undefined") return;

destroyIfExists(monitorCharts, canvasId);



const tz = payload.timeZone || "America/Toronto";

const windowHours = payload.windowHours || 24;

const spanGapMs = payload.spanGapMs ?? (1000 * 60 * 30); // 超过 30 分钟判定为断点

const dashPattern = payload.dashPattern || [5, 5]; // 预测虚线样式 [实线长度, 空白长度]



const bgPoints = (payload.glucosePoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

const targetPoints = (payload.targetPoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

const dosePoints = (payload.doseBars || []).map(p => ({ x: p.timestampUtc, y: p.value }));



const now = luxon.DateTime.now().setZone(tz);

const datasets = [

{

label: payload.bgLabel || "BG (mmol/L)",

data: bgPoints,

borderColor: "#dc2626",

backgroundColor: "rgba(220,38,38,0.10)",

borderWidth: 2,

pointRadius: 3,

tension: 0.25,

spanGaps: true, // 允许跨断点连线，由 segment 动态控制虚实线

segment: {

borderDash: function (ctx) {

if (!ctx.p0 || !ctx.p1) return undefined;

const dt = Math.abs(ctx.p1.parsed.x - ctx.p0.parsed.x);

return dt > spanGapMs ? dashPattern : undefined;

},

borderColor: function (ctx) {

if (!ctx.p0 || !ctx.p1) return undefined;

const dt = Math.abs(ctx.p1.parsed.x - ctx.p0.parsed.x);

return dt > spanGapMs ? "rgba(220,38,38,0.55)" : "#dc2626";

}

},

yAxisID: "y"

}

];



if (targetPoints.length > 0) {

datasets.push({

label: payload.targetLabel || "Target",

data: targetPoints,

borderColor: "#0ea5e9",

borderDash:[6, 4],

borderWidth: 1.5,

pointRadius: 0,

tension: 0.25,

spanGaps: true,

yAxisID: "y"

});

}



if (dosePoints.length > 0) {

datasets.push({

type: "bar",

label: payload.doseLabel || "Dose (U)",

data: dosePoints,

backgroundColor: "rgba(37,99,235,0.45)",

barThickness: 8,

yAxisID: "yDose"

});

}



const chart = new Chart(canvas.getContext("2d"), {

type: "line",

data: { datasets: datasets },

options: {

responsive: true,

maintainAspectRatio: false,

interaction: { mode: "nearest", intersect: false },

scales: {

x: {

type: "time",

min: now.minus({ hours: windowHours }).toMillis(),

max: now.toMillis(),

time: {

zone: tz,

unit: windowHours <= 6 ? "minute" : "hour",

displayFormats: {

minute: "HH:mm",

hour: "MM-dd HH:mm"

}

},

grid: { color: "#f1f5f9" }

},

y: {

type: "linear",

position: "left",

suggestedMin: 3,

suggestedMax: 16,

title: { display: true, text: "mmol/L" },

grid: { color: "#e2e8f0" }

},

yDose: {

type: "linear",

position: "right",

suggestedMin: 0,

suggestedMax: 15,

title: { display: true, text: "Units (U)" },

grid: { drawOnChartArea: false }

}

}

}

});



monitorCharts.set(canvasId, chart);

},



setTimeWindow: function (canvasId, hours, timeZone) {

const chart = monitorCharts.get(canvasId);

if (!chart) return;

const tz = timeZone || "America/Toronto";

const now = luxon.DateTime.now().setZone(tz);

chart.options.scales.x.min = now.minus({ hours: hours }).toMillis();

chart.options.scales.x.max = now.toMillis();

chart.options.scales.x.time.zone = tz;

chart.options.scales.x.time.unit = hours <= 6 ? "minute" : "hour";

chart.update();

},



destroy: function (canvasId) {

destroyIfExists(curveCharts, canvasId);

destroyIfExists(monitorCharts, canvasId);

}

};



})();



============================================================

FILE: InsulinBridge.Core/InsulinCalculator.cs

============================================================

using System.Security.Cryptography;

using System.Text;

using System.Text.Json;



namespace InsulinBridge.Core;



public static class InsulinCalculator

{

public static InjectionCreateCommand NormalizeAndValidate(InjectionCreateCommand cmd)

{

if (!RecordTypes.IsValid(cmd.RecordType))

throw new ArgumentException($"Invalid RecordType '{cmd.RecordType}'.");

if (cmd.TimestampUtc == default)

throw new ArgumentException("TimestampUtc is required.");

var purpose = (cmd.Purpose ?? string.Empty).Trim();

if (cmd.RecordType == RecordTypes.Checkpoint)

{

if (cmd.GlucoseMmol is < 0.5 or > 35.0)

throw new ArgumentOutOfRangeException(nameof(cmd.GlucoseMmol));

return cmd with { Units = 0, CarbsGrams = 0, DurationHours = 0, Purpose = purpose };

}

if (cmd.Units is <= 0 or > 100)

throw new ArgumentOutOfRangeException(nameof(cmd.Units));

if (cmd.DurationHours is < 0 or > 24)

throw new ArgumentOutOfRangeException(nameof(cmd.DurationHours));

if (cmd.CarbsGrams is < 0 or > 500)

throw new ArgumentOutOfRangeException(nameof(cmd.CarbsGrams));

if (cmd.GlucoseMmol is < 0 or > 35)

throw new ArgumentOutOfRangeException(nameof(cmd.GlucoseMmol));

return cmd with { Purpose = purpose };

}



public static string BuildDedupeKey(string patientId, string recordType, DateTimeOffset timestampUtc, double units, double glucoseMmol)

{

if (!RecordTypes.IsValid(recordType))

throw new ArgumentException($"Invalid RecordType '{recordType}'.");

long bucket = (long)Math.Floor(timestampUtc.ToUnixTimeSeconds() / 300.0) * 300L;

string raw = $"{patientId}|{recordType}|{bucket}|{Math.Round(units, 2):F2}|{Math.Round(glucoseMmol, 1):F1}";

return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

}



public static double InterpolatePolyline(IReadOnlyList<CurvePoint> points, double x)

{

if (points.Count == 0) return 0;

if (x <= points[0].Hours) return points[0].Value;

if (x >= points[^1].Hours) return points[^1].Value;



for (int i = 0; i < points.Count - 1; i++)

{

var a = points[i];

var b = points[i + 1];

if (x >= a.Hours && x <= b.Hours)

{

double span = b.Hours - a.Hours;

if (span <= 1e-9) return b.Value;

double t = (x - a.Hours) / span;

return a.Value + (b.Value - a.Value) * t;

}

}

return points[^1].Value;

}



public static List<CurvePoint> BuildBellIobCurve(double durationHours, double peakHours, double stepHours = 0.25)

{

durationHours = Math.Clamp(durationHours, 0.5, 8.0);

peakHours = Math.Clamp(peakHours, 0.25, durationHours * 0.85);

var pts = new List<CurvePoint>();

for (double t = stepHours; t <= durationHours + 1e-9; t += stepHours)

{

double h = Math.Round(Math.Min(t, durationHours), 2);

double u = h / durationHours;

double p = Math.Clamp(peakHours / durationHours, 0.05, 0.8);

double rate = Math.Pow(u / p, 2.0) * Math.Exp(2.0 * (1.0 - u / p));

pts.Add(new CurvePoint(h, Math.Round(rate, 4)));

}

double sum = pts.Sum(p => p.Value);

if (sum > 0)

pts = pts.Select(p => p with { Value = Math.Round(p.Value / sum, 4) }).ToList();

if (pts.Count > 0)

pts[^1] = pts[^1] with { Value = 0.0 };

return pts;

}



public static List<CurvePoint> BuildDefaultIsfCurve(double baseIsf)

{

double safeBase = baseIsf > 0 ? baseIsf : 4.0;

double scale = safeBase / 4.0;

double[] bgs = [4.0, 5.0, 7.0, 9.0, 12.0, 15.0, 18.0];

double[] factors = [5.5, 5.0, 4.0, 3.0, 1.8, 1.0, 0.8];

return bgs.Zip(factors, (bg, f) => new CurvePoint(bg, Math.Round(Math.Clamp(f * scale, 0.2, 15.0), 2))).ToList();

}



public static List<CurvePoint> BuildDefaultDoseDurationCurv

在 ReportPanel.razor 的时序监控图表中添加估算 IOB 曲线，可以通过在 InsulinCalculator（复用现有的多针叠加或单针衰减逻辑）计算 15 分钟网格上的 IOB 时间序列，然后传递给 chartjs-interop.js 作为一个绑定到右侧 Y 轴（yDose / Units）的平滑折线面积图（Area Line）来展示。

以下是涉及的 3 个文件的修改方案与代码：

1. src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor
在 LoadChartAsync 中，基于 _cachedRecords（包含往前推的足够历史记录以确保窗口左边界的 IOB 不失真）以 15 分钟步长采样计算总估算 IOB，并将 iobPoints 传给 JS；同时在 KPI 栏显示当前时刻的估算 IOB。

Razor CSHTML
@* ... 保留原有 @implements / @inject ... *@

    <div class="ib-kpi-group report-kpis">
        <span>Samples: <b>@_count</b></span>
        <span>Avg BG: <b>@_avgBg.ToString("0.0")</b></span>
        <span>TIR (4.0-10.0): <b>@_tir.ToString("0.0")%</b></span>
        <span>Total Units: <b>@_totalUnits.ToString("0.0") U</b></span>
        <span>Est. IOB (Now): <b>@_currentIob.ToString("0.00") U</b></span>
        <span>TZ: <b>@Tz.CurrentTimeZoneId</b></span>
    </div>

@* ... 保留原有 canvas ... *@

@code {
    // 新增字段
    private double _currentIob;

    // ... 保留 OnInitialized / OnAfterRenderAsync / OnTzChanged / SetWindowAsync / RecalculateKpis ...

    private async Task LoadChartAsync()
    {
        var pid = UserCtx.Current.PatientId;
        var cfg = await Store.GetConfigAsync(pid);

        _lastFetchUtc = DateTimeOffset.UtcNow;
        // 多往前取 8 小时历史，确保 72H 窗口左边缘的存量 IOB 计算准确
        var fetchFromUtc = _lastFetchUtc.AddHours(-80);
        var windowCutoff72h = _lastFetchUtc.AddHours(-72);

        var allFetched = (await Store.QueryRangeAsync(pid, fetchFromUtc, _lastFetchUtc, "all", dedupe: true))
            .OrderBy(r => r.TimestampUtc)
            .ToList();

        // KPI 与 BG/Dose 展示仍只取最近 72H
        _cachedRecords = allFetched
            .Where(r => r.TimestampUtc >= windowCutoff72h)
            .ToList();

        RecalculateKpis();

        var bgList = _cachedRecords.Where(r => r.GlucoseMmol > 0).ToList();
        var bgPts = bgList
            .Select(r => new TimeSeriesPointDto(r.TimestampUtc, r.GlucoseMmol, r.RecordType, r.Purpose))
            .ToList();
        var targetPts = bgList
            .Select(r => new TimeSeriesPointDto(r.TimestampUtc, cfg.TargetGlucoseMmol))
            .ToList();
        var doseBars = _cachedRecords
            .Where(r => r.RecordType == RecordTypes.InsulinInject && r.Units > 0)
            .Select(r => new TimeSeriesPointDto(r.TimestampUtc, r.Units, r.RecordType, r.Purpose))
            .ToList();

        // ── 计算 15 分钟网格上的估算 IOB 曲线 ──
        var injections = allFetched
            .Where(r => r.RecordType == RecordTypes.InsulinInject && r.Units > 0)
            .ToList();

        var iobPts = BuildIobSeries(injections, cfg, windowCutoff72h, _lastFetchUtc, stepMinutes: 15);
        _currentIob = iobPts.Count > 0 ? iobPts[^1].Value : 0;

        await JS.InvokeVoidAsync("ibChartJs.initTimeSeriesMonitor", "ib-monitor-canvas", new
        {
            timeZone = Tz.CurrentTimeZoneId,
            windowHours = _windowHours,
            spanGapMs = 1000 * 60 * 30,
            connectGapsWithDash = true,
            dashPattern = new[] { 5, 5 },
            bgLabel = "BG (mmol/L)",
            targetLabel = $"Target ({cfg.TargetGlucoseMmol:0.0})",
            doseLabel = "Dose (U)",
            iobLabel = "Est. IOB (U)",
            glucosePoints = bgPts,
            targetPoints = targetPts,
            doseBars = doseBars,
            iobPoints = iobPts
        });

        StateHasChanged();
    }

    /// <summary>
    /// 在 [fromUtc, toUtc] 区间按固定步长（默认 15 分钟）叠加估算剩余 IOB。
    /// 若你的 InsulinCalculator 已提供 EstimateIobDetailed / 多针叠加方法，可直接替换为调用该方法。
    /// </summary>
    private static List<TimeSeriesPointDto> BuildIobSeries(
        IReadOnlyList<InjectionRecord> injections,
        CalculationConfig cfg,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int stepMinutes = 15)
    {
        var result = new List<TimeSeriesPointDto>();
        if (fromUtc >= toUtc) return result;

        // 兜底：当未传入逐针 DurationHours 时使用默认 4.0h 钟形曲线
        var fallbackCurve = InsulinCalculator.BuildBellIobCurve(4.0, 1.25, 0.25);

        for (var t = fromUtc; t <= toUtc; t = t.AddMinutes(stepMinutes))
        {
            double totalIob = 0;
            foreach (var inj in injections)
            {
                double elapsedHours = (t - inj.TimestampUtc).TotalHours;
                if (elapsedHours < 0) continue;

                double duration = inj.DurationHours > 0 ? inj.DurationHours : 4.0;
                if (elapsedHours >= duration) continue;

                // 若你已在 InsulinCalculator 中实现基于 DoseReleaseMatrix 的释放比例，可在此替换
                double curveVal = EstimateRemainingFraction(elapsedHours, duration, fallbackCurve);
                totalIob += inj.Units * curveVal;
            }

            result.Add(new TimeSeriesPointDto(t, Math.Round(totalIob, 2)));
        }

        return result;
    }

    /// <summary>
    /// 根据已归一化（总和为 1）的 15 分钟释放曲线估算 t 时刻剩余 IOB 比例（1 - 累计释放比例）。
    /// </summary>
    private static double EstimateRemainingFraction(
        double elapsedHours,
        double durationHours,
        IReadOnlyList<CurvePoint> bellRateCurve)
    {
        if (elapsedHours <= 0) return 1.0;
        if (elapsedHours >= durationHours) return 0.0;

        // 将实际持续时间归一化映射到参考曲线的时间轴
        double maxRefHours = bellRateCurve.Count > 0 ? bellRateCurve[^1].Hours : 4.0;
        double scaledElapsed = elapsedHours / durationHours * maxRefHours;

        double released = 0;
        foreach (var pt in bellRateCurve)
        {
            if (pt.Hours <= scaledElapsed)
            {
                released += pt.Value;
            }
            else
            {
                break;
            }
        }

        return Math.Clamp(1.0 - released, 0.0, 1.0);
    }

    // ... 保留 OnActivatedAsync / Dispose ...
}
2. src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js
在 initTimeSeriesMonitor 中解析 payload.iobPoints，并将其作为一条挂载在右侧 yDose 轴的紫/靛蓝色半透明填充曲线渲染出来：

JavaScript
// 在 const dosePoints = ... 之后新增：
const iobPoints = (payload.iobPoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

// ... 保留 bgPoints / targetPoints datasets ...

if (iobPoints.length > 0) {
    datasets.push({
        label: payload.iobLabel || "Est. IOB (U)",
        data: iobPoints,
        borderColor: "#7c3aed",
        backgroundColor: "rgba(124,58,237,0.12)",
        borderWidth: 2,
        pointRadius: 0,
        pointHoverRadius: 4,
        fill: true,
        tension: 0.3,
        spanGaps: true,
        yAxisID: "yDose"
    });
}
(可选) 若希望右侧 Y 轴标签更清晰，可以把 yDose.title.text 从 "Units (U)" 改为 "Units / IOB (U)"。

3. 更新 docs/ARCHITECTURE.md
将以下段落更新到 docs/ARCHITECTURE.md 的对应位置，以反映 ReportPanel.razor 与 chartjs-interop.js 中新增的估算 IOB 曲线：

Markdown
- **Visualization Pipeline**: Report charts render observed BG points (with dashed gap connections over `spanGapMs`), target BG line, bolus dose bars, and an **estimated total IOB area curve** sampled on a 15-minute grid (with an extra 8-hour historical lookback buffer to preserve left-edge accuracy). Stacked per-injection IOB areas, natural cubic-spline interpolation, predicted BG overlays, and residual indicators build on this same pipeline.
同时更新 File Path Descriptions 中的两行描述：

Markdown
./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Time-window monitoring (3H–72H), KPI bar (including live estimated IOB), 15-min estimated total IOB curve (8h lookback buffer), BG/target/dose overlays, plus planned cubic-spline BG, predicted BG, residuals, and auto-regression preview/apply.

./src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — Unified Chart.js interop: draggable parameter curves (chartjs-plugin-dragdata), Luxon time-scale monitoring (spanGaps + dashed gap segments), right-axis bolus bars & estimated IOB area curve, and cubic-spline overlays.
我想加一个估算点曲线，是估算胰岛素浓度。类似IOB,不过这次是正在消耗的胰岛素。比如IOB 上hour is 10, now is 9, 那么浓度就是 1.。。你觉得呢？

这个思路非常直观，而且在药代动力学（PK）上是完全成立的——你说的“正在消耗的胰岛素 / 胰岛素浓度”，对应的就是 IOB 的负导数（消耗速率 / 活性释放率，Active Release Rate / Consumption Rate，单位 U/h 或 U / step）。

不过有一个关键数学细节需要提前对齐：
按你举的例子（上一小时 IOB = 10 U，当前 IOB = 9 U），差值确实是 1 U；但如果你把时间粒度从 1 小时 改成 15 分钟，同样是 ΔIOB = 0.25 U，如果不按时间步长归一化（ΔIOB / Δt），切换粒度时曲线高度会跳变。

设计建议
定义与单位（推荐 U/h）

离散差分形式：
ConsumingRate
(
t
)
=
IOB
(
t
−
Δ
t
)
−
IOB
(
t
)
Δ
t
ConsumingRate(t)= 
Δt
IOB(t−Δt)−IOB(t)
​
 

连续/矩阵形式（与 ARCHITECTURE.md 中的 ActiveReleaseRate 对齐）：直接用各针在当前 15 分钟步长内的释放矩阵叠加（DoseReleaseMatrix），再折算成 U/h。

叠加性：多针注射时，各针消耗速率直接相加，和 IOB 一样满足线性叠加。

图表挂载与视觉区分

右侧独立轴或子轴：IOB 是存量（U），消耗速率是流量（U/h）。如果共用 yDose，大剂量后速率曲线会被压扁；建议单独加一个 yRate（display: false 或弱刻度，仅在 hover tooltip 显示），避免图面过载。

样式：用细虚线或点线（例如 #059669 翠绿），不要用大面积填充，否则会和紫色的 IOB 面积图糊在一起。

边界情况

刚打完针的第一个步长，如果只看 IOB(t-Δt) - IOB(t)，可能会因为离散采样把峰值削平；用释放矩阵/钟形曲线导数算出来的峰形会更贴近真实起效过程。

仅作工程可视化参考，不作为剂量决策依据。

代码落地参考
1. ReportPanel.razor（采样 + 传参）
C#
var iobPts = BuildIobSeries(injections, cfg, windowCutoff72h, _lastFetchUtc, stepMinutes: 15);
var ratePts = BuildConsumingRateSeries(iobPts, stepMinutes: 15); // U/h
_currentIob = iobPts.Count > 0 ? iobPts[^1].Value : 0;
_currentConsumingRate = ratePts.Count > 0 ? ratePts[^1].Value : 0;

await JS.InvokeVoidAsync("ibChartJs.initTimeSeriesMonitor", "ib-monitor-canvas", new
{
    // ... 保留原有字段 ...
    iobPoints = iobPts,
    consumingRatePoints = ratePts,
    consumingRateLabel = "Consuming (U/h)"
});
C#
private static List<TimeSeriesPointDto> BuildConsumingRateSeries(
    IReadOnlyList<TimeSeriesPointDto> iobSeries,
    int stepMinutes = 15)
{
    var result = new List<TimeSeriesPointDto>();
    if (iobSeries.Count == 0) return result;

    double hoursPerStep = stepMinutes / 60.0;
    for (int i = 0; i < iobSeries.Count; i++)
    {
        double ratePerHour = 0;
        if (i > 0)
        {
            double deltaIob = iobSeries[i - 1].Value - iobSeries[i].Value;
            // 仅统计消耗（忽略补针带来的瞬时跳升，或在矩阵层单独算）
            ratePerHour = deltaIob > 0 ? deltaIob / hoursPerStep : 0;
        }
        result.Add(new TimeSeriesPointDto(iobSeries[i].TimestampUtc, Math.Round(ratePerHour, 2)));
    }
    return result;
}
2. chartjs-interop.js（新增虚线/点线速率曲线 + yRate 轴）
JavaScript
const ratePoints = (payload.consumingRatePoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

if (ratePoints.length > 0) {
    datasets.push({
        label: payload.consumingRateLabel || "Consuming (U/h)",
        data: ratePoints,
        borderColor: "#059669",
        borderDash: [3, 3],
        borderWidth: 1.8,
        pointRadius: 1.5,
        pointHoverRadius: 4,
        fill: false,
        tension: 0.3,
        spanGaps: true,
        yAxisID: "yRate"
    });
}
在 options.scales 中补充：

JavaScript
yRate: {
    type: "linear",
    position: "right",
    display: false, // 避免三轴挤在一起；hover tooltip 仍会显示 U/h
    suggestedMin: 0,
    suggestedMax: 5
}
3. docs/ARCHITECTURE.md 补充说明
在 Visualization Pipeline 中补充：在 15 分钟网格上基于相邻 IOB 差分（或释放矩阵）派生消耗速率曲线（U/h），作为独立副轴叠加。

在 ReportPanel.razor 与 chartjs-interop.js 的文件说明中注明 consumingRatePoints / yRate 副轴。

下一步可以顺着这个方向继续推进：

改用 DoseReleaseMatrix 计算消耗速率

把消耗速率接入预测血糖叠加






Gemini is AI and can make mistakes.

Upgrade
这个设计非常合理，而且比把速率塞进主图双轴里更清晰：

1. **PK 语义与单位对齐**：把主图留给 `BG / Target / Dose`（以及可选的总 IOB），把下方 `110px` 的子图专用于 **Active Release / Consumption Rate（-d(IOB)/dt，单位 `U/h`）**，避免双 Y 轴叠加后量纲互相挤压。
2. **时间轴联动**：两张 Chart.js 图表共用相同的 `timeZone`、`min/max` 窗口和 hover 十字准星/交互节奏（`SetTimeWindowAsync` 同步更新两张图），切换 `3H–72H` 或时区不会错位。
3. **与现有文档一致**：`docs/ARCHITECTURE.md` 已经提到 `ActiveReleaseRate` 的多针叠加概念，拆成子图正好把这块落到 `ReportPanel` 的渲染层。

---

### 1. `src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor.css`

新增下方 `110px` 速率子图容器样式：

```css
.report-chart {
    height: 360px;
}

.report-rate-chart {
    height: 110px;
    margin-top: 8px;
}

```

---

### 2. `src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor`

在主 `<canvas>` 下方增加第二个 `<canvas id="ib-rate-canvas">`；在 `LoadChartAsync` 中同步算出 15 分钟网格上的 `ratePts`（`U/h`），并在 `SetWindowAsync` / `OnTzChanged` 中联动刷新两张图。

```razor
    <div class="ib-chart-wrap report-chart">
        <canvas id="ib-monitor-canvas"></canvas>
    </div>

    <div class="ib-chart-wrap report-rate-chart">
        <canvas id="ib-rate-canvas"></canvas>
    </div>

```

```csharp
    private double _currentRatePerHour;

    private void OnTzChanged()
    {
        _ = InvokeAsync(async () =>
        {
            await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-monitor-canvas", _windowHours, Tz.CurrentTimeZoneId);
            await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-rate-canvas", _windowHours, Tz.CurrentTimeZoneId);
            StateHasChanged();
        });
    }

    private async Task SetWindowAsync(int hours)
    {
        _windowHours = hours;
        RecalculateKpis();
        await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-monitor-canvas", hours, Tz.CurrentTimeZoneId);
        await JS.InvokeVoidAsync("ibChartJs.setTimeWindow", "ib-rate-canvas", hours, Tz.CurrentTimeZoneId);
    }

    // 在 LoadChartAsync 中，拿到 iobPts 后计算消耗速率 (-dIOB/dt, U/h)：
    var ratePts = BuildReleaseRateSeries(iobPts);
    _currentRatePerHour = ratePts.Count > 0 ? ratePts[^1].Value : 0;

    await JS.InvokeVoidAsync("ibChartJs.initRateMonitor", "ib-rate-canvas", new
    {
        timeZone = Tz.CurrentTimeZoneId,
        windowHours = _windowHours,
        rateLabel = "Active Release (-dIOB/dt, U/h)",
        ratePoints = ratePts
    });

    private static List<TimeSeriesPointDto> BuildReleaseRateSeries(IReadOnlyList<TimeSeriesPointDto> iobSeries)
    {
        var rates = new List<TimeSeriesPointDto>(iobSeries.Count);
        for (int i = 0; i < iobSeries.Count; i++)
        {
            if (i == 0)
            {
                rates.Add(new TimeSeriesPointDto(iobSeries[i].TimestampUtc, 0));
                continue;
            }

            var prev = iobSeries[i - 1];
            var curr = iobSeries[i];
            double dtHours = (curr.TimestampUtc - prev.TimestampUtc).TotalHours;
            double ratePerHour = dtHours > 1e-6
                ? Math.Max(0, (prev.Value - curr.Value) / dtHours)
                : 0;

            rates.Add(new TimeSeriesPointDto(curr.TimestampUtc, Math.Round(ratePerHour, 3)));
        }
        return rates;
    }

```

> 说明：用 `Math.Max(0, (prev.Value - curr.Value) / dtHours)` 做差分近似时，如果新打了一针导致 `IOB` 跳升，`prev - curr` 会为负，截断为 `0` 避免出现负消耗尖峰；若后续改用逐针释放矩阵直接累加 `ActiveReleaseRate`，新针的释放速率会自然从 0 爬升到峰值，物理上更干净。

---

### 3. `src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js`

新增 `initRateMonitor`（同样存入 `monitorCharts`，这样 `setTimeWindow` 和 `destroy` 都能自动复用）：

```javascript
        initRateMonitor: function (canvasId, payload) {
            const canvas = document.getElementById(canvasId);
            if (!canvas || typeof Chart === "undefined") return;
            destroyIfExists(monitorCharts, canvasId);

            const tz = payload.timeZone || "America/Toronto";
            const windowHours = payload.windowHours || 24;
            const now = luxon.DateTime.now().setZone(tz);
            const ratePoints = (payload.ratePoints || []).map(p => ({ x: p.timestampUtc, y: p.value }));

            const chart = new Chart(canvas.getContext("2d"), {
                type: "line",
                data: {
                    datasets: [{
                        label: payload.rateLabel || "Active Release (U/h)",
                        data: ratePoints,
                        borderColor: "#0d9488",
                        backgroundColor: "rgba(13,148,136,0.16)",
                        borderWidth: 1.75,
                        pointRadius: 0,
                        pointHoverRadius: 3,
                        fill: true,
                        tension: 0.25,
                        spanGaps: true
                    }]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    interaction: { mode: "nearest", intersect: false },
                    plugins: {
                        legend: { display: true, position: "top", labels: { boxWidth: 12 } }
                    },
                    scales: {
                        x: {
                            type: "time",
                            min: now.minus({ hours: windowHours }).toMillis(),
                            max: now.toMillis(),
                            time: {
                                zone: tz,
                                unit: windowHours <= 6 ? "minute" : "hour",
                                displayFormats: { minute: "HH:mm", hour: "MM-dd HH:mm" }
                            },
                            grid: { color: "#f1f5f9" }
                        },
                        y: {
                            type: "linear",
                            position: "right",
                            suggestedMin: 0,
                            suggestedMax: 3,
                            ticks: { maxTicksLimit: 3 },
                            title: { display: true, text: "U/h" },
                            grid: { color: "#e2e8f0" }
                        }
                    }
                }
            });

            monitorCharts.set(canvasId, chart);
        },

```

---

### 4. 更新 `docs/ARCHITECTURE.md`

```markdown
- **Visualization Pipeline**: Report charts render observed BG points (with dashed gap connections over `spanGapMs`), target BG line, bolus dose bars, and an estimated total IOB area curve on the primary monitor, paired with a synchronized `110px` secondary chart below for estimated active release / consumption rate (`-d(IOB)/dt`, `U/h`). Stacked per-injection IOB areas, natural cubic-spline interpolation, predicted BG overlays, and residual indicators build on this same pipeline.

```

```markdown
./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Time-window monitoring (3H–72H), KPI bar (including live estimated IOB and release rate), primary BG/target/dose/IOB monitor, synchronized 110px active release rate (`U/h`) sub-chart, plus planned cubic-spline BG, predicted BG, residuals, and auto-regression preview/apply.

./src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — Unified Chart.js interop: draggable parameter curves (chartjs-plugin-dragdata), Luxon time-scale monitoring (spanGaps + dashed gap segments), right-axis bolus bars & IOB area curve, synchronized `initRateMonitor` sub-chart, and cubic-spline overlays.

```



给我一个html 关于knowledge的，我的系统加一个tab. 药代动力学
等等。。


这个 `Knowledge`（药代动力学知识库）Tab 很适合做成一个自包含的独立 HTML 页面（也可以直接丢进 `wwwroot/` 或作为 Blazor 里的静态/iframe 面板先跑通），同时把你前面讨论过的几个核心概念串起来：

* **IOB（存量） vs Active Release Rate（活性释放/吸收速率，`U/h`）**
* **逐针释放矩阵（`1U × 15-min`）叠加**，避免新补针时 `-d(IOB)/dt` 出现负消耗尖峰
* **主副图交互演示**（上方 BG / Target / Dose 柱，下方 `110px` 速率副图 + 悬停时间线同步）
* **中英双语切换（`zh` / `en`）**，对齐你系统里的 `LocalizationService` 风格

下面直接给一份单文件 `knowledge-pk.html`：

```html
<!DOCTYPE html>
<html lang="zh">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>InsulinBridge — PK Knowledge Tab</title>
  <style>
    :root {
      --bg: #f8fafc;
      --card: #ffffff;
      --text: #0f172a;
      --muted: #475569;
      --border: #e2e8f0;
      --accent: #0284c7;
      --accent-soft: rgba(2, 132, 199, 0.10);
      --purple: #7c3aed;
      --red: #dc2626;
      --code-bg: #0f172a;
      --code-fg: #e2e8f0;
    }

    * { box-sizing: border-box; }
    body {
      margin: 0;
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "PingFang SC", "Noto Sans CJK SC", sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.6;
    }

    .wrap {
      max-width: 1120px;
      margin: 0 auto;
      padding: 20px;
    }

    .topbar {
      display: flex;
      justify-content: space-between;
      align-items: center;
      flex-wrap: wrap;
      gap: 12px;
      margin-bottom: 16px;
    }

    .topbar h1 {
      margin: 0;
      font-size: 20px;
      font-weight: 700;
    }

    .controls {
      display: flex;
      gap: 8px;
      flex-wrap: wrap;
    }

    .btn {
      border: 1px solid var(--border);
      background: var(--card);
      color: var(--text);
      padding: 6px 12px;
      border-radius: 8px;
      cursor: pointer;
      font-size: 13px;
    }

    .btn.active {
      background: var(--accent);
      border-color: var(--accent);
      color: #fff;
    }

    .tabs {
      display: flex;
      gap: 8px;
      border-bottom: 1px solid var(--border);
      padding-bottom: 10px;
      margin-bottom: 16px;
      flex-wrap: wrap;
    }

    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(300px, 1fr));
      gap: 14px;
      margin-bottom: 16px;
    }

    .card {
      background: var(--card);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 16px;
    }

    .card h2, .card h3 {
      margin: 0 0 8px 0;
      font-size: 15px;
    }

    .muted {
      color: var(--muted);
      font-size: 13px;
    }

    .callout {
      border-left: 4px solid var(--accent);
      background: var(--accent-soft);
      padding: 10px 12px;
      border-radius: 0 8px 8px 0;
      font-size: 13px;
      margin-top: 10px;
    }

    .callout.warn {
      border-left-color: var(--purple);
      background: rgba(124, 58, 237, 0.08);
    }

    .sim-bar {
      display: flex;
      gap: 16px;
      align-items: center;
      flex-wrap: wrap;
      margin-bottom: 12px;
      font-size: 13px;
    }

    .sim-bar label {
      display: flex;
      align-items: center;
      gap: 6px;
    }

    .chart-box {
      position: relative;
      width: 100%;
      border: 1px solid var(--border);
      border-radius: 10px;
      background: #fff;
      overflow: hidden;
    }

    .chart-main { height: 220px; }
    .chart-sub  { height: 110px; border-top: 1px dashed var(--border); }

    canvas {
      display: block;
      width: 100%;
      height: 100%;
    }

    .sync-readout {
      display: flex;
      justify-content: space-between;
      flex-wrap: wrap;
      gap: 8px;
      font-size: 12px;
      color: var(--muted);
      margin-top: 8px;
    }

    pre {
      margin: 8px 0 0;
      padding: 12px;
      border-radius: 8px;
      background: var(--code-bg);
      color: var(--code-fg);
      font-size: 12px;
      overflow-x: auto;
    }

    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 13px;
    }

    th, td {
      border-bottom: 1px solid var(--border);
      padding: 8px;
      text-align: left;
      vertical-align: top;
    }

    .hidden { display: none; }
  </style>
</head>
<body>
  <div class="wrap">
    <div class="topbar">
      <div>
        <h1 id="t-title">药代动力学知识库 (PK Knowledge)</h1>
        <div class="muted" id="t-subtitle">IOB 存量、Active Release Rate 矩阵叠加、残差与主副图联动说明</div>
      </div>
      <div class="controls">
        <button class="btn active" id="lang-zh" onclick="setLang('zh')">中文</button>
        <button class="btn" id="lang-en" onclick="setLang('en')">EN</button>
      </div>
    </div>

    <div class="tabs">
      <button class="btn active" data-tab="concepts" onclick="switchTab('concepts')" id="tab-concepts">核心概念</button>
      <button class="btn" data-tab="simulator" onclick="switchTab('simulator')" id="tab-simulator">双图联动沙盘</button>
      <button class="btn" data-tab="matrix" onclick="switchTab('matrix')" id="tab-matrix">释放矩阵与契约</button>
    </div>

    <!-- Tab 1: 核心概念 -->
    <section id="pane-concepts">
      <div class="grid">
        <div class="card">
          <h2 id="c1-title">1. IOB（存量）与消耗/释放速率</h2>
          <p class="muted" id="c1-body">
            <b>IOB (Insulin on Board)</b> 是当前体内尚未释放/尚未代谢完毕的胰岛素存量（单位 <code>U</code>）。
            你在报表里关心的“正在起效的胰岛素浓度/强度”，对应的是多针叠加后的 <b>Active Release Rate</b>（单位 <code>U/h</code>）。
          </p>
          <div class="callout" id="c1-note">
            经验法则：IOB 回答“还剩多少药”；Active Release Rate 回答“此刻正以多快的速度在起效”。
          </div>
        </div>

        <div class="card">
          <h2 id="c2-title">2. 为什么不用负导数截断？</h2>
          <p class="muted" id="c2-body">
            对总 IOB 做差分 <code>Math.max(0, (prev - curr) / dt)</code> 时，一旦新打一针导致 IOB 跳升，<code>prev - curr &lt; 0</code> 会被截断成 0，丢失补针后的爬升段。
            改为<b>逐针释放矩阵累加</b>后，新针从 0 自然爬升到峰值，物理上更干净。
          </p>
          <div class="callout warn" id="c2-note">
            注意：多针叠加时，表观消除速率与释放矩阵累加在无新针跳升的平稳段接近，但非等同。
          </div>
        </div>

        <div class="card">
          <h2 id="c3-title">3. 为什么拆成 110px 副图？</h2>
          <p class="muted" id="c3-body">
            主图保留 BG、Target、Dose 柱状图与可选 IOB 线；下方 <code>110px</code> 副图专门画 <code>U/h</code> 速率曲线，避免双 Y 轴互相遮挡，并通过共享时间轴与悬停同步对齐。
          </p>
        </div>
      </div>
    </section>

    <!-- Tab 2: 双图联动沙盘 -->
    <section id="pane-simulator" class="hidden">
      <div class="card">
        <div class="sim-bar">
          <label>
            <span id="lbl-dose1">首针 (t=0h):</span>
            <input id="dose1" type="range" min="1" max="12" step="0.5" value="6" oninput="renderSim()" />
            <b id="dose1-val">6.0 U</b>
          </label>
          <label>
            <span id="lbl-dose2">补针 (t=1.5h):</span>
            <input id="dose2" type="range" min="0" max="10" step="0.5" value="4" oninput="renderSim()" />
            <b id="dose2-val">4.0 U</b>
          </label>
          <label>
            <span id="lbl-dur">作用时长:</span>
            <input id="dur" type="range" min="3" max="6" step="0.5" value="4" oninput="renderSim()" />
            <b id="dur-val">4.0 h</b>
          </label>
        </div>

        <div class="chart-box">
          <div class="chart-main">
            <canvas id="canvas-top"></canvas>
          </div>
          <div class="chart-sub">
            <canvas id="canvas-sub"></canvas>
          </div>
        </div>

        <div class="sync-readout">
          <span id="hover-time">Time: --</span>
          <span id="hover-iob">IOB: -- U</span>
          <span id="hover-rate">Active Release Rate: -- U/h</span>
        </div>
      </div>
    </section>

    <!-- Tab 3: 释放矩阵与契约 -->
    <section id="pane-matrix" class="hidden">
      <div class="card">
        <h3 id="m-title">1U × 15-Min Release Matrix 叠加约定</h3>
        <table>
          <thead>
            <tr>
              <th>Field / Concept</th>
              <th>Unit</th>
              <th>Role in ReportPanel</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <td><code>RemainingIob</code></td>
              <td><code>U</code></td>
              <td>主图可选叠加或 KPI 展示；计算时建议带 8h 历史回看缓冲。</td>
            </tr>
            <tr>
              <td><code>ActiveReleaseRate</code></td>
              <td><code>U/h</code></td>
              <td>下方 <code>110px</code> 副图主曲线，逐针矩阵累加，避免负导数尖峰。</td>
            </tr>
            <tr>
              <td><code>Residual</code></td>
              <td><code>mmol/L</code></td>
              <td><code>PredictedBg - ObservedBg</code>，用于回归预览与审计。</td>
            </tr>
          </tbody>
        </table>
        <pre>// C# 侧建议传入的 Payload 契约示例
record MonitorSeriesPayload(
    string TimeZone,
    int WindowHours,
    IReadOnlyList&lt;TimeSeriesPointDto&gt; GlucosePoints,
    IReadOnlyList&lt;TimeSeriesPointDto&gt; TargetPoints,
    IReadOnlyList&lt;TimeSeriesPointDto&gt; DoseBars,
    IReadOnlyList&lt;TimeSeriesPointDto&gt; IobPoints,
    IReadOnlyList&lt;TimeSeriesPointDto&gt; ActivityRatePoints
);</pre>
      </div>
    </section>
  </div>

  <script>
    const i18n = {
      zh: {
        title: "药代动力学知识库 (PK Knowledge)",
        subtitle: "IOB 存量、Active Release Rate 矩阵叠加、残差与主副图联动说明",
        tabConcepts: "核心概念",
        tabSim: "双图联动沙盘",
        tabMatrix: "释放矩阵与契约",
        lblDose1: "首针 (t=0h):",
        lblDose2: "补针 (t=1.5h):",
        lblDur: "作用时长:"
      },
      en: {
        title: "Pharmacokinetics Knowledge (PK Tab)",
        subtitle: "IOB stock, Active Release Rate matrix superposition, residuals & synced charts",
        tabConcepts: "Core Concepts",
        tabSim: "Synced Sandbox",
        tabMatrix: "Matrix & Contract",
        lblDose1: "Bolus 1 (t=0h):",
        lblDose2: "Bolus 2 (t=1.5h):",
        lblDur: "Duration:"
      }
    };

    let currentLang = "zh";
    let hoverHour = null;
    let simSeries = [];

    function setLang(lang) {
      currentLang = lang;
      document.getElementById("lang-zh").classList.toggle("active", lang === "zh");
      document.getElementById("lang-en").classList.toggle("active", lang === "en");
      const d = i18n[lang];
      document.getElementById("t-title").textContent = d.title;
      document.getElementById("t-subtitle").textContent = d.subtitle;
      document.getElementById("tab-concepts").textContent = d.tabConcepts;
      document.getElementById("tab-simulator").textContent = d.tabSim;
      document.getElementById("tab-matrix").textContent = d.tabMatrix;
      document.getElementById("lbl-dose1").textContent = d.lblDose1;
      document.getElementById("lbl-dose2").textContent = d.lblDose2;
      document.getElementById("lbl-dur").textContent = d.lblDur;
    }

    function switchTab(tab) {
      document.querySelectorAll(".tabs .btn").forEach(b => b.classList.toggle("active", b.dataset.tab === tab));
      document.getElementById("pane-concepts").classList.toggle("hidden", tab !== "concepts");
      document.getElementById("pane-simulator").classList.toggle("hidden", tab !== "simulator");
      document.getElementById("pane-matrix").classList.toggle("hidden", tab !== "matrix");
      if (tab === "simulator") renderSim();
    }

    function bolusKernel(elapsed, duration) {
      if (elapsed <= 0 || elapsed >= duration) return { iobFrac: 0, ratePerHour: 0 };
      const peak = Math.min(1.25, duration * 0.35);
      const u = elapsed / duration;
      const p = peak / duration;
      const bell = Math.pow(u / p, 2) * Math.exp(2 * (1 - u / p));
      // 近似归一化系数，便于沙盘直观观察
      const norm = 2.0 / duration;
      const ratePerHour = bell * norm;
      const iobFrac = Math.max(0, Math.min(1, Math.pow(1 - u, 1.65)));
      return { iobFrac, ratePerHour };
    }

    function renderSim() {
      const d1 = parseFloat(document.getElementById("dose1").value);
      const d2 = parseFloat(document.getElementById("dose2").value);
      const dur = parseFloat(document.getElementById("dur").value);

      document.getElementById("dose1-val").textContent = d1.toFixed(1) + " U";
      document.getElementById("dose2-val").textContent = d2.toFixed(1) + " U";
      document.getElementById("dur-val").textContent = dur.toFixed(1) + " h";

      const stepH = 0.25; // 15 min
      const maxH = 8.0;
      simSeries = [];
      for (let t = 0; t <= maxH + 1e-9; t += stepH) {
        const k1 = bolusKernel(t - 0.0, dur);
        const k2 = d2 > 0 ? bolusKernel(t - 1.5, dur) : { iobFrac: 0, ratePerHour: 0 };
        const iob = d1 * k1.iobFrac + d2 * k2.iobFrac;
        const rate = d1 * k1.ratePerHour + d2 * k2.ratePerHour;
        simSeries.push({ t: +t.toFixed(2), iob, rate });
      }
      drawSyncedCanvases();
    }

    function drawSyncedCanvases() {
      const top = document.getElementById("canvas-top");
      const sub = document.getElementById("canvas-sub");
      const dpr = window.devicePixelRatio || 1;

      [top, sub].forEach(c => {
        const rect = c.getBoundingClientRect();
        c.width = Math.max(300, Math.floor(rect.width * dpr));
        c.height = Math.max(80, Math.floor(rect.height * dpr));
      });

      const pad = { left: 48, right: 16, top: 14, bottom: 22 };
      const maxH = 8.0;
      const maxIob = Math.max(6, ...simSeries.map(p => p.iob)) * 1.15;
      const maxRate = Math.max(1.5, ...simSeries.map(p => p.rate)) * 1.2;

      function drawOne(canvas, values, maxY, strokeColor, fillColor, yLabel, isSub) {
        const ctx = canvas.getContext("2d");
        const w = canvas.width;
        const h = canvas.height;
        ctx.clearRect(0, 0, w, h);

        const plotW = w - (pad.left + pad.right) * dpr;
        const plotH = h - (pad.top + pad.bottom) * dpr;
        const ox = pad.left * dpr;
        const oy = pad.top * dpr;

        // 网格与坐标轴
        ctx.strokeStyle = "#e2e8f0";
        ctx.lineWidth = 1 * dpr;
        ctx.beginPath();
        ctx.moveTo(ox, oy);
        ctx.lineTo(ox, oy + plotH);
        ctx.lineTo(ox + plotW, oy + plotH);
        ctx.stroke();

        // 曲线
        ctx.beginPath();
        simSeries.forEach((pt, idx) => {
          const x = ox + (pt.t / maxH) * plotW;
          const y = oy + plotH - (values[idx] / maxY) * plotH;
          if (idx === 0) ctx.moveTo(x, y);
          else ctx.lineTo(x, y);
        });
        ctx.strokeStyle = strokeColor;
        ctx.lineWidth = 2 * dpr;
        ctx.stroke();

        ctx.lineTo(ox + plotW, oy + plotH);
        ctx.lineTo(ox, oy + plotH);
        ctx.closePath();
        ctx.fillStyle = fillColor;
        ctx.fill();

        // 标签
        ctx.fillStyle = "#475569";
        ctx.font = `${11 * dpr}px sans-serif`;
        ctx.fillText(yLabel, 6 * dpr, oy + 10 * dpr);
        if (!isSub) {
          for (let hr = 0; hr <= 8; hr += 2) {
            const x = ox + (hr / maxH) * plotW;
            ctx.fillText(`${hr}h`, x - 6 * dpr, oy + plotH + 16 * dpr);
          }
        }

        // 同步垂直参考线
        if (hoverHour !== null) {
          const hx = ox + (hoverHour / maxH) * plotW;
          ctx.save();
          ctx.setLineDash([4 * dpr, 4 * dpr]);
          ctx.strokeStyle = "#64748b";
          ctx.lineWidth = 1.2 * dpr;
          ctx.beginPath();
          ctx.moveTo(hx, oy);
          ctx.lineTo(hx, oy + plotH);
          ctx.stroke();
          ctx.restore();
        }
      }

      drawOne(top, simSeries.map(p => p.iob), maxIob, "#0284c7", "rgba(2,132,199,0.14)", "IOB (U)", false);
      drawOne(sub, simSeries.map(p => p.rate), maxRate, "#7c3aed", "rgba(124,58,237,0.16)", "U/h", true);
    }

    function bindHoverSync(canvas) {
      canvas.addEventListener("mousemove", (e) => {
        if (!simSeries.length) return;
        const rect = canvas.getBoundingClientRect();
        const padLeft = 48;
        const padRight = 16;
        const ratio = (e.clientX - rect.left - padLeft) / Math.max(1, rect.width - padLeft - padRight);
        const clamped = Math.max(0, Math.min(1, ratio));
        const hr = clamped * 8.0;

        let best = simSeries[0];
        let bestDiff = Infinity;
        for (const p of simSeries) {
          const diff = Math.abs(p.t - hr);
          if (diff < bestDiff) { bestDiff = diff; best = p; }
        }
        hoverHour = best.t;
        document.getElementById("hover-time").textContent = `Time: +${best.t.toFixed(2)}h`;
        document.getElementById("hover-iob").textContent = `IOB: ${best.iob.toFixed(2)} U`;
        document.getElementById("hover-rate").textContent = `Active Release Rate: ${best.rate.toFixed(2)} U/h`;
        drawSyncedCanvases();
      });

      canvas.addEventListener("mouseleave", () => {
        hoverHour = null;
        document.getElementById("hover-time").textContent = "Time: --";
        document.getElementById("hover-iob").textContent = "IOB: -- U";
        document.getElementById("hover-rate").textContent = "Active Release Rate: -- U/h";
        drawSyncedCanvases();
      });
    }

    window.addEventListener("DOMContentLoaded", () => {
      bindHoverSync(document.getElementById("canvas-top"));
      bindHoverSync(document.getElementById("canvas-sub"));
      window.addEventListener("resize", () => {
        if (!document.getElementById("pane-simulator").classList.contains("hidden")) {
          drawSyncedCanvases();
        }
      });
    });
  </script>
</body>
</html>

```

如果准备接入 Blazor 的 `MainLayout.razor` / `Home.razor`，最省事的做法是先放成 `wwwroot/knowledge-pk.html` 做 Tab 跳转或内嵌，等文案和公式稳定后再拆成 `KnowledgePanel.razor` 复用 `LocalizationService`。

