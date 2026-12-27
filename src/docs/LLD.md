# InsulinBridge v2 LLD（ASP.NET Core 8 + Blazor Web App · 垂直切片小单体架构）

本设计在保留原有 `InsulinBridge.Core`、SQLite WAL、SSE 同步与 5 项交互约束的基础上，融合了**讨论记录中的临床安全规则**、**多用户/RBAC 预留接口**、**Chart 模式 Report（悬停明细）**，并将系统拆分为**可独立 E2E 修改的垂直切片小单体（Vertical Slice Modules）**，最终在 `Home.razor` 组合集成。

> **风险提示与免责声明**：本系统仅为看顾人辅助记录、剂量拆解与历史查询工具，不构成医疗诊断、处方或个体化治疗指令。无长效/泵中断属高风险场景，任何 ICR、ISF、单针上限与补救方案须由内分泌医生确认；低血糖遵循 **15-15 法则**（15g 快碳 → 等 15 分钟 → 复测），注射间隔须受 IOB/重叠熔断约束。

---

## 1. 架构原则：AI 友好的“小单体垂直切片”

为避免 AI 修改单功能时跨目录搜索与误伤其他模块，每个功能切片满足：

1. **自包含 Full-Stack**：切片内聚 `Models/DTO`、`Validator/Policy`、`Minimal API Endpoints`、`Razor Component`、`Scoped JS/CSS`（如需要）。
2. **显式上下游边界**：切片间仅通过 `Contracts`（接口/事件/DTO）通信，禁止跨切片直接引用私有状态或 SQL。
3. **单点集成**：各切片通过 `AddXxxSlice()` 注册路由/服务，在 `Home.razor` 以 Slot/Tab 挂载。

```text
InsulinBridge.sln
├── src/
│   ├── InsulinBridge.Contracts/              # [共享契约] DTO、RecordTypes、RBAC接口、EventBus契约、错误码
│   ├── InsulinBridge.Infrastructure/           # [底座] SQLite WAL、幂等迁移、RateLimiter、Stub RBAC、lang.csv
│   ├── Slices/
│   │   ├── Slice.Calc/                       # [单体] 三项合并算量、IOB明细、熔断预警、15-15卡
│   │   ├── Slice.Injections/                 # [单体] 表单(5项交互)、Tabulator、Import/Export API+UI
│   │   ├── Slice.Report/                     # [单体] Chart模式(折线+柱状+悬停Hint)、TIR统计、导出
│   │   ├── Slice.Summary/                    # [单体] DailySummary持久化、跨午夜/24h切换、SSE同步
│   │   └── Slice.Settings/                   # [单体] ICR/ISF/MaxSingleDose/IOB窗口、RBAC角色切换、i18n
│   ├── InsulinBridge.Web/                    # [集成壳] Program.cs、MainLayout、Home.razor、Auth/RBAC中间件
│   └── InsulinBridge.Tests/                  # [契约与切片单测] 计算器、去重、RBAC、限流

```

---

## 2. 跨切片共享契约、多用户 RBAC 与限流

### 2.1 多用户与 RBAC 预留接口（当前提供轻量 Stub / Header 或 Cookie 模拟）

| 接口 / 类型 | 职责 | 当前简化实现 | 未来替换点 |
| --- | --- | --- | --- |
| `ICurrentUserContext` | 返回 `UserId`、`TenantId`、`PatientId`、`Roles` | 默认单租户看顾人上下文（支持 Dev Header/切换器） | OIDC / JWT Claims |
| `IRbacPolicy` | 校验 `(Permission, PatientId)` | 角色矩阵：`Viewer`（只读）、`Caregiver`（读写/导入导出）、`Clinician`（改阈值/审批）、`Admin` | Policy Server / ABAC |
| `Permissions` | `records.read/write/delete`、`data.import/export`、`settings.write`、`rbac.manage` | 常量集合 | 细粒度 Scope |

### 2.2 数据契约与安全规则对齐

* **`RecordTypes`**：仅 `"insulin inject"` 与 `"checkpoint"`；DTO/组件**禁止默认写死**。
* `checkpoint`：强制 `Units = 0`、`CarbsGrams = 0`、`DurationHours = 0`，不计入 IOB 与 `InjectionCount`。


* **`DedupeKey`**：`SHA256(PatientId|RecordType|TimeBucket5m|Units|GlucoseMmol)`，防止同桶内 `checkpoint` 与 `insulin inject` 互吞。
* **Import / Export 限流**：ASP.NET Core 8 `RateLimiter`（按 `UserId/TenantId + IP` 分区）：
* Export：如 `60 req/min`（Burst 10），支持 `Unlimited` 或 `Limit to`（默认 `1000`）。
* Import：如 `10 req/min`（Burst 2），校验文件大小与行数上限，超限返回 `429 Too Many Requests` + `Retry-After`。



---

## 3. 各小单体 LLD（上下游接口 + 文件清单）

### 3.1 `Slice.Calc` — 合并算量、IOB 熔断与 15-15 助手

* **上游依赖**：`IInjectionQuery`（近 24h 注射历史）、`ICalcConfigProvider`（`BasalRatePerHour`、`IcrGramsPerUnit`、`CorrectionFactorMmolPerUnit`、`TargetGlucoseMmol`、`MaxSingleDoseUnits`、`ActionDurationHours`、`PeakHours`、`MinIntervalHours`）。
* **下游输出**：`CalcResultDto(BasalGapUnits, MealUnits, CorrectionUnits, RawTotalUnits, ClampedTotalUnits, StackingWarning, IobEstimateResult)`、`IobHoverBadge.razor`。
* **单体文件**：
* `CalcEndpoints.cs`（`POST /api/calc/preview`）
* `InsulinCalculator.cs`（三项合并、IOB 逐条明细 `Units * (1 - elapsed/duration)`、间隔熔断检查）
* `CalcPanel.razor` / `CalcPanel.razor.css`
* `IobHoverBadge.razor`（悬停展示每针 ID、时间、已过/总时长、剩余比例与单位）
* `HypoRuleCard.razor`（15-15 法则与临床免责提示）


* **E2E 验收**：输入血糖 `13.4`、碳水 `30g`、背景窗口 `3h`、ICR `5`、Basal `1.0`；间隔 `< MinIntervalHours` 时高亮熔断警告并锁定超限提示。

### 3.2 `Slice.Injections` — 记录录入（5 项交互）+ Tabulator + IO

* **上游依赖**：`ICurrentUserContext`、`IRbacPolicy`、`IInjectionCommandStore`、`IEventBus`、`LocalizationService`。
* **下游输出**：SSE 事件 `injection.created` / `injection.updated` / `injection.deleted` / `data.imported`。
* **单体文件**：
* `InjectionEndpoints.cs`（CRUD、`/export`、`/import` 均挂 `[RequirePermission]` 与限流策略）
* `InjectionPanel.razor` / `InjectionPanel.razor.css`
* `TabulatorInterop.cs` + `wwwroot/js/tabulator-interop.js`（`DotNetObjectReference` 行编辑/删除，`DisposeAsync` 销毁实例）
* `wwwroot/js/datetime-interop.js`（`commitAndBlur` 读 DOM 真实值并 `blur()`、粘贴多格式解析）


* **5 项交互硬约束**：
1. Radio 切换 `insulin inject` / `checkpoint` → `OnRecordTypeChanged()` + `StateHasChanged()`。
2. 2-column grid（`repeat(2, minmax(0,1fr))`，单行 `label: value`）；`备注` `<textarea rows="3">` 独占整行。
3. `datetime-local` + 文本粘贴（`yyyy-MM-ddTHH:mm` / `yyyy-MM-dd HH:mm` / `yyyy/MM/dd HH:mm` / ISO）+ `Confirm` + `Set Current Time`。
4. Tabulator 过滤栏（`All` / `Checkpoints Only` / `Injections Only` + 备注搜索）与安全销毁。
5. `checkpoint` 仅显示时间与血糖。



### 3.3 `Slice.Report` — Chart 模式汇报 DataGrid（含悬停明细）

* **上游依赖**：`IInjectionQuery`（`From`、`To`、`Dedupe`、`RecordType`）、`LocalizationService`、`IEventBus`。
* **下游输出**：图表视图、TIR（`4.0–10.0 mmol/L`）、均糖、累计剂量/碳水、CSV/JSON 导出触发。
* **单体文件**：
* `ReportEndpoints.cs`（`GET /api/report/series`）
* `ReportPanel.razor` / `ReportPanel.razor.css`
* `wwwroot/js/report-chart.js`（Canvas 渲染：目标带、血糖折线、注射柱状图、**鼠标悬停 DataPoint Detail Hints** 浮层与最近点吸附）


* **E2E 验收**：鼠标悬停任意血糖点显示 `时间 / 血糖 / 类型 / 备注`；悬停注射柱显示 `时间 / 剂量 / 碳水 / 估算剩余 IOB`；数据网格过滤与图表同步更新。

### 3.4 `Slice.Summary` — DailySummary 持久化与同步

* **上游依赖**：`IDailySummaryStore`（主键 `PatientId + DateKey(yyyy-MM-dd)`）、`IEventBus`。
* **下游输出**：`DailySummaryBar.razor`（前一天/后一天、点数、打针次数、总量、跨午夜/滚动 24h 切换提示）。
* **单体文件**：
* `SummaryEndpoints.cs`（`GET /api/summary/{date}`）
* `DailySummaryBar.razor`


* **E2E 验收**：新增/导入/删除记录后，事务内重算受影响 `DateKey` 并推送同步，无需整页刷新。

### 3.5 `Slice.Settings` — 参数配置、RBAC 切换与 `lang.csv`

* **上游依赖**：`IRbacPolicy`（`settings.write`）、`LocalizationService`（`wwwroot/i18n/lang.csv`）、`IEventBus`。
* **下游输出**：`settings.updated`、`lang.changed`。
* **单体文件**：
* `SettingsPanel.razor`
* `LocalizationService.cs`（CSV 解析、缺省回退、变更事件）
* `RoleSwitcherDevBar.razor`（仅开发环境/预留多用户测试用，生产可由 RBAC 策略隐藏）



### 3.6 `InsulinBridge.Web` — 集成壳

* **单体文件**：`Program.cs`、`App.razor`、`MainLayout.razor`（顶部 KPI + `IobHoverBadge` + 语言切换）、`Home.razor`（整合 `CalcPanel`、`InjectionPanel`、`ReportPanel`、`SettingsPanel`、`DailySummaryBar`）。

---

## 4. 关键并发、持久化与 AI 修改闭环

1. **写入与重算串行化**：`SqliteLogStore` 内按 `PatientId` 串行化 `AppendDeduplicated` / `Update` / `Delete` / `Import`；批量导入先算清受影响 `DateKey` 集合并重算 `DailySummaries`，最后发单次 `data.imported`。
2. **SSE 断线重连**：`ServerEventBus` 携带递增 `EventId`，前端重连时按 `Last-Event-ID` 触发补拉，避免丢事件。
3. **AI 修改单功能 SOP**：只改对应 `Slice.*` 目录文件 → 若改跨切片字段则先改 `Contracts` → 跑 `Slice` 契约测试与 Playwright/bUnit E2E，无需全局检索。





## 5. 关键算法实现伪代码（面向直接编码与单测）

以下伪代码按切片收敛，约定：

* 所有时间统一使用 `UTC` 存储，`LocalDateKey` 仅在查询/汇总边界按看顾时区转换。
* `RecordType` 仅允许 `"insulin inject"` 或 `"checkpoint"`，**禁止默认兜底为 `"insulin inject"`**。
* 涉及写库、去重、重算 `DailySummaries` 的操作均在 `PatientId` 维度的异步锁内执行。

---

### 5.1 `Slice.Calc` — IOB 逐条明细与间隔熔断检查

```text
ALGORITHM EstimateIobDetailed(history, nowUtc, cfg)
INPUT:
  history: List<InjectionRecord>
  nowUtc: DateTimeOffset
  cfg: CalcConfig (ActionDurationHours, PeakHours, MinIntervalHours)
OUTPUT:
  IobEstimateResult { TotalIob, Details, NearestElapsedHours, IsStackingBlocked }

  details = []
  totalIob = 0.0
  minElapsedHours = +INF

  FOR EACH rec IN history:
    IF rec.PatientId != cfg.PatientId OR rec.RecordType != "insulin inject":
      CONTINUE
    IF rec.Units <= 0 OR cfg.ActionDurationHours <= 0:
      CONTINUE

    elapsedHours = (nowUtc - rec.TimestampUtc).TotalHours
    IF elapsedHours < 0:
      CONTINUE   // 未来时间容错，不计入已生效 IOB

    IF elapsedHours < minElapsedHours:
      minElapsedHours = elapsedHours

    IF elapsedHours >= cfg.ActionDurationHours:
      CONTINUE   // 已完全释放

    // 线性衰减模型（与既有 IOB 契约保持一致；峰值提示仅用于 UI 标注）
    remainingRatio = Clamp(1.0 - (elapsedHours / cfg.ActionDurationHours), 0.0, 1.0)
    remainingUnits = Round2(rec.Units * remainingRatio)

    totalIob += remainingUnits
    details.Add(IobDetailItem {
      Id: rec.Id,
      TimestampUtc: rec.TimestampUtc,
      Units: rec.Units,
      ElapsedHours: Round2(elapsedHours),
      DurationHours: cfg.ActionDurationHours,
      RemainingRatio: Round3(remainingRatio),
      RemainingUnits: remainingUnits,
      IsNearPeak: Abs(elapsedHours - cfg.PeakHours) <= 0.5,
      Purpose: rec.Purpose
    })

  // 熔断判定：最近一针尚未过最小安全间隔
  isStackingBlocked = (minElapsedHours < cfg.MinIntervalHours)
  RETURN IobEstimateResult {
    TotalIob: Round2(totalIob),
    Details: SortByDesc(details, x => x.TimestampUtc),
    NearestElapsedHours: (minElapsedHours == +INF ? null : Round2(minElapsedHours)),
    IsStackingBlocked: isStackingBlocked
  }
END ALGORITHM

```

---

### 5.2 `Slice.Calc` — 三项合并剂量计算与安全钳位

```text
ALGORITHM CalculateMergedDose(req, cfg, iobResult)
INPUT:
  req: CalcRequest (CurrentGlucoseMmol, CarbsGrams, BasalWindowHours, SubtractIob)
  cfg: CalcConfig (BasalRatePerHour, IcrGramsPerUnit, CorrectionFactorMmolPerUnit, TargetGlucoseMmol, MaxSingleDoseUnits)
  iobResult: IobEstimateResult
OUTPUT:
  CalcResultDto

  // 1. 背景缺口（无长效/泵过渡期）
  basalGapUnits = Max(0.0, req.BasalWindowHours) * Max(0.0, cfg.BasalRatePerHour)

  // 2. 餐时碳水量
  mealUnits = (cfg.IcrGramsPerUnit > 0)
    ? Max(0.0, req.CarbsGrams) / cfg.IcrGramsPerUnit
    : 0.0

  // 3. 高基线校正（低于目标不补负剂量）
  correctionUnits = 0.0
  IF cfg.CorrectionFactorMmolPerUnit > 0 AND req.CurrentGlucoseMmol > cfg.TargetGlucoseMmol:
    correctionUnits = (req.CurrentGlucoseMmol - cfg.TargetGlucoseMmol) / cfg.CorrectionFactorMmolPerUnit

  rawTotal = basalGapUnits + mealUnits + correctionUnits

  // 4. 可选扣除 IOB（默认由看顾人显式勾选，避免高抗性/无基础误扣）
  effectiveTotal = req.SubtractIob ? Max(0.0, rawTotal - iobResult.TotalIob) : rawTotal

  // 5. 单针硬上限钳位
  clampedTotal = Min(effectiveTotal, cfg.MaxSingleDoseUnits)
  wasClamped = (effectiveTotal > cfg.MaxSingleDoseUnits)

  // 6. 低血糖 15-15 提示触发条件
  isHypoRisk = (req.CurrentGlucoseMmol > 0 AND req.CurrentGlucoseMmol < 3.9)

  RETURN CalcResultDto {
    BasalGapUnits: Round1(basalGapUnits),
    MealUnits: Round1(mealUnits),
    CorrectionUnits: Round1(correctionUnits),
    SubtractedIobUnits: req.SubtractIob ? iobResult.TotalIob : 0.0,
    FinalSuggestedUnits: Round1(clampedTotal),
    WasClamped: wasClamped,
    StackingWarning: iobResult.IsStackingBlocked,
    IsHypoRisk: isHypoRisk
  }
END ALGORITHM

```

---

### 5.3 `Slice.Injections` — 记录归一化、去重键与事务写入

```text
ALGORITHM NormalizeAndValidateRecord(cmd)
  ASSERT cmd.RecordType IN {"insulin inject", "checkpoint"}   // 禁止空值或默认兜底
  ASSERT cmd.TimestampUtc != default

  IF cmd.RecordType == "checkpoint":
    // 强制剥离注射字段，防止脏数据污染 IOB 与 InjectionCount
    cmd.Units = 0.0
    cmd.CarbsGrams = 0.0
    cmd.DurationHours = 0.0
    ASSERT cmd.GlucoseMmol >= 0.5 AND cmd.GlucoseMmol <= 35.0
  ELSE: // "insulin inject"
    ASSERT cmd.Units > 0.0 AND cmd.Units <= 100.0
    ASSERT cmd.DurationHours >= 0.0 AND cmd.DurationHours <= 24.0
    ASSERT cmd.CarbsGrams >= 0.0 AND cmd.CarbsGrams <= 500.0
    ASSERT cmd.GlucoseMmol >= 0.0 AND cmd.GlucoseMmol <= 35.0

  cmd.Purpose = Trim(cmd.Purpose ?? "")
  RETURN cmd
END ALGORITHM

<!-- ALGORITHM BuildDedupeKey(patientId, recordType, timestampUtc, units, glucoseMmol)
  bucketMinutes = Floor(timestampUtc.ToUnixTimeSeconds() / 300) * 300   // 5 分钟桶
  raw = $"{patientId}|{recordType}|{bucketMinutes}|{Round2(units):F2}|{Round1(glucoseMmol):F1}"
  RETURN Sha256Hex(raw)
END ALGORITHM -->

<!-- ALGORITHM AppendDeduplicatedTx(db, patientId, cmd, eventBus)
  rec = NormalizeAndValidateRecord(cmd)
  rec.DedupeKey = BuildDedupeKey(patientId, rec.RecordType, rec.TimestampUtc, rec.Units, rec.GlucoseMmol) -->

  LOCK patientGate[patientId]:
    BEGIN TRANSACTION
      IF EXISTS(SELECT 1 FROM Injections WHERE PatientId = patientId AND DedupeKey = rec.DedupeKey):
        COMMIT
        RETURN AppendResult { Status: "DuplicateSkipped", Record: null }

      INSERT INTO Injections(...) VALUES (...)
      affectedDateKey = ToLocalDateKey(rec.TimestampUtc, patientTz)
      RecomputeDailySummaryTx(db, patientId, affectedDateKey)
    COMMIT

    eventBus.Publish(EventEnvelope {
      EventId: NextSeq(),
      Type: "injection.created",
      PatientId: patientId,
      Payload: rec
    })
    RETURN AppendResult { Status: "Inserted", Record: rec }
END ALGORITHM

```

---

### 5.4 `Slice.Injections` — 批量 CSV 导入（先批算日期再单次广播）

```text
ALGORITHM ImportCsvBatch(stream, patientId, policy, limiter, store, eventBus)
  REQUIRE policy.HasPermission(user, "data.import", patientId)
  REQUIRE limiter.TryAcquire("import", user.Id, patientId) -> ELSE RETURN 429

  total = 0, inserted = 0, duplicates = 0, errors = []
  affectedDateKeys = Set<string>()
  stagedRecords = []

  FOR EACH (lineNo, row) IN ParseCsvRows(stream, maxRows = 5000):
    total += 1
    TRY:
      cmd = MapRowToCommand(row)          // 显式读 RecordType 列，缺省报错
      rec = NormalizeAndValidateRecord(cmd)
      rec.DedupeKey = BuildDedupeKey(patientId, rec.RecordType, rec.TimestampUtc, rec.Units, rec.GlucoseMmol)
      stagedRecords.Add(rec)
    CATCH ex:
      errors.Add(ImportError { Line: lineNo, Reason: ex.Message })

  LOCK patientGate[patientId]:
    BEGIN TRANSACTION
      FOR EACH rec IN stagedRecords:
        IF INSERT OR IGNORE INTO Injections(...) == 0:
          duplicates += 1
        ELSE:
          inserted += 1
          affectedDateKeys.Add(ToLocalDateKey(rec.TimestampUtc, patientTz))

      FOR EACH dateKey IN affectedDateKeys:
        RecomputeDailySummaryTx(db, patientId, dateKey)
    COMMIT

  IF inserted > 0:
    eventBus.Publish(EventEnvelope {
      EventId: NextSeq(),
      Type: "data.imported",
      PatientId: patientId,
      Payload: { Inserted: inserted, AffectedDates: affectedDateKeys.ToList() }
    })

  RETURN ImportResult { Total: total, Inserted: inserted, Duplicates: duplicates, Errors: errors }
END ALGORITHM

```

---

### 5.5 `Slice.Summary` — DailySummary 持久化重算

```text
ALGORITHM RecomputeDailySummaryTx(db, patientId, dateKey)
  [startUtc, endUtc] = LocalDateKeyToUtcRange(dateKey, patientTz)
  rows = SELECT RecordType, Units, GlucoseMmol
         FROM Injections
         WHERE PatientId = patientId AND TimestampUtc >= startUtc AND TimestampUtc < endUtc

  dataPointCount = rows.Count
  checkpointCount = Count(rows, r => r.RecordType == "checkpoint")
  injectionCount = Count(rows, r => r.RecordType == "insulin inject" AND r.Units > 0)
  totalInsulinUnits = Round2(Sum(rows, r => r.RecordType == "insulin inject" ? r.Units : 0.0))

  UPSERT INTO DailySummaries (
    PatientId, DateKey, DataPointCount, CheckpointCount, InjectionCount, TotalInsulinUnits, UpdatedAtUtcTicks
  ) VALUES (
    patientId, dateKey, dataPointCount, checkpointCount, injectionCount, totalInsulinUnits, UtcNowTicks()
  )
END ALGORITHM

 
Domain & Storage Layer (InsulinBridge.Core)

• ./src/InsulinBridge.Core/Models.cs — Domain entities: InjectionRecord, RecordTypes, DailySummary, IobDetailItem, CalculationConfig
• ./src/InsulinBridge.Core/IInjectionStore.cs — Storage contract: CRUD, QueryRange(recordType), GetOrComputeDailySummary/Recompute
• ./src/InsulinBridge.Core/InsulinCalculator.cs — Pure math engine: BuildDedupeKey, EstimateIobDetailed, CalculateMergedDose
• ./src/InsulinBridge.Core/SqliteLogStore.cs — SQLite persistence (Injections + DailySummaries tables, WAL mode)

Presentation & Host Layer (InsulinBridge.Blazor)

• ./src/InsulinBridge.Blazor/Program.cs — App entry point, DI container, Minimal APIs (/export, /import, /events, /summary)
• ./src/InsulinBridge.Blazor/App.razor [Verified] — Root HTML document shell, HeadOutlet, global CSS/JS asset links
• ./src/InsulinBridge.Blazor/_Imports.razor [Verified] — Shared @using namespaces across all Razor components
• ./src/InsulinBridge.Blazor/Components/Routes.razor [Verified] — Blazor router & fallback handling
• ./src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor [Verified] — App shell: top KPI header (IOB hint), language toggle, tab navigation
• ./src/InsulinBridge.Blazor/Components/Pages/Home.razor [Verified] — Primary workspace composing Calc, Injections, Report, and Settings
• ./src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor [Verified] — Reusable IOB tooltip/popover displaying active insulin decay details
• ./src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor [Verified] — Date stepper (Prev/Next day) + cached daily summary metrics
• ./src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor [Verified] — Entry form (2-col grid, paste-parse datetime) + Tabulator grid + Import/Export
• ./src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor [Verified] — Merged bolus dose calculator with live IOB deduction
• ./src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor [Verified] — Date range analytics (TIR, Avg BG), Canvas dual-axis chart, report export
• ./src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor [Verified] — System parameter persistence (ISF, ICR, DIA, target) + SSE state broadcast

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



```

---

### 5.6 `Slice.Injections` — 时间粘贴解析与 DOM 同步

```text
ALGORITHM ParsePastedTimestamp(rawText, fallbackTz)
  s = Trim(rawText)
  IF s IS EMPTY: RETURN ParseResult.Fail("EMPTY_TIME")

  formats = [
    "yyyy-MM-ddTHH:mm",
    "yyyy-MM-ddTHH:mm:ss",
    "yyyy-MM-dd HH:mm",
    "yyyy-MM-dd HH:mm:ss",
    "yyyy/MM/dd HH:mm",
    "yyyy/MM/dd HH:mm:ss"
  ]

  // 1. 优先解析带显式偏移 / Z 的 ISO 8601
  IF TryParseDateTimeOffset(s, AllowAdjustToUniversal, OUT dtoWithOffset) AND HasExplicitOffset(s):
    RETURN ParseResult.Ok(dtoWithOffset.ToUniversalTime())

  // 2. 按本地格式解析并映射到看顾时区
  IF TryParseExact(s, formats, InvariantCulture, OUT localDt):
    offset = fallbackTz.GetUtcOffset(localDt)
    dto = DateTimeOffset(localDt, offset)
    RETURN ParseResult.Ok(dto.ToUniversalTime())

  RETURN ParseResult.Fail("INVALID_FORMAT")
END ALGORITHM

// 前端 JS 辅助（datetime-interop.js）
ALGORITHM CommitAndBlurPicker(inputEl)
  IF inputEl == null: RETURN ""
  val = inputEl.value ?? ""          // 读取浏览器当前真实 DOM 值
  inputEl.dispatchEvent(new Event("change", { bubbles: true }))
  inputEl.blur()                     // 尝试收起原生日期弹窗
  RETURN val
END ALGORITHM

```

---

### 5.7 `Slice.Report` — 图表数据聚合与悬停最近点吸附

```text
ALGORITHM BuildReportSeries(records, query, targetLow = 4.0, targetHigh = 10.0)
  filtered = records
    .Where(r => r.TimestampUtc >= query.FromUtc AND r.TimestampUtc <= query.ToUtc)
    .Where(r => query.RecordType == "all" OR r.RecordType == query.RecordType)
    .OrderBy(r => r.TimestampUtc)

  IF query.Dedupe:
    filtered = DistinctBy(filtered, r => r.DedupeKey)

  glucosePoints = filtered
    .Where(r => r.GlucoseMmol > 0)
    .Select(r => { x: r.TimestampUtc, y: r.GlucoseMmol, type: r.RecordType, purpose: r.Purpose, id: r.Id })

  doseBars = filtered
    .Where(r => r.RecordType == "insulin inject" AND r.Units > 0)
    .Select(r => { x: r.TimestampUtc, units: r.Units, carbs: r.CarbsGrams, purpose: r.Purpose, id: r.Id })

  tirCount = Count(glucosePoints, p => p.y >= targetLow AND p.y <= targetHigh)
  tirPercent = glucosePoints.Count > 0 ? Round1(100.0 * tirCount / glucosePoints.Count) : 0.0
  avgGlucose = glucosePoints.Count > 0 ? Round1(Average(glucosePoints, p => p.y)) : 0.0

  RETURN { GlucosePoints: glucosePoints, DoseBars: doseBars, TirPercent: tirPercent, AvgGlucose: avgGlucose }
END ALGORITHM

// 前端 JS（report-chart.js）：鼠标移动时在折线点与柱状体中取像素距离最近者显示 Hint
ALGORITHM OnPointerMove(pointerPx, seriesScreenCoords, thresholdPx = 18)
  best = null
  bestDist = thresholdPx

  FOR EACH item IN seriesScreenCoords:
    dist = Hypot(pointerPx.x - item.px, pointerPx.y - item.py)
    IF dist < bestDist:
      bestDist = dist
      best = item

  IF best == null:
    HideTooltip()
  ELSE:
    RenderTooltip(best.px, best.py, FormatDetailHint(best))
END ALGORITHM

```

---

### 5.8 `InsulinBridge.Web` — SSE 增量同步与重连补拉

```text
ALGORITHM SseClientLoop(lastEventId, patientId, onEvent, onGapDetected)
  WHILE running:
    OPEN EventSource("/api/events?patientId=" + patientId, headers: { "Last-Event-ID": lastEventId })
    ON message(evt):
      IF evt.EventId != lastEventId + 1 AND lastEventId > 0:
        onGapDetected(lastEventId, evt.EventId)   // 触发轻量补拉，防丢事件
      lastEventId = evt.EventId
      onEvent(evt.Type, evt.Payload)
    ON error:
      CLOSE EventSource
      SLEEP BackoffWithJitter(attempt++)          // 指数退避重连
END ALGORITHM

```