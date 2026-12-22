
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

为了让你的 InsulinBridge v2 既有现代医疗健康应用的专业质感，又能100%保留 Tab 切换时的输入内容（同时兼顾 Tabulator 表格与 Chart 图表在隐藏切换时的尺寸自适应），我为你重新设计了核心页面与全局样式。

核心改进点

1. 状态保留 + 零开销切换：Home.razor 改用 CSS 显隐控制（display: none），切换 Tab 时输入内容完全保留，无需等待重连。
2. 修复隐藏容器重绘问题：Tabulator 表格和 Canvas 图表如果在 display: none 状态下初始化或更新数据，宽度会变成 0。通过统一暴露 OnTabActivatedAsync 钩子，切换到对应 Tab 时自动刷新布局。
3. 现代医疗级设计系统（Clean Clinical UI）：在 wwwroot/css/app.css 中建立统一的设计变量（主色调采用清晰的医疗蓝 #0284c7，柔和的石板灰背景 #f8fafc），统一卡片圆角、表单焦点光晕、危险/警告提示框以及分段式 Tab 栏。




1. 修改 Home.razor（状态保留 + 视图激活钩子）

通过 @ref 持有 ReportPanel 和 InjectionPanel 的引用，当用户切回这两个页面时，通知它们重新计算表格/图表尺寸：


2. 补充组件激活方法（防止隐藏时宽度塌陷）

在 InjectionPanel.razor 的 @code 块中添加以下公开方法，防止在其他 Tab 触发数据变更后，切回时 Tabulator 表格列宽错乱：



3. 全新全局样式 wwwroot/css/app.css（直接覆盖即可）

这套样式完全兼容你现有的所有 ib-* 类名，同时美化了 Tabulator 表格（覆盖了其默认陈旧的 #888 灰色边框，改为现代极简浅色风格）：


4. 在 MainLayout.razor 中补充激活态指示

你可以顺便把右上角的语言按钮加上激活状态高亮，视觉上会更直观：


在 Blazor Server (.NET 8) 且数据量小的情况下，直接用 CSS 隐藏切换 是最佳方案。这样既能 100% 保留用户输入，又不会在每次点击 Tab 时浪费 SignalR 往返通信，切换速度是零延迟的。
针对 UI/UX 的最佳实践，有以下几个核心改进点：
• 使用无障碍标准属性（ARIA）：将 <div class="ib-tabs"> 升级为标准的 role="tablist" 和 role="tab"，提升键盘导航体验。
• 现代分段控制器（Segmented Control）样式：用圆角胶囊或带微弱阴影的卡片式 Tab 替代生硬的方块按钮，明确区分“当前激活态”与“未激活态”。
• 视觉过渡与焦点反馈：添加平滑的过渡动画（transition）和键盘聚焦轮廓（:focus-visible），提升交互质感。

1. 修改后的 Razor 代码

你可以直接替换原有的结构，用 .ib-panel 控制显隐，避免写满屏的内联 style：
razor
@page "/"
@inject LocalizationService Lang

<DailySummaryBar />

<div class="ib-container">
    <div class="ib-tabs" role="tablist">
        <button type="button" role="tab" aria-selected="@(_tab == "calc")"
                class="ib-tab @(_tab == "calc" ? "active" : "")" 
                @onclick='() => _tab = "calc"'>
            @Lang.T("tab.calc")
        </button>
        <button type="button" role="tab" aria-selected="@(_tab == "injections")"
                class="ib-tab @(_tab == "injections" ? "active" : "")" 
                @onclick='() => _tab = "injections"'>
            @Lang.T("tab.injections")
        </button>
        <button type="button" role="tab" aria-selected="@(_tab == "report")"
                class="ib-tab @(_tab == "report" ? "active" : "")" 
                @onclick='() => _tab = "report"'>
            @Lang.T("tab.report")
        </button>
        <button type="button" role="tab" aria-selected="@(_tab == "settings")"
                class="ib-tab @(_tab == "settings" ? "active" : "")" 
                @onclick='() => _tab = "settings"'>
            @Lang.T("tab.settings")
        </button>
    </div>

    <div class="ib-content">
        <div class="ib-panel @(_tab == "calc" ? "active" : "")" role="tabpanel">
            <CalcPanel />
        </div>
        <div class="ib-panel @(_tab == "injections" ? "active" : "")" role="tabpanel">
            <InjectionPanel />
        </div>
        <div class="ib-panel @(_tab == "report" ? "active" : "")" role="tabpanel">
            <ReportPanel />
        </div>
        <div class="ib-panel @(_tab == "settings" ? "active" : "")" role="tabpanel">
            <SettingsPanel />
        </div>
    </div>
</div>

@code {
    private string _tab = "injections";
}
Use code with caution.

2. 配套的 CSS 样式（Scoped CSS）

在同级目录下创建 Index.razor.css（或 Home.razor.css，取决于你的文件名），使用隔离样式避免污染全局：
css
.ib-container {
    max-width: 800px;
    margin: 0 auto;
    padding: 1rem;
}

/* 现代分段式 Tab 栏 */
.ib-tabs {
    display: flex;
    background-color: #f1f5f9;
    padding: 0.35rem;
    border-radius: 10px;
    gap: 0.35rem;
    margin-bottom: 1.25rem;
}

.ib-tab {
    flex: 1;
    padding: 0.6rem 1rem;
    border: none;
    background: transparent;
    color: #64748b;
    font-size: 0.95rem;
    font-weight: 500;
    border-radius: 7px;
    cursor: pointer;
    transition: all 0.2s ease;
    white-space: nowrap;
}

/* 悬停反馈 */
.ib-tab:hover:not(.active) {
    color: #1e293b;
    background-color: rgba(255, 255, 255, 0.5);
}

/* 键盘无障碍聚焦 */
.ib-tab:focus-visible {
    outline: 2px solid #3b82f6;
    outline-offset: 2px;
}

/* 激活状态 */
.ib-tab.active {
    background-color: #ffffff;
    color: #0f172a;
    font-weight: 600;
    box-shadow: 0 1px 3px rgba(0, 0, 0, 0.1), 0 1px 2px rgba(0, 0, 0, 0.06);
}

/* 内容卡片区 */
.ib-content {
    background: #ffffff;
    border: 1px solid #e2e8f0;
    border-radius: 12px;
    padding: 1.5rem;
    box-shadow: 0 1px 2px rgba(0, 0, 0, 0.03);
}

/* 显隐控制：不销毁组件实例 */
.ib-panel {
    display: none;
}

.ib-panel.active {
    display: block;
    animation: fadeIn 0.2s ease-out;
}

@keyframes fadeIn {
    from { opacity: 0; transform: translateY(3px); }
    to { opacity: 1; transform: translateY(0); }
}

/* 移动端适配：屏幕较窄时允许横向滚动 */
@media (max-width: 600px) {
    .ib-tabs {
        overflow-x: auto;
        scrollbar-width: none;
    }
    .ib-tabs::-webkit-scrollbar {
        display: none;
    }
}
Use code with caution.

额外 UX 细节建议

• 避免重渲染整个页面：在 Blazor Server 中，父组件（Home.razor）状态改变 _tab 时，默认会触发所有子组件的 OnParametersSet。如果子组件不需要接收父组件参数，建议在各子组件（如 CalcPanel.razor）中重写 protected override bool ShouldRender() => false;（仅在内部状态变化时手动调用 StateHasChanged()），这样可以彻底消除切换 Tab 时的无效 DOM 对比开销。
• 添加图标：在 @Lang.T(...) 前加上轻量图标（如 Bootstrap Icons 或 Lucide Icons），能让医疗/记录类工具的识别度大幅提高。
如果你想进一步优化表单或整体界面，可以告诉我：
• 项目目前是否引入了 UI 库（如 Bootstrap、MudBlazor 或 Tailwind CSS）
• 你的目标使用设备（主要是手机端记录，还是电脑端操作）
我可以帮你把里面的输入框、按钮和间距也统一成更顺手的样式。





@ here are running bash ./print.bash  >/tmp/r1.txt
