namespace InsulinBridge.Core;

public static class RecordTypes
{
    public const string InsulinInject = "insulin inject";
    public const string Checkpoint = "checkpoint";
    public static bool IsValid(string? recordType) => recordType is InsulinInject or Checkpoint;
}

public static class Permissions
{
    public const string RecordsRead = "records.read";
    public const string RecordsWrite = "records.write";
    public const string RecordsDelete = "records.delete";
    public const string DataImport = "data.import";
    public const string DataExport = "data.export";
    public const string SettingsWrite = "settings.write";
    public const string RbacManage = "rbac.manage";
}

public enum UserRole { Viewer, Caregiver, Clinician, Admin }

public sealed record UserContext(string UserId, string TenantId, string PatientId, string DisplayName, IReadOnlySet<UserRole> Roles)
{
    public static UserContext DefaultCaregiver(string patientId = "patient-default") =>
        new("user-caregiver", "tenant-default", patientId, "Caregiver", new HashSet<UserRole> { UserRole.Caregiver });
}

public interface ICurrentUserContext { UserContext Current { get; } void SetUser(UserContext context); }
public interface IRbacPolicy { bool HasPermission(UserContext user, string permission, string patientId); }

public sealed class DefaultRbacPolicy : IRbacPolicy
{
    public bool HasPermission(UserContext user, string permission, string patientId)
    {
        if (string.IsNullOrWhiteSpace(patientId) || (user.PatientId != patientId && !user.Roles.Contains(UserRole.Admin)))
            return false;
        if (user.Roles.Contains(UserRole.Admin))
            return true;
        return permission switch
        {
            Permissions.RecordsRead => user.Roles.Any(r => r is UserRole.Viewer or UserRole.Caregiver or UserRole.Clinician),
            Permissions.RecordsWrite => user.Roles.Any(r => r is UserRole.Caregiver or UserRole.Clinician),
            Permissions.RecordsDelete => user.Roles.Any(r => r is UserRole.Caregiver or UserRole.Clinician),
            Permissions.DataExport => user.Roles.Any(r => r is UserRole.Viewer or UserRole.Caregiver or UserRole.Clinician),
            Permissions.DataImport => user.Roles.Any(r => r is UserRole.Caregiver or UserRole.Clinician),
            Permissions.SettingsWrite => user.Roles.Contains(UserRole.Clinician),
            _ => false
        };
    }
}

public sealed class InMemoryCurrentUserContext : ICurrentUserContext
{
    private UserContext _current = UserContext.DefaultCaregiver();
    public UserContext Current => _current;
    public void SetUser(UserContext context) => _current = context;
}

public sealed record CurvePoint(double Hours, double Value);

public sealed record TimeSeriesPointDto(
    DateTimeOffset TimestampUtc,
    double? Value,
    string? RecordType = null,
    string? Purpose = null);

public sealed record InjectionRecord(long Id, string PatientId, string RecordType, DateTimeOffset TimestampUtc, double Units, double CarbsGrams, double DurationHours, double GlucoseMmol, string Purpose, string DedupeKey);
public sealed record InjectionCreateCommand(string PatientId, string RecordType, DateTimeOffset TimestampUtc, double Units, double CarbsGrams, double DurationHours, double GlucoseMmol, string Purpose);
public sealed record DailySummary(string PatientId, string DateKey, int DataPointCount, int CheckpointCount, int InjectionCount, double TotalInsulinUnits, long UpdatedAtUtcTicks);

public sealed record CalculationConfig(
    string PatientId,
    double BasalRatePerHour = 1.0,
    double IcrGramsPerUnit = 5.0,
    double CorrectionFactorMmolPerUnit = 4.0,
    double TargetGlucoseMmol = 7.0,
    double MaxSingleDoseUnits = 15.0,
    double ActionDurationHours = 4.0,
    double PeakHours = 1.5,
    double MinIntervalHours = 3.5,
    string TimeZoneId = "America/Toronto",
    string IobCurveJson = "",
    string IsfCurveJson = "",
    string DoseDurationCurveJson = "");

public sealed record IobDetailItem(
    long Id,
    DateTimeOffset TimestampUtc,
    double Units,
    double ElapsedHours,
    double DurationHours,
    double RemainingRatio,
    double RemainingUnits,
    double DecayRateUnitsPerHour,
    bool IsNearPeak,
    string Purpose);

public sealed record IobEstimateResult(
    double TotalIob,
    IReadOnlyList<IobDetailItem> Details,
    IReadOnlyList<IobDetailItem> Recent3HourInjections,
    double? NearestElapsedHours,
    bool IsStackingBlocked);

public sealed record CalcRequest(double CurrentGlucoseMmol, double CarbsGrams, double BasalWindowHours, bool SubtractIob);

public sealed record CalcResultDto(
    double BasalGapUnits,
    double MealUnits,
    double CorrectionUnits,
    double SubtractedIobUnits,
    double FinalSuggestedUnits,
    double EffectiveIsf,
    bool WasClamped,
    bool StackingWarning,
    bool IsHypoRisk);

public sealed record AppendResult(string Status, InjectionRecord? Record);
public sealed record ImportError(int Line, string Reason);
public sealed record ImportResult(int Total, int Inserted, int Duplicates, IReadOnlyList<ImportError> Errors, IReadOnlyList<string> AffectedDates);
public sealed record BridgeEvent(long EventId, string Type, string PatientId, string PayloadJson, DateTimeOffset OccurredAtUtc);
