## 总体架构与实现蓝图

将现有基于标量 `ActionDurationHours` 与全局钟型曲线的估算，升级为“按 1U 剂量档位分列、15 分钟离散步进”的释放表矩阵 + 多针叠加物理引擎 + 观测值三次样条插值 + 残差回溯与自动回归调参 + DataGrid 联动曲线编辑器。整体仍维持 `InsulinBridge.Core`（纯数学与存储，兼容旧版 SQLite/ADO.NET 约束，不依赖 UI）与 `InsulinBridge.Blazor`（Razor SSR/InteractiveServer + Chart.js + Tabulator）分层边界。

核心设计转变：

* **释放表矩阵化**：不再用单一 `PeakHours` / `ActionDurationHours` 推算所有剂量，而是维护 `DoseReleaseMatrix`（例如剂量档位 `1U, 2U, ..., 15U` 或 `1U..20U` 为列，时间步 `t = 0, 15, 30, ..., 480 min` 最长 8 小时为行，末端强制归零）。
* **多针线性叠加**：用户输入多针时，每针按自身 `Units` 映射到对应释放列（非整数剂量可在相邻 1U 列之间做线性插值），按各自 `TimestampUtc` 对齐到 15 分钟网格后做堆叠求和，得到任意时刻的活跃 IOB 与瞬时释放速率。
* **血糖前向预测与残差闭环**：结合当前体内胰岛素释放/浓度、基础率、ISF 曲线（血糖越高敏感度越低）与碳水影响，推进下一个 15 分钟的预测血糖 $\hat{G}_{t+\Delta t}$；与用户输入的观察值 $G^{\text{obs}}$ 对比记录 `Residual = G_obs - G_pred`，支持手动微调释放列或一键自动回归拟合。
* **观察值平滑与可视化**：观测血糖之间使用自然三次样条（Natural Cubic Spline）插值生成连续参考轨迹；Chart.js 监控图将每一针的释放曲线作为独立彩色堆叠面积图（Stacked Area）渲染，同时叠加总 IOB 曲线、预测血糖线、样条插值观察线与剂量柱状图。

---

## 一、 Domain & Storage 层（`InsulinBridge.Core`）

### 1. 数据模型扩展（`Models.cs`）

* **`DoseReleaseSchedule`**：记录单个剂量档位（`DoseUnits`、`StepMinutes = 15`、`MaxMinutes = 480`、`ReleaseRatesPerMin` 或 `RemainingUnitsByStep` 数组，最后一格固定为 `0`）。
* **`DoseReleaseMatrix`**：包含 `Version`、`StepMinutes`、`MaxMinutes`、`Columns` 字典/列表（按 1U 步进索引），并提供 `GetColumnOrInterpolated(double units)`。
* **`SimulationStepDto`**：单 15 分钟网格点的完整多维行数据：
* `TimestampUtc`、`SlotIndex`
* `ObservedGlucoseMmol`（可空，仅用户输入点有值）、`SplineGlucoseMmol`（三次样条插值结果）
* `PredictedGlucoseMmol`、`ResidualMmol`（`Observed - Predicted`）
* `TotalIobUnits`、`TotalReleaseRatePerHour`
* `PerInjectionIob`（字典：`InjectionId -> 该针在此刻的剩余/释放贡献`，供堆叠面积图与多维表格使用）


* **`RegressionResultDto`**：自动回归输出（迭代次数、RMSE/MAE 下降幅度、更新后的 `DoseReleaseMatrix`、各步残差前后对比）。
* **`CalculationConfig`**：增加 `ReleaseMatrixJson`（或独立表/列存储，保持向后兼容）。

### 2. 释放表与多针叠加引擎（`InsulinCalculator.cs`）

* **矩阵初始化**：用现有 `BuildBellIobCurve` 生成基础钟型，再按剂量档位放大有效窗口（大剂量长、小剂量短，上限 480 分钟/8 小时，尾端置 `0`），归一化为每 15 分钟步的释放份额/剩余量。
* **多针叠加（`BuildMultiInjectionTimeline`）**：
* 对历史注射记录按 `TimestampUtc` 量化到 15 分钟桶（保留精确偏移用于亚步进插值或对齐）。
* 每针独立生成 `series[injectionId]`，计算 `TotalIob`、`Recent3HourInjections`（维持现有 `calc.stackingWarn` 触发后的明细展示能力）与 `EstimateIobDetailed` 兼容输出。


* **前向血糖预测（`SimulateGlucoseTrajectory`）**：
* 在每个 15 分钟步 $k$：

$$\hat{G}_{k+1} = \hat{G}_k + \Delta G_{\text{carb},k} - \Delta G_{\text{insulin},k} + \Delta G_{\text{basalDrift},k}$$



其中 $\Delta G_{\text{insulin},k}$ 由该步释放速率/IOB 增量结合血糖相关 ISF 曲线计算；若存在真实观察值 $G^{\text{obs}}_k$，记录 `Residual = G_obs - G_pred`，并可选择软锚定（Kalman/互补滤波式微调状态或仅作对比保留纯开环预测以便看清偏差）。


* **自然三次样条插值（`CubicSplineInterpolator`）**：
* 对排序后的观察血糖点求解三对角矩阵（Thomas 算法），在 15 分钟网格上输出平滑曲线；对超过设定间隔（如 > 2 小时无观察值）的区间可标记断层，避免跨长空白乱连。



### 3. 自动回归调参器（`ReleaseCurveRegressor`）

* **目标函数**：最小化带正则化的残差平方和：

$$\mathcal{L} = \sum_{k \in \text{Obs}} (G^{\text{obs}}_k - \hat{G}_k)^2 + \lambda_s \sum_{d,t} (r_{d,t+1} - r_{d,t})^2 + \lambda_m \sum_{d} \max(0, \text{Dur}_{d} - \text{Dur}_{d+1})^2$$


* **算法选型**：优先使用**有限差分坐标下降 / Gauss-Newton 阻尼步（Levenberg-Marquardt 简化版）**，只对**实际出现过且存在残差的 1U 剂量列**做参数更新（避免未用列过拟合）：
* 每次迭代对目标列 $d$ 的关键控制点做 $\pm \epsilon$ 扰动，评估前向仿真残差梯度；
* 强制非负、尾端归零、单调性约束（剂量越大时长不减、IOB 结束点为 0）；
* 限制单次最大调整幅度（如每轮不超过 10%），并提供“回退上一步/恢复默认钟型”。



### 4. SQLite 持久化（`SqliteLogStore.cs`）

* 延续现有 WAL 模式与 `legacy-sqlite-ado-net` 规范：
* 新增 `DoseReleaseMatrices (PatientId, DoseUnits, StepMinutes, MaxMinutes, CurveJson, UpdatedAtUtcTicks)` 表，读写均使用显式列名、`$param` 参数绑定与 `UPDATE` 优先、影响行数为 0 再 `INSERT` 的兼容 Upsert 写法。
* 新增 `PredictionResiduals`（可选）用于审计每次自动回归前后的残差快照。



---

## 二、 Settings 页：DataGrid + 联动释放曲线编辑器

你的直觉非常契合这个场景：**用 DataGrid 承载“剂量档位 × 15 分钟释放表”矩阵，选中某一行/某一列即联动高亮并编辑该 1U 剂量的释放曲线**。

### 交互设计

1. **转置视图切换（推荐默认“剂量列 → 曲线联动”）**
* **矩阵 DataGrid（Tabulator 6.x）**：行可设为 `1U, 2U, ..., 15U`（或冻结首列 `Dose (U)`、首行 `00:00, 00:15, ..., 08:00`），单元格显示该 15 分钟槽位的释放量/比例，支持行/列点击选中与热力底色提示。
* **选中联动**：点击 `3U` 列或行后，触发 `[JSInvokable] OnDoseColumnSelected(int doseUnits)`：
* 下方/右侧 **Chart.js 可拖拽曲线**立即切换为 `3U` 的释放曲线（锁定 X 轴、末端归 0）；
* 同时显示该档位的有效时长、峰值时间与与 `2U / 4U` 的对比虚线，方便检查是否符合“剂量大、有效期长”。




2. **多维模拟表格（Timeline Matrix Grid）**
* 紧邻 DataGrid 或放在独立子 Tab，展示 `Time | Obs BG | Spline BG | Pred BG | Residual | Total IOB | Inj #1 | Inj #2 ...`，残差超阈值单元格高亮，点击某行可定位到对应时间点。


3. **手动调参 + 自动回归按钮组**
* `Auto-Regress Curves`（执行 N 轮拟合并显示残差下降曲线/RMSE 前后对比）
* `Smooth Selected Column`（局部平滑当前 1U 列）
* `Reset Column to Bell` / `Undo Regression`



---

## 三、 IOB 与血糖 Chart.js 可视化设计

### 1. 多针堆叠面积图（Per-Injection Stacked Area）

* 在 `chartjs-interop.js` 中为 `initTimeSeriesMonitor` 增加 `injectionSeries` 数组（每针一个 dataset：`stack: 'iob-area'`, `fill: true`, 区分色板如蓝、紫、青、靛蓝）。
* 2 针时呈现 2 个不同颜色的面积堆叠，鼠标悬停可同时看到 `Inj #1 (5U)`、`Inj #2 (3U)` 与合计 `Total IOB`。
* 顶部叠加 `Total IOB` 轮廓线（可选虚线/实线），直观对照释放与残留。

### 2. 血糖多轨迹对比图

* **观察值散点/标记**：用户实际输入的 `Observed BG`。
* **三次样条插值线**：连接观察值的平滑曲线（断点处按阈值断开）。
* **计算预测线**：由多针释放叠加 + ISF 曲线推演出的 `Predicted BG`。
* **残差条/标记（可选副轴或底部带状指示）**：红/绿标识 `Residual` 正负偏移，点击自动回归后可肉眼看到预测线向观察值与样条曲线靠拢。

---

## 四、 分阶段落地顺序与风险控制

1. **Phase 1（Core 数学与矩阵）**：落地 `DoseReleaseMatrix`、`CubicSplineInterpolator`、`EstimateIobDetailed` 多针明细输出与 `SimulateGlucoseTrajectory`；先用 `InsulinBridge.TestConsole` 跑通 2 针叠加与单调性校验。
2. **Phase 2（Storage 兼容落盘）**：扩展 `SqliteLogStore` 矩阵表与兼容 Upsert，验证重启后自定义 1U 列不丢失。
3. **Phase 3（Settings DataGrid + 联动拖拽）**：在 `tabulator-interop.js` 增加矩阵列/行选中回调，绑定 `chartjs-interop.js` 单列拖拽编辑与 `Auto-Regress` 按钮。
4. **Phase 4（Report 多针堆叠面积 + 样条/预测对比）**：升级 `ReportPanel.razor` 与多维模拟表格，校验时区切换（`TimeZoneService`）下堆叠面积与预测线对齐。
5. **安全护栏**：自动回归仅作为**离线分析/调参辅助**，应用结果需在 UI 明确标注残差与校验状态，不绕过现有 `MaxSingleDoseUnits` 与 `calc.stackingWarn` 提示。