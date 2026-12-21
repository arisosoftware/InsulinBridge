# InsulinBridge（模块化 + SSE Server Bus）

## 结构特点
- **独立可测前端模块**：`wwwroot/modules/{calc,injections,report,settings}/index.html` 均可单独访问测试，也由 `wwwroot/index.html` 通过 `DOMParser` 抽取 `[data-module]` 拼装。
- **后端事件总线（SSE）**：`GET /api/events` 基于 `ServerEventBus` 广播 `injection.created` / `injection.updated` / `injection.deleted` / `settings.updated`，各模块互不直接调用。
- **全链路字段**：`CarbsGrams` 与 `DurationHours` 贯穿 `Core`、`SqliteLogStore`、`TestConsole`、`Web API` 与各前端模块。

## 运行
```bash
dotnet test || dotnet run --project src/InsulinBridge.TestConsole
dotnet run --project src/InsulinBridge.Web
dotnet run --project src/InsulinBridge.Blazor
```
