# MOD-01: Domain Math & SQLite Storage HLD

## 1. 模块职责
* **零 UI 依赖**：提供纯 C# 确定性算子（去重键、1U×15min 释放矩阵多针叠加、IOB 衰减、前向 15min 血糖预测、残差计算与受限自回归优化、三项合并算量）。
* **并发与幂等持久化**：基于 SQLite WAL 模式管理 `Injections`、`DailySummaries`、`CalcConfigs`、版本化释放矩阵及预测残差记录，按 `PatientId` 串行化写入事务。

## 2. Skill Points 强制约束 (AI Coding Rules)
1. **Legacy SQLite (< 3.24) 语法铁律**：
   * 必须保留 `SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());`，**禁止**引入 `SQLitePCL.Batteries.Init()` 或 `e_sqlite3`。
   * **严禁使用 SQLite 3.24+ 语法**：禁止 `ON CONFLICT (...) DO UPDATE/DO NOTHING`、禁止窗口函数 (`OVER`/`ROW_NUMBER`)、禁止 `RETURNING` 子句、禁止 `DROP/RENAME COLUMN`、禁止 `UPDATE ... FROM`、禁止 JSON 操作符 (`->`/`->>`)。
   * **标准 Upsert 范式**：在 `SqliteTransaction` 内先执行 `UPDATE ... WHERE <key>`，判断 `ExecuteNonQueryAsync() == 0` 后再执行显式列名的 `INSERT INTO <table> (<cols>) VALUES (...)`。
   * **自增 ID 获取**：统一使用 `SELECT last_insert_rowid();`。
   * **参数与异步**：参数统一使用 `$param` 前缀绑定，所有 ADO.NET 异步调用必须传递 `CancellationToken`。
2. **去重键算法契约**：`BuildDedupeKey` 必须按 5 分钟时间桶（`Floor(unixSeconds / 300) * 300`）拼接 `PatientId|RecordType|Bucket|Units:F2|Glucose:F1` 后计算 SHA256，防止同时间窗内 `checkpoint` 与 `insulin inject` 互相覆盖。
3. **临床安全钳位**：合并算量必须支持单针硬上限 `MaxSingleDoseUnits` 钳位，并输出 `WasClamped` 标志；`EstimateIobDetailed` 必须计算最近一针间隔是否小于 `MinIntervalHours` 以触发熔断标志。

## 3. 关联文件清单
* `src/InsulinBridge.Core/Models.cs`
* `src/InsulinBridge.Core/IInjectionStore.cs`
* `src/InsulinBridge.Core/InsulinCalculator.cs`
* `src/InsulinBridge.Core/SqliteLogStore.cs`
* `src/InsulinBridge.TestConsole/` (所有校验用例)

---
*This is for informational purposes only. For medical advice or diagnosis, consult a professional. AI responses may include mistakes.*
