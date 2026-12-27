namespace InsulinBridge.Core;

public interface IInjectionStore
{
    Task InitializeAsync(CancellationToken ct = default);
    Task<AppendResult> AppendDeduplicatedAsync(InjectionCreateCommand cmd , CancellationToken ct = default);
    Task<bool> UpdateAsync(long id , string patientId , InjectionCreateCommand cmd , CancellationToken ct = default);
    Task<bool> DeleteAsync(long id , string patientId , CancellationToken ct = default);
    Task<IReadOnlyList<InjectionRecord>> QueryRangeAsync(string patientId , DateTimeOffset? fromUtc = null , DateTimeOffset? toUtc = null , string? recordType = null , bool dedupe = false , int? limit = null , CancellationToken ct = default);
    Task<ImportResult> ImportRecordsAsync(string patientId , IEnumerable<(int Line , InjectionCreateCommand Cmd)> rows , CancellationToken ct = default);
    Task<DailySummary> GetOrComputeDailySummaryAsync(string patientId , string dateKey , CancellationToken ct = default);
    Task<CalculationConfig> GetConfigAsync(string patientId , CancellationToken ct = default);
    Task SaveConfigAsync(CalculationConfig config , CancellationToken ct = default);
}
