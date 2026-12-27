# MOD-06: App Host, SSE Sync & Daily Summary HLD

## 1. 模块职责
* 负责应用启动配置、DI 容器注册、Minimal APIs（`/events`、`/summary`）及全局布局导航。
* 维护进程内发布/订阅事件总线（`ServerEventBus`）与浏览器端 SSE 实时同步。
* 渲染全局顶部 KPI（实时 IOB 徽章）、时区/语言切换器，以及按日步进的 `DailySummaryBar`。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **异步事件订阅安全**：`MainLayout.razor` 与各子组件订阅 `ServerEventBus` 时，回调方法签名必须严格匹配事件委托返回类型（避免 `Task` 与同步返回类型隐式转换编译错误如 `CS0029`），且在 `InvokeAsync(StateHasChanged)` 中刷新 UI，组件销毁时必须取消订阅（`IDisposable`）。
2. **SSE 递增序列与防丢机制**：`ServerEventBus` 发布的每个 `BridgeEvent` 必须携带单调递增 `EventId`，支持客户端断线重连时依据 `Last-Event-ID` 补拉状态。
3. **浏览器控制台零噪音约束**：避免在 CSS 中使用已废弃属性（如 `appearance: slider-vertical`），避免注册废弃的 `unload` 事件监听器（改用 `pagehide` 或 Blazor 标准生命周期）。

## 3. 关联文件清单
* `src/InsulinBridge.Blazor/Program.cs`
* `src/InsulinBridge.Blazor/App.razor`
* `src/InsulinBridge.Blazor/_Imports.razor`
* `src/InsulinBridge.Blazor/Components/Routes.razor`
* `src/InsulinBridge.Blazor/Components/Layout/MainLayout.razor`
* `src/InsulinBridge.Blazor/Components/Pages/Home.razor`
* `src/InsulinBridge.Blazor/Components/Shared/DailySummaryBar.razor`
* `src/InsulinBridge.Blazor/Services/ServerEventBus.cs`

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
