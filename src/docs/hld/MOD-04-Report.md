# MOD-04: Time-Series Monitoring, IOB Curve & Regression HLD

## 1. 模块职责
* 渲染多时间窗口（3H / 6H / 12H / 24H / 48H / 72H）血糖与胰岛素综合监控图表。
* 计算并展示 TIR（目标范围时间占比）、均糖、15 分钟采样总 IOB 面积曲线、自然三次样条插值、前向血糖预测及残差自回归预览/应用。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **8 小时历史回溯缓冲区（防左边缘截断）**：计算图表时间窗口 `[FromUtc, ToUtc]` 内的 IOB 曲线时，查询历史注射记录必须向前额外扩展至少 **8 小时**（`FromUtc - 8h`），确保窗口左边缘的活跃 IOB 衰减计算完整准确。
2. **双轴与断点可视化规范**：
   * 左 Y 轴为血糖（`mmol/L`），渲染观测血糖散点/折线（超阈值断点使用 `spanGaps` 虚线连接）、目标血糖带、三次样条曲线及预测血糖曲线。
   * 右 Y 轴为胰岛素单位（`U`），渲染单次注射柱状图（Bar）与 15 分钟网格采样的总 IOB 面积曲线（Area / 堆叠多针 IOB）。
3. **JS Interop 隔离**：所有 Chart.js 与 Luxon 时间轴配置必须封装在 `chartjs-interop.js` 中，Blazor 仅传递序列化后的 DTO 列表，禁止在 C# 中拼接 JS 脚本字符串。
4. **回归安全闭环**：受限自回归优化结果必须先进入 **Preview（预览叠加对比）** 状态，经用户确认点击 Apply 后才持久化更新配置/矩阵并触发 `settings.updated`。

## 3. 关联文件清单
* `src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor`
* `src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js`
* `src/InsulinBridge.Blazor/wwwroot/css/app.css` (图表容器与 KPI 栏样式)

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
