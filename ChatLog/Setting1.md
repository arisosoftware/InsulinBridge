这套需求本质上是把现有的“单点标量估算”升级为**离散时间网格（15 分钟步进）上的多针叠加仿真 + 观测插值 + 残差反演（自动回归）**。结合你现有的分层架构（`InsulinBridge.Core` 纯数学、SQLite WAL、Tabulator 6.x、Chart.js），我打算按下面 6 个模块来实现：

### 1. 1U 分档释放矩阵与多维预测引擎（`InsulinBridge.Core`）

* **数据结构（`Models.cs`）**：
* `DoseReleaseSchedule(int DoseUnits, double StepMinutes, IReadOnlyList<double> Weights)`：按 `1U` 间隔（如 `1U, 2U, ..., 15U`）保存各自直到归零的 15 分钟释放权重数组（末尾强制 `0`）。
* `SimulationStep(DateTimeOffset TimestampUtc, double TotalActiveInsulin, double PredictedBgMmol, double? ObservedBgMmol, double? SplineBgMmol, double? ResidualMmol)`。
* `ResidualRecord(long Id, DateTimeOffset TimestampUtc, double ObservedBg, double PredictedBg, double Diff, string Source)`。


* **多针叠加（Superposition）**：对历史每笔 `InsulinInject`，按剂量映射到对应 `1U` 分档（超出最大档位可做线性外推或 clamp），将其 15 分钟释放序列对齐到全局时间轴后逐格相加，得到任意时刻 `t` 的总胰岛素浓度与分针贡献向量。
* **观测值三次样条插值（Cubic Spline）**：在 `InsulinCalculator` 中实现自然/Clamped 三次样条（按 Unix 秒/分钟建三对角矩阵求解），仅用于把离散的血糖观察值连成平滑参考曲线，不污染原始观测点标记。
* **下一 15 分钟血糖递推**：结合当前/上一拍 `BG`、碳水吸收、基础率、叠加胰岛素浓度与 `ISF(BG)` 折线，生成 `PredictedBg`；若某时刻有用户输入的 `ObservedBg`，计算 `Diff = PredictedBg - ObservedBg` 并落库。

### 2. 自动回归 / 参数反演按钮（`Auto-Regress`）

* **目标函数**：最小化带正则项的残差平方和：

$$\mathcal{L} = \sum (BG_{\text{pred}} - BG_{\text{obs}})^2 + \lambda_1 \Vert{}D^2 w\Vert{}_2^2 + \lambda_2 (w_{\text{end}} - 0)^2$$



其中 $D^2 w$ 抑制折线锯齿（保持钟型平滑），末端惩罚保证到达释放终点归零。
* **求解策略（确定性、快、可控）**：先做**坐标下降 / 块坐标搜索**（每次只调受影响最大的 `1U` 档位或相邻 1~2 个 15 分钟桶，步长自适应），再在安全边界内做小步长梯度修正；支持“试算预览（显示前后 RMSE/MAE 与最大 Diff）”后再点应用，防止自动回归把噪声拟合进曲线。

### 3. SQLite 持久化（兼容旧版 SQLite）

* 新增 `DoseReleaseSchedules`（存 `PatientId, DoseUnits, StepMinutes, WeightsJson, UpdatedAtUtcTicks`）与 `PredictionResiduals`（存 `PatientId, TimestampUtc, ObservedBg, PredictedBg, Diff, CurveVersion`）。
* 读写严格沿用你项目里的兼容模式：显式列名、`$param` 绑定、事务内先 `UPDATE` 再按 `affected == 0` 执行 `INSERT`，不使用 `ON CONFLICT ... DO UPDATE`、窗口函数或 `RETURNING`。

### 4. Settings 页 DataGrid + 单列曲线联动

* **网格形态**：用现有 `TabulatorInterop` 渲染多维释放表——行是 `00:15, 00:30, ...`（或 `t+15m` 直到最大释放时长），列是 `1U, 2U, 3U ...`（可加行头显示每列总和/终点）。
* **列选中联动**：在 `tabulator-interop.js` 绑定 `columnClick`（及单元格编辑回调 `cellEdited`），把选中的 `doseUnits` 通过 `[JSInvokable]` 回传给 `SettingsPanel`，右侧/下方 Chart.js 立即切换到该剂量列的释放曲线（支持拖拽微调并写回该列）。

### 5. IOB & BG 叠加面积图与预测对比（`ReportPanel` + `chartjs-interop.js`）

* **IOB 堆叠面积图**：每笔注射独立成一个 dataset（按注入 ID 分配区分度高的色板），开启 `stacked: true` 与 `fill: true`，直观看出多针叠加后的总量与各自衰减尾巴；同时叠加一条总 IOB 轮廓线。
* **BG 对比层**：同一时间轴（Luxon `America/Toronto`、`type: 'time'`、保留缺口断层）叠加三类图层：
1. 观察值散点 + 三次样条插值线；
2. 计算预测值折线（虚线/实线区分）；
3. 残差标注（如 `Diff` 柱状或悬浮提示，高亮超阈值偏差点）。



### 6. 落地顺序

1. **Core 数学层**：先补 `DoseReleaseSchedule`、多针叠加、三次样条、15 分钟递推与 `Auto-Regress` 单元测试（可在 `TestConsole` 先跑通）。
2. **存储与事件**：加两张 SQLite 表与 `settings.updated` / `residuals.updated` 载荷。
3. **Settings DataGrid + 曲线联动**：列点击选列、单列编辑、同步到 `SaveAsync`。
4. **Report 叠加面积图与残差面板**：先出多针堆叠面积 + 预测/观测对比，再接一键自动回归触发。

你希望先从哪一步开始动手（例如先写 `InsulinCalculator` 的多针叠加 + 三次样条 + 自动回归算法，还是先做 `SettingsPanel` 的 Tabulator 列联动）？