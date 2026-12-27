# MOD-03: Injection Logging, Grid & Data I/O HLD

## 1. 模块职责
* 提供 `insulin inject` 与 `checkpoint` 的录入、编辑与删除交互。
* 集成 Tabulator 6.x 数据网格进行多维度过滤与行内操作。
* 提供带限流保护的 CSV/JSON 批量导入与导出能力。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **表单 5 项硬性交互约束**：
   * **类型切换**：Radio 切换 `insulin inject` / `checkpoint` 时必须触发 `OnRecordTypeChanged()` + `StateHasChanged()`；切换为 `checkpoint` 时仅渲染时间与血糖输入框，并清零剂量/碳水/持续时间。
   * **布局规范**：表单采用 2 列 CSS Grid（`repeat(2, minmax(0, 1fr))`），`备注 (Purpose)` 必须使用 `<textarea rows="3">` 且独占整行（`grid-column: 1 / -1`）；每个 `<label>` 必须通过 `for` 属性或嵌套与表单控件正确关联（消除浏览器无障碍警告）。
   * **时间输入同步**：使用原生 `datetime-local`，提交前必须通过 `datetime-interop.js` 读取真实 DOM `.value` 并触发 `blur()`（**不设独立的 Confirm 按钮**），同时支持多格式剪贴板时间粘贴解析（映射至 `TimeZoneService` 当前时区）。
   * **堆栈预警联动**：当输入时间距离历史有效注射过近触发 `calc.stackingWarn` 时，表单内实时列出近 3 小时叠加注射及剩余 IOB。
2. **Tabulator 生命周期安全**：所有 Tabulator 实例必须通过 `TabulatorInterop`（Scoped）管理；组件销毁时（`IAsyncDisposable.DisposeAsync`）必须显式调用 JS `destroy()` 释放 `DotNetObjectReference` 防止内存泄漏。
3. **批量导入事务与限流**：`/import` 与 `/export` 端点必须受 ASP.NET Core `RateLimiter` 保护；批量导入必须在单事务内去重写入并按受影响 `DateKey` 集合一次性重算 `DailySummaries`，最后仅发布单次 `data.imported` 事件。

## 3. 关联文件清单
* `src/InsulinBridge.Blazor/Components/Injections/InjectionPanel.razor`
* `src/InsulinBridge.Blazor/Components/Injections/InjectionForm.razor`
* `src/InsulinBridge.Blazor/Services/TabulatorInterop.cs`
* `src/InsulinBridge.Blazor/wwwroot/js/datetime-interop.js`
* `src/InsulinBridge.Blazor/wwwroot/js/tabulator-interop.js`
* `src/InsulinBridge.Blazor/Program.cs` (仅限 `/export` 与 `/import` Minimal API 路由及限流配置)

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
