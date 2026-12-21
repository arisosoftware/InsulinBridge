using InsulinBridge.Core;

var cfg = new CalculationConfig();
var t0 = new DateTimeOffset(2026, 11, 22, 18, 0, 0, TimeSpan.FromHours(-5));

var r1 = InsulinCalculator.CalculateMergedDose(
    new DoseCalculationRequest(t0, 13.4, 30, 3), [], cfg);
Assert(r1.BasalDose + r1.BolusDose >= 9.0, "晚餐合并拆解校验");
Assert(r1.Warnings.Count == 0, "无重叠时不应触发预警");

var history = new[]
{
    new InjectionRecord(Guid.NewGuid(), t0, 9.0, 5.0, 30, "晚餐", 13.4)
};
var r2 = InsulinCalculator.CalculateMergedDose(
    new DoseCalculationRequest(t0.AddMinutes(45), 15.0, 0, 2), history, cfg);
Assert(r2.Warnings.Any(w => w.Contains("重叠预警")), "短间隔应触发重叠预警");

var r3 = InsulinCalculator.CalculateMergedDose(
    new DoseCalculationRequest(t0.AddHours(2), 3.6, 0, 1), history, cfg);
Assert(r3.Warnings.Any(w => w.Contains("低血糖优先")), "低血糖应触发优先提示");

string tempDb = Path.Combine(Path.GetTempPath(), $"insulin_test_{Guid.NewGuid():N}.db");
try
{
    IInjectionStore store = new SqliteLogStore(tempDb);
    var rA = new InjectionRecord(Guid.NewGuid(), t0, 9.0, 5.0, 30, "晚餐合并", 13.4);
    var rB = new InjectionRecord(Guid.NewGuid(), t0.AddMinutes(2), 9.0, 5.0, 30, "晚餐合并(重试)", 13.4);
    var rC = new InjectionRecord(Guid.NewGuid(), t0.AddHours(4), 5.5, 5.0, 0, "睡前基础", 10.0);

    var ins1 = store.AppendDeduplicated(rA);
    var ins2 = store.AppendDeduplicated(rB);
    var ins3 = store.AppendDeduplicated(rC);

    Assert(ins1.Inserted && !ins2.Inserted && ins2.IsDuplicate, "SQLite 5分钟窗口去重");
    var ranged = store.QueryRange(t0.AddMinutes(-1), t0.AddHours(1), deduplicate: true);
    Assert(ranged.Count == 1 && Math.Abs(ranged[0].CarbsGrams - 30) < 0.01 && ins3.Inserted, "SQLite 时间范围与碳水查询");

    var updated = rA with { Units = 9.5, Purpose = "晚餐合并(已修正)" };
    Assert(store.UpdateById(updated), "SQLite 按 ID 更新");
    Assert(store.DeleteById(rC.Id) && !store.DeleteById(rC.Id), "SQLite 按 ID 删除");
}
finally
{
    if (File.Exists(tempDb)) File.Delete(tempDb);
}

Console.WriteLine("ALL TESTS PASSED.");

static void Assert(bool cond, string name)
{
    if (!cond) throw new InvalidOperationException($"FAILED: {name}");
    Console.WriteLine($"[PASS] {name}");
}
