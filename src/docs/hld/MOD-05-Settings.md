# MOD-05: Release Matrix, Curve Editor & Localization HLD

## 1. 模块职责
* 管理系统核心生理参数（ICR、ISF 曲线、基础率、单针上限、最小注射间隔、目标血糖）。
* 提供 **1U 步进 × 15 分钟胰岛素释放矩阵（`DoseReleaseMatrix`）** 的表格编辑与 Chart.js 拖拽曲线双向联动编辑。
* 管理中英双语字典（`lang.csv`）与全局 IANA 时区切换。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **矩阵与曲线双向联动约束**：
   * 在 Tabulator 矩阵网格中点击某一剂量列（如 `3U`）时，必须通过 `TabulatorInterop` 回调通知 Blazor，自动将右侧 `chartjs-plugin-dragdata` 曲线编辑器切换为该剂量档位的 15 分钟释放曲线。
   * 拖拽曲线节点修改释放比例后，必须反向同步更新 Tabulator 矩阵对应单元格数值，并校验单行/单列释放总和守恒或合法边界。
2. **版本化保存与广播**：保存配置或释放矩阵时，通过 `IInjectionStore` 持久化新版本矩阵，并通过 `ServerEventBus` 广播 `settings.updated`，通知 `CalcPanel` 与 `ReportPanel` 立即重算。
3. **i18n 与时区回退**：`LocalizationService` 从 `wwwroot/i18n/lang.csv` 加载键值，缺失键必须安全回退为 Key 本身而不抛异常；`TimeZoneService` 默认 `America/Toronto`，在 Linux/Windows 跨平台解析失败时必须内置安全回退逻辑。

## 3. 关联文件清单
* `src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor`
* `src/InsulinBridge.Blazor/Services/LocalizationService.cs`
* `src/InsulinBridge.Blazor/Services/TimeZoneService.cs`
* `src/InsulinBridge.Blazor/Services/TabulatorInterop.cs`
* `src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv`
* `src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js`
* `src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js`

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
