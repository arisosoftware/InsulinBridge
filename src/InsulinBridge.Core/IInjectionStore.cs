namespace InsulinBridge.Core;

public interface IInjectionStore
{
    IReadOnlyList<InjectionRecord> LoadAll();

    IReadOnlyList<InjectionRecord> QueryRange(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        bool deduplicate = true,
        int bucketMinutes = 5,
        string? recordType = null);

    AppendResult AppendDeduplicated(InjectionRecord record, int bucketMinutes = 5);

    bool UpdateById(InjectionRecord record);

    bool DeleteById(Guid id);

    DailySummary GetOrComputeDailySummary(string dateKey);

    DailySummary RecomputeDailySummary(string dateKey);
}
