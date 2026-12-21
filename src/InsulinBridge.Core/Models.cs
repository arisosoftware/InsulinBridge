namespace InsulinBridge.Core;

public static class RecordTypes
{
    public const string InsulinInject = "insulin inject";
    public const string Checkpoint = "checkpoint";

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return InsulinInject;
        var v = value.Trim().ToLowerInvariant();
        if (v is "checkpoint" or "cp" or "check" or "glucose" or "bg")
            return Checkpoint;
        return InsulinInject;
    }
}

public sealed record InjectionRecord(
    Guid Id,
    DateTimeOffset Timestamp,
    double Units,
    double DurationHours,
    double CarbsGrams,
    string Purpose,
    double GlucoseMmol,
    string RecordType = RecordTypes.InsulinInject
);

public sealed record IobDetailItem(
    Guid Id,
    DateTimeOffset Timestamp,
    double Units,
    double ElapsedHours,
    double DurationHours,
    double RemainingRatio,
    double RemainingUnits,
    string Purpose
);

public sealed record IobEstimateResult(
    double TotalIob,
    IReadOnlyList<IobDetailItem> Details
);

public sealed record DailySummary(
    string DateKey,
    int DataPointCount,
    int InjectionCount,
    int CheckpointCount,
    double TotalInsulinUnits,
    DateTimeOffset UpdatedAt
);

public sealed record CalculationConfig(
    double WeightKg = 50.0,
    double BasalRatePerHour = 1.0,
    double CarbsPerUnitIcr = 5.0,
    double TargetGlucoseMmol = 7.5,
    double CorrectionFactorMmolPerUnit = 3.5,
    double DurationHours = 5.0,
    double PeakHours = 1.5,
    double MinSpacingHours = 3.5,
    double MaxSingleDoseUnits = 12.0
);

public sealed record DoseCalculationRequest(
    DateTimeOffset AtTime,
    double CurrentGlucoseMmol,
    double CarbsGrams,
    double CoverageHours
);

public sealed record DoseCalculationResult(
    double BasalDose,
    double BolusDose,
    double CorrectionDose,
    double RecommendedTotal,
    double EstimatedIob,
    IReadOnlyList<IobDetailItem> IobDetails,
    double? HoursSinceLastInjection,
    IReadOnlyList<string> Warnings
);

public sealed record AppendResult(
    bool Inserted,
    bool IsDuplicate,
    InjectionRecord Record
);
