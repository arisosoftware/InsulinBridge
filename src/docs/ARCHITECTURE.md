InsulinBridge System Architecture


Overview

InsulinBridge is a layered .NET Blazor Web App structured into four distinct boundaries:
1. Domain & Storage Layer (InsulinBridge.Core): Contains zero UI dependencies. InsulinCalculator provides deterministic math for deduplication keys, active Insulin-on-Board (IOB) decay curves, and merged bolus dose calculations. SqliteLogStore implements IInjectionStore using SQLite in Write-Ahead Logging (WAL) mode for concurrent read/write safety and precomputed daily metric caching.
2. Presentation & Host Layer (InsulinBridge.Blazor): Program.cs configures dependency injection and exposes Minimal API endpoints (/export, /import, /events, /summary). App.razor and Routes.razor bootstrap the application into MainLayout.razor, which hosts global KPIs and navigation. Home.razor orchestrates the four domain panels (Calc, Injections, Report, Settings) alongside shared UI widgets (IobHoverBadge, DailySummaryBar).
3. Application Services (InsulinBridge.Blazor/Services): ServerEventBus acts as an in-process pub/sub broker bridging UI mutations to real-time KPI updates and Server-Sent Events (SSE). LocalizationService provides runtime bilingual switching (zh/en) from a flat CSV dictionary, while TabulatorInterop encapsulates IJSRuntime lifecycle management for data grids.
4. Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot): Isolates browser-specific DOM behaviors, including datetime-local input synchronization, clipboard timestamp parsing, and Tabulator 6.x instance management.

Directory Tree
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
    │   │   │   └── InjectionPanel.razor
    │   │   ├── Calc/
    │   │   │   └── CalcPanel.razor
    │   │   ├── Report/
    │   │   │   └── ReportPanel.razor
    │   │   └── Settings/
    │   │       └── SettingsPanel.razor
    │   ├── Services/
    │   │   ├── LocalizationService.cs
    │   │   ├── ServerEventBus.cs
    │   │   └── TabulatorInterop.cs
    │   └── wwwroot/
    │       ├── i18n/
    │       │   └── lang.csv
    │       ├── js/
    │       │   ├── datetime-interop.js
    │       │   └── tabulator-interop.js
    │       └── css/
    │           └── app.css
    └── InsulinBridge.TestConsole/

File Path Descriptions


Domain & Storage Layer (InsulinBridge.Core)

• ./src/InsulinBridge.Core/Models.cs — Domain entities: InjectionRecord, RecordTypes, DailySummary, IobDetailItem, CalculationConfig
• ./src/InsulinBridge.Core/IInjectionStore.cs — Storage contract: CRUD, QueryRange(recordType), GetOrComputeDailySummary/Recompute
• ./src/InsulinBridge.Core/InsulinCalculator.cs — Pure math engine: BuildDedupeKey, EstimateIobDetailed, CalculateMergedDose
• ./src/InsulinBridge.Core/SqliteLogStore.cs — SQLite persistence (Injections + DailySummaries tables, WAL mode)

Presentation & Host Layer (InsulinBridge.Blazor)

• ./src/InsulinBridge.Blazor/Program.cs — App entry point, DI container, Minimal APIs (/export, /import, /events, /summary)
• ./src/InsulinBridge.Blazor/App.razor — Root HTML document shell, HeadOutlet, global CSS/JS asset links
• ./src/InsulinBridge.Blazor/_Imports.razor — Shared @using namespaces across all Razor components
• ./src/InsulinBridge.Blazor/Components/Routes.razor — Blazor router & fallback handling
• ./src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor — App shell: top KPI header (IOB hint), language toggle, tab navigation
• ./src/InsulinBridge.Blazor/Components/Pages/Home.razor — Primary workspace composing Calc, Injections, Report, and Settings
• ./src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor — Reusable IOB tooltip/popover displaying active insulin decay details
• ./src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor — Date stepper (Prev/Next day) + cached daily summary metrics
• ./src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor — Entry form (2-col grid, paste-parse datetime) + Tabulator grid + Import/Export
• ./src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor — Merged bolus dose calculator with live IOB deduction
• ./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Date range analytics (TIR, Avg BG), Canvas dual-axis chart, report export
• ./src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — System parameter persistence (ISF, ICR, DIA, target) + SSE state broadcast

Application Services (InsulinBridge.Blazor/Services)

• ./src/InsulinBridge.Blazor/Services/LocalizationService.cs — CSV-backed i18n provider (CurrentLang state + change notifications)
• ./src/InsulinBridge.Blazor/Services/ServerEventBus.cs — In-process pub/sub event bus bridging component updates & SSE streams
• ./src/InsulinBridge.Blazor/Services/TabulatorInterop.cs — Scoped IJSRuntime wrapper managing Tabulator 6.x lifecycle & callbacks

Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot)

• ./src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv — Bilingual dictionary (key,zh,en)
• ./src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js — Native datetime-local DOM sync, blur() triggers, clipboard time parser
• ./src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js — Tabulator 6.x initialization, column definitions, DotNetObjectReference hooks
• ./src/InsulinBridge.Blazor/wwwroot/css/app.css — 2-column form grid, full-width textarea rules, IOB tooltip styles

Verification Layer (InsulinBridge.TestConsole)

• ./src/InsulinBridge.TestConsole/ — Standalone CLI harness for calculator math & SQLite store verification





ARCHITECTURE.md

InsulinBridge System Architecture


Overview

InsulinBridge is a layered .NET Blazor Web App structured into four distinct boundaries:
1. Domain & Storage Layer (InsulinBridge.Core): Contains zero UI dependencies. InsulinCalculator provides deterministic math for deduplication keys, active Insulin-on-Board (IOB) decay curves, and merged bolus dose calculations. SqliteLogStore implements IInjectionStore using SQLite in Write-Ahead Logging (WAL) mode for concurrent read/write safety and precomputed daily metric caching.
2. Presentation & Host Layer (InsulinBridge.Blazor): Program.cs configures dependency injection and exposes Minimal API endpoints (/export, /import, /events, /summary). App.razor and Routes.razor bootstrap the application into MainLayout.razor, which hosts global KPIs and navigation. Home.razor orchestrates the four domain panels (Calc, Injections, Report, Settings) alongside shared UI widgets (IobHoverBadge, DailySummaryBar).
3. Application Services (InsulinBridge.Blazor/Services): ServerEventBus acts as an in-process pub/sub broker bridging UI mutations to real-time KPI updates and Server-Sent Events (SSE). LocalizationService provides runtime bilingual switching (zh/en) from a flat CSV dictionary, while TabulatorInterop encapsulates IJSRuntime lifecycle management for data grids.
4. Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot): Isolates browser-specific DOM behaviors, including datetime-local input synchronization, clipboard timestamp parsing, and Tabulator 6.x instance management.

Project Structure


Domain & Storage Layer (InsulinBridge.Core)

• ./src/InsulinBridge.Core/Models.cs — Domain entities: InjectionRecord, RecordTypes, DailySummary, IobDetailItem, CalculationConfig
• ./src/InsulinBridge.Core/IInjectionStore.cs — Storage contract: CRUD, QueryRange(recordType), GetOrComputeDailySummary/Recompute
• ./src/InsulinBridge.Core/InsulinCalculator.cs — Pure math engine: BuildDedupeKey, EstimateIobDetailed, CalculateMergedDose
• ./src/InsulinBridge.Core/SqliteLogStore.cs — SQLite persistence (Injections + DailySummaries tables, WAL mode)

Presentation & Host Layer (InsulinBridge.Blazor)

• ./src/InsulinBridge.Blazor/Program.cs — App entry point, DI container, Minimal APIs (/export, /import, /events, /summary)
• ./src/InsulinBridge.Blazor/App.razor — Root HTML document shell, HeadOutlet, global CSS/JS asset links
• ./src/InsulinBridge.Blazor/_Imports.razor — Shared @using namespaces across all Razor components
• ./src/InsulinBridge.Blazor/Components/Routes.razor — Blazor router & fallback handling
• ./src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor — App shell: top KPI header (IOB hint), language toggle, tab navigation
• ./src/InsulinBridge.Blazor/Components/Pages/Home.razor — Primary workspace composing Calc, Injections, Report, and Settings
• ./src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor — Reusable IOB tooltip/popover displaying active insulin decay details
• ./src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor — Date stepper (Prev/Next day) + cached daily summary metrics
• ./src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor — Entry form (2-col grid, paste-parse datetime) + Tabulator grid + Import/Export
• ./src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor — Merged bolus dose calculator with live IOB deduction
• ./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Date range analytics (TIR, Avg BG), Canvas dual-axis chart, report export
• ./src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — System parameter persistence (ISF, ICR, DIA, target) + SSE state broadcast

Application Services (InsulinBridge.Blazor/Services)

• ./src/InsulinBridge.Blazor/Services/LocalizationService.cs — CSV-backed i18n provider (CurrentLang state + change notifications)
• ./src/InsulinBridge.Blazor/Services/ServerEventBus.cs — In-process pub/sub event bus bridging component updates & SSE streams
• ./src/InsulinBridge.Blazor/Services/TabulatorInterop.cs — Scoped IJSRuntime wrapper managing Tabulator 6.x lifecycle & callbacks

Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot)

• ./src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv — Bilingual dictionary (key,zh,en)
• ./src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js — Native datetime-local DOM sync, blur() triggers, clipboard time parser
• ./src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js — Tabulator 6.x initialization, column definitions, DotNetObjectReference hooks
• ./src/InsulinBridge.Blazor/wwwroot/css/app.css — 2-column form grid, full-width textarea rules, IOB tooltip styles

Verification Layer (InsulinBridge.TestConsole)

• ./src/InsulinBridge.TestConsole/ — Standalone CLI harness for calculator math & SQLite store verification
If you'd like, I can also:
Add a Mermaid data-flow diagram directly into ARCHITECTURE.md showing how events move from UI inputs to SQLite and SSEGenerate a Bash verification script to check which of these files are present or missing in your workspace
Try without personalization

Provide a clean copy-pasteable ARCHITECTURE.md without the [Verified] tags?

give me tree in this markdown in the end have each files/path desc

Here is a clean, copy-pasteable ARCHITECTURE.md containing the system overview, the directory tree, and the complete flat file path list with descriptions at the end:
ARCHITECTURE.md

InsulinBridge System Architecture


Overview

InsulinBridge is a layered .NET Blazor Web App structured into four distinct boundaries:
1. Domain & Storage Layer (InsulinBridge.Core): Contains zero UI dependencies. InsulinCalculator provides deterministic math for deduplication keys, active Insulin-on-Board (IOB) decay curves, and merged bolus dose calculations. SqliteLogStore implements IInjectionStore using SQLite in Write-Ahead Logging (WAL) mode for concurrent read/write safety and precomputed daily metric caching.
2. Presentation & Host Layer (InsulinBridge.Blazor): Program.cs configures dependency injection and exposes Minimal API endpoints (/export, /import, /events, /summary). App.razor and Routes.razor bootstrap the application into MainLayout.razor, which hosts global KPIs and navigation. Home.razor orchestrates the four domain panels (Calc, Injections, Report, Settings) alongside shared UI widgets (IobHoverBadge, DailySummaryBar).
3. Application Services (InsulinBridge.Blazor/Services): ServerEventBus acts as an in-process pub/sub broker bridging UI mutations to real-time KPI updates and Server-Sent Events (SSE). LocalizationService provides runtime bilingual switching (zh/en) from a flat CSV dictionary, while TabulatorInterop encapsulates IJSRuntime lifecycle management for data grids.
4. Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot): Isolates browser-specific DOM behaviors, including datetime-local input synchronization, clipboard timestamp parsing, and Tabulator 6.x instance management.

Directory Tree

Hide Code
Download diagram SVG
ASCII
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
    │   │   │   └── InjectionPanel.razor
    │   │   ├── Calc/
    │   │   │   └── CalcPanel.razor
    │   │   ├── Report/
    │   │   │   └── ReportPanel.razor
    │   │   └── Settings/
    │   │       └── SettingsPanel.razor
    │   ├── Services/
    │   │   ├── LocalizationService.cs
    │   │   ├── ServerEventBus.cs
    │   │   └── TabulatorInterop.cs
    │   └── wwwroot/
    │       ├── i18n/
    │       │   └── lang.csv
    │       ├── js/
    │       │   ├── datetime-interop.js
    │       │   └── tabulator-interop.js
    │       └── css/
    │           └── app.css
    └── InsulinBridge.TestConsole/
Use code with caution.

File Path Descriptions


Domain & Storage Layer (InsulinBridge.Core)

• ./src/InsulinBridge.Core/Models.cs — Domain entities: InjectionRecord, RecordTypes, DailySummary, IobDetailItem, CalculationConfig
• ./src/InsulinBridge.Core/IInjectionStore.cs — Storage contract: CRUD, QueryRange(recordType), GetOrComputeDailySummary/Recompute
• ./src/InsulinBridge.Core/InsulinCalculator.cs — Pure math engine: BuildDedupeKey, EstimateIobDetailed, CalculateMergedDose
• ./src/InsulinBridge.Core/SqliteLogStore.cs — SQLite persistence (Injections + DailySummaries tables, WAL mode)

Presentation & Host Layer (InsulinBridge.Blazor)

• ./src/InsulinBridge.Blazor/Program.cs — App entry point, DI container, Minimal APIs (/export, /import, /events, /summary)
• ./src/InsulinBridge.Blazor/App.razor — Root HTML document shell, HeadOutlet, global CSS/JS asset links
• ./src/InsulinBridge.Blazor/_Imports.razor — Shared @using namespaces across all Razor components
• ./src/InsulinBridge.Blazor/Components/Routes.razor — Blazor router & fallback handling
• ./src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor — App shell: top KPI header (IOB hint), language toggle, tab navigation
• ./src/InsulinBridge.Blazor/Components/Pages/Home.razor — Primary workspace composing Calc, Injections, Report, and Settings
• ./src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor — Reusable IOB tooltip/popover displaying active insulin decay details
• ./src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor — Date stepper (Prev/Next day) + cached daily summary metrics
• ./src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor — Entry form (2-col grid, paste-parse datetime) + Tabulator grid + Import/Export
• ./src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor — Merged bolus dose calculator with live IOB deduction
• ./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — Date range analytics (TIR, Avg BG), Canvas dual-axis chart, report export
• ./src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — System parameter persistence (ISF, ICR, DIA, target) + SSE state broadcast

Application Services (InsulinBridge.Blazor/Services)

• ./src/InsulinBridge.Blazor/Services/LocalizationService.cs — CSV-backed i18n provider (CurrentLang state + change notifications)
• ./src/InsulinBridge.Blazor/Services/ServerEventBus.cs — In-process pub/sub event bus bridging component updates & SSE streams
• ./src/InsulinBridge.Blazor/Services/TabulatorInterop.cs — Scoped IJSRuntime wrapper managing Tabulator 6.x lifecycle & callbacks

Static Assets & JS Interop (InsulinBridge.Blazor/wwwroot)

• ./src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv — Bilingual dictionary (key,zh,en)
• ./src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js — Native datetime-local DOM sync, blur() triggers, clipboard time parser
• ./src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js — Tabulator 6.x initialization, column definitions, DotNetObjectReference hooks
• ./src/InsulinBridge.Blazor/wwwroot/css/app.css — 2-column form grid, full-width textarea rules, IOB tooltip styles

Verification Layer (InsulinBridge.TestConsole)

• ./src/InsulinBridge.TestConsole/ — Standalone CLI harness for calculator math & SQLite store verification