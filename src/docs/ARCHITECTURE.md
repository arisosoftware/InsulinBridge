# InsulinBridge System Architecture (Index)

## 1. 全局拓扑与分层边界
InsulinBridge 是基于 ASP.NET Core 8 + Blazor Web App 的血糖与胰岛素辅助管理系统，严格划分为以下 6 个功能模块（Modification Units）：

| 模块 ID | 模块名称 | 核心职责 | 对应 HLD 文档 |
| :--- | :--- | :--- | :--- |
| **MOD-01** | Core & Storage | 纯确定性数学计算（IOB、释放矩阵叠加、BG预测、自回归）、SQLite WAL 持久化 | `docs/hld/MOD-01-Core-Storage.md` |
| **MOD-02** | Calc (算量中心) | 三项合并算量、近 3h/窗口 IOB 逐针明细与熔断预警、15-15 低血糖规则卡 | `docs/hld/MOD-02-Calc.md` |
| **MOD-03** | Injections (记录管理) | 录入/编辑表单（5项交互约束）、Tabulator 网格、批量 CSV 导入/导出与限流 | `docs/hld/MOD-03-Injections.md` |
| **MOD-04** | Report (监控与分析) | 多时间窗（3H–72H）Chart.js 时序图、8h 回溯 IOB 面积曲线、残差分析与回归预览 | `docs/hld/MOD-04-Report.md` |
| **MOD-05** | Settings (系统配置) | 1U×15min 释放矩阵与拖拽曲线联动编辑、基础参数持久化、i18n 与全局时区 | `docs/hld/MOD-05-Settings.md` |
| **MOD-06** | Host & Shell | `Program.cs` 宿主、Minimal APIs、SSE 事件总线、`MainLayout`/`Home` 与 `DailySummaryBar` | `docs/hld/MOD-06-Host-Shell.md` |

## 2. 全局不可变契约 (Global Invariants)
AI 在修改任何模块时，必须无条件遵守以下跨模块铁律：
1. **时间基准**：后端存储与计算统一使用 `UTC` (`DateTimeOffset` / Ticks)；仅在 UI 展示或 `DateKey (yyyy-MM-dd)` 边界通过 `TimeZoneService` 转换为本地时区。
2. **记录类型枚举**：`RecordType` 仅允许 `"insulin inject"` 与 `"checkpoint"`。**严禁**在 DTO、表单或后端兜底中默认写死为 `"insulin inject"`；当为 `"checkpoint"` 时，必须强制清洗 `Units = 0, CarbsGrams = 0, DurationHours = 0`。
3. **跨模块通信**：UI 组件与后端 API 变更数据后，必须通过 `ServerEventBus` 广播事件（如 `injection.created`、`data.imported`、`settings.updated`），禁止组件间直接耦合状态。
4. **单点修改 SOP**：修改特定功能时，仅允许改动目标模块 HLD 清单内的文件；若涉及实体或接口签名变更，必须同步更新 `MOD-01` 并验证 `InsulinBridge.TestConsole`。

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
