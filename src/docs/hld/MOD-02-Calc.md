# MOD-02: Bolus Calculator & Safety Alert HLD

## 1. 模块职责
* 提供三项合并剂量计算交互（基础胰岛素缺口 + 餐时碳水剂量 + 高血糖校正剂量）。
* 实时展示当前活跃 IOB（Insulin-on-Board）逐针衰减明细悬浮卡，并在注射间隔过短或低血糖风险时触发临床安全提示。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **算法委托**：所有算量与 IOB 衰减逻辑必须调用 `InsulinCalculator.CalculateMergedDose` 与 `EstimateIobDetailed`，**禁止**在 Razor 组件中编写前端重复计算公式。
2. **IOB 扣除显式控制**：是否扣除活跃 IOB 必须由用户显式勾选开关控制（防高胰岛素抵抗或无基础胰岛素过渡期误扣导致高血糖）。
3. **风险可视化与 15-15 规则**：
   * 当 `StackingWarning == true`（距上一针 `< MinIntervalHours`）时，必须渲染醒目熔断警告及近 3h 活跃注射列表。
   * 当输入血糖 `< 3.9 mmol/L` 时，必须展示 **15-15 低血糖急救提示**（15g 快碳 → 等待 15 分钟 → 复测）。
4. **状态同步**：订阅 `ServerEventBus`，当外部新增/删除注射记录时，自动刷新当前 IOB 估值与预警状态。

## 3. 关联文件清单
* `src/InsulinBridge.Blazor/Components/Calc/CalcPanel.razor`
* `src/InsulinBridge.Blazor/Components/Shared/IobHoverBadge.razor`
* `src/InsulinBridge.Blazor/wwwroot/i18n/lang.csv` (涉及 `calc.*` 词条)
* `src/InsulinBridge.Blazor/wwwroot/css/app.css` (IOB tooltip 与警告样式)

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
