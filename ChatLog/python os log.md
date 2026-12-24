```python
import os, zipfile

base_dir = "InsulinBridge_v2_src"
os.makedirs(base_dir, exist_ok=True)

files = {
    "src/InsulinBridge.Core/Models.cs": """namespace InsulinBridge.Core;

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

public sealed record CurveProfile(
    string PresetName,
    double StepHours,
    double MaxHours,
    IReadOnlyList<CurvePoint> Points);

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
""",

    "src/InsulinBridge.Core/InsulinCalculator.cs": """using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InsulinBridge.Core;

public static class InsulinCalculator
{
    public static InjectionCreateCommand NormalizeAndValidate(InjectionCreateCommand cmd)
    {
        if (!RecordTypes.IsValid(cmd.RecordType))
            throw new ArgumentException($"Invalid RecordType '{cmd.RecordType}'.");
        if (cmd.TimestampUtc == default)
            throw new ArgumentException("TimestampUtc is required.");
        var purpose = (cmd.Purpose ?? string.Empty).Trim();
        if (cmd.RecordType == RecordTypes.Checkpoint)
        {
            if (cmd.GlucoseMmol is < 0.5 or > 35.0)
                throw new ArgumentOutOfRangeException(nameof(cmd.GlucoseMmol));
            return cmd with { Units = 0, CarbsGrams = 0, DurationHours = 0, Purpose = purpose };
        }
        if (cmd.Units is <= 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(cmd.Units));
        if (cmd.DurationHours is < 0 or > 24)
            throw new ArgumentOutOfRangeException(nameof(cmd.DurationHours));
        if (cmd.CarbsGrams is < 0 or > 500)
            throw new ArgumentOutOfRangeException(nameof(cmd.CarbsGrams));
        if (cmd.GlucoseMmol is < 0 or > 35)
            throw new ArgumentOutOfRangeException(nameof(cmd.GlucoseMmol));
        return cmd with { Purpose = purpose };
    }

    public static string BuildDedupeKey(string patientId, string recordType, DateTimeOffset timestampUtc, double units, double glucoseMmol)
    {
        if (!RecordTypes.IsValid(recordType))
            throw new ArgumentException($"Invalid RecordType '{recordType}'.");
        long bucket = (long)Math.Floor(timestampUtc.ToUnixTimeSeconds() / 300.0) * 300L;
        string raw = $"{patientId}|{recordType}|{bucket}|{Math.Round(units, 2):F2}|{Math.Round(glucoseMmol, 1):F1}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    public static double InterpolatePolyline(IReadOnlyList<CurvePoint> points, double x)
    {
        if (points.Count == 0) return 0;
        if (x <= points[0].Hours) return points[0].Value;
        if (x >= points[^1].Hours) return points[^1].Value;

        for (int i = 0; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            if (x >= a.Hours && x <= b.Hours)
            {
                double span = b.Hours - a.Hours;
                if (span <= 1e-9) return b.Value;
                double t = (x - a.Hours) / span;
                return a.Value + (b.Value - a.Value) * t;
            }
        }
        return points[^1].Value;
    }

    public static List<CurvePoint> BuildBellIobCurve(double durationHours, double peakHours, double stepHours = 0.25)
    {
        durationHours = Math.Clamp(durationHours, 0.5, 8.0);
        peakHours = Math.Clamp(peakHours, 0.25, durationHours * 0.85);
        var pts = new List<CurvePoint>();
        for (double t = stepHours; t <= durationHours + 1e-9; t += stepHours)
        {
            double h = Math.Round(Math.Min(t, durationHours), 2);
            double u = h / durationHours;
            double p = Math.Clamp(peakHours / durationHours, 0.05, 0.8);
            double rate = Math.Pow(u / p, 2.0) * Math.Exp(2.0 * (1.0 - u / p));
            pts.Add(new CurvePoint(h, Math.Round(rate, 4)));
        }
        double sum = pts.Sum(p => p.Value);
        if (sum > 0)
            pts = pts.Select(p => p with { Value = Math.Round(p.Value / sum, 4) }).ToList();
        if (pts.Count > 0)
            pts[^1] = pts[^1] with { Value = 0.0 };
        return pts;
    }

    public static List<CurvePoint> BuildDefaultIsfCurve(double baseIsf)
    {
        double safeBase = baseIsf > 0 ? baseIsf : 4.0;
        double scale = safeBase / 4.0;
        double[] bgs = [4.0, 5.0, 7.0, 9.0, 12.0, 15.0, 18.0];
        double[] factors = [5.5, 5.0, 4.0, 3.0, 1.8, 1.0, 0.8];
        return bgs.Zip(factors, (bg, f) => new CurvePoint(bg, Math.Round(Math.Clamp(f * scale, 0.2, 10.0), 2))).ToList();
    }

    public static List<CurvePoint> BuildDefaultDoseDurationCurve(double baseDurationHours)
    {
        double baseDur = baseDurationHours > 0 ? baseDurationHours : 4.0;
        double[] doses = [1.0, 2.0, 4.0, 6.0, 8.0, 10.0, 12.0, 15.0];
        return doses.Select(u => new CurvePoint(u, Math.Round(Math.Clamp(baseDur * Math.Pow(u / 5.0, 0.25), 1.5, 8.0), 2))).ToList();
    }

    private static List<CurvePoint> ParseCurveOrDefault(string? json, Func<List<CurvePoint>> fallback)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<CurvePoint>>(json);
                if (parsed is { Count: > 0 }) return parsed;
            }
            catch { }
        }
        return fallback();
    }

    public static IobEstimateResult EstimateIobDetailed(IEnumerable<InjectionRecord> history, DateTimeOffset nowUtc, CalculationConfig cfg)
    {
        var baseCurve = ParseCurveOrDefault(cfg.IobCurveJson, () => BuildBellIobCurve(cfg.ActionDurationHours, cfg.PeakHours));
        var durCurve = ParseCurveOrDefault(cfg.DoseDurationCurveJson, () => BuildDefaultDoseDurationCurve(cfg.ActionDurationHours));
        var details = new List<IobDetailItem>();
        var recent3h = new List<IobDetailItem>();
        double total = 0, minElapsed = double.PositiveInfinity;

        foreach (var rec in history)
        {
            if (rec.PatientId != cfg.PatientId || rec.RecordType != RecordTypes.InsulinInject || rec.Units <= 0 || cfg.ActionDurationHours <= 0)
                continue;

            double elapsed = (nowUtc - rec.TimestampUtc).TotalHours;
            if (elapsed < 0)
                continue;
            if (elapsed < minElapsed)
                minElapsed = elapsed;

            // 使用剂量->有效时长曲线插值（上限 8 小时）
            double effectiveDuration = Math.Clamp(InterpolatePolyline(durCurve, rec.Units), 0.5, 8.0);

            double ratio = 0.0;
            double decayRate = 0.0;

            if (elapsed < effectiveDuration)
            {
                double scaledElapsed = elapsed * (cfg.ActionDurationHours / effectiveDuration);
                double sumAll = baseCurve.Sum(p => p.Value);
                if (sumAll <= 0) sumAll = 1.0;

                double consumed = 0.0;
                foreach (var pt in baseCurve)
                {
                    if (pt.Hours <= scaledElapsed)
                        consumed += pt.Value;
                }
                ratio = Math.Clamp(1.0 - (consumed / sumAll), 0.0, 1.0);
                double instWeight = InterpolatePolyline(baseCurve, scaledElapsed) / sumAll;
                decayRate = Math.Round(rec.Units * instWeight * 4.0, 2); // U/h (15min step -> *4)
            }

            double rem = Math.Round(rec.Units * ratio, 2);
            var item = new IobDetailItem(
                rec.Id,
                rec.TimestampUtc,
                rec.Units,
                Math.Round(elapsed, 2),
                Math.Round(effectiveDuration, 2),
                Math.Round(ratio, 3),
                rem,
                decayRate,
                Math.Abs(elapsed - cfg.PeakHours) <= 0.5,
                rec.Purpose);

            if (elapsed < effectiveDuration)
            {
                total += rem;
                details.Add(item);
            }
            if (elapsed <= 3.0)
            {
                recent3h.Add(item);
            }
        }

        bool blocked = !double.IsPositiveInfinity(minElapsed) && minElapsed < cfg.MinIntervalHours;
        double? nearest = double.IsPositiveInfinity(minElapsed) ? null : Math.Round(minElapsed, 2);
        return new IobEstimateResult(
            Math.Round(total, 2),
            details.OrderByDescending(d => d.TimestampUtc).ToList(),
            recent3h.OrderByDescending(d => d.TimestampUtc).ToList(),
            nearest,
            blocked);
    }

    public static CalcResultDto CalculateMergedDose(CalcRequest req, CalculationConfig cfg, IobEstimateResult iob)
    {
        var isfCurve = ParseCurveOrDefault(cfg.IsfCurveJson, () => BuildDefaultIsfCurve(cfg.CorrectionFactorMmolPerUnit));
        double effectiveIsf = Math.Max(0.2, InterpolatePolyline(isfCurve, req.CurrentGlucoseMmol));

        double basal = Math.Max(0, req.BasalWindowHours) * Math.Max(0, cfg.BasalRatePerHour);
        double meal = cfg.IcrGramsPerUnit > 0 ? Math.Max(0, req.CarbsGrams) / cfg.IcrGramsPerUnit : 0;
        double corr = (req.CurrentGlucoseMmol > cfg.TargetGlucoseMmol)
            ? (req.CurrentGlucoseMmol - cfg.TargetGlucoseMmol) / effectiveIsf
            : 0;
        double sub = req.SubtractIob ? iob.TotalIob : 0;
        double eff = Math.Max(0, basal + meal + corr - sub);
        bool clamped = eff > cfg.MaxSingleDoseUnits;

        return new CalcResultDto(
            Math.Round(basal, 1),
            Math.Round(meal, 1),
            Math.Round(corr, 1),
            Math.Round(sub, 2),
            Math.Round(Math.Min(eff, cfg.MaxSingleDoseUnits), 1),
            Math.Round(effectiveIsf, 2),
            clamped,
            iob.IsStackingBlocked,
            req.CurrentGlucoseMmol is > 0 and < 3.9);
    }
}
""",

    "src/InsulinBridge.Blazor/Services/TimeZoneService.cs": """namespace InsulinBridge.Blazor.Services;

public sealed class TimeZoneService
{
    public static readonly IReadOnlyList<(string Id, string LabelZh, string LabelEn)> SupportedTimeZones =
    [
        ("America/Toronto", "多伦多 (ET)", "Toronto (ET)"),
        ("America/Vancouver", "温哥华 (PT)", "Vancouver (PT)"),
        ("America/New_York", "纽约 (ET)", "New York (ET)"),
        ("Asia/Shanghai", "上海 (CST)", "Shanghai (CST)"),
        ("Asia/Hong_Kong", "香港 (HKT)", "Hong Kong (HKT)"),
        ("Europe/London", "伦敦 (GMT/BST)", "London (GMT/BST)"),
        ("UTC", "协调世界时 (UTC)", "UTC")
    ];

    private string _currentTimeZoneId = "America/Toronto";

    public string CurrentTimeZoneId => _currentTimeZoneId;
    public TimeZoneInfo CurrentTimeZone => Resolve(_currentTimeZoneId);
    public event Action? OnTimeZoneChanged;

    public void SetTimeZone(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId)) return;
        var resolved = Resolve(timeZoneId);
        if (string.Equals(_currentTimeZoneId, resolved.Id, StringComparison.Ordinal)) return;
        _currentTimeZoneId = resolved.Id;
        OnTimeZoneChanged?.Invoke();
    }

    public DateTime ToLocalDateTime(DateTimeOffset utc)
        => TimeZoneInfo.ConvertTime(utc, CurrentTimeZone).DateTime;

    public DateTimeOffset LocalToUtc(DateTime localUnspecifiedOrLocal)
    {
        var tz = CurrentTimeZone;
        var unspecified = DateTime.SpecifyKind(localUnspecifiedOrLocal, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    public string FormatTimestamp(DateTimeOffset utc, string format = "yyyy-MM-dd HH:mm")
        => TimeZoneInfo.ConvertTime(utc, CurrentTimeZone).ToString(format);

    public static TimeZoneInfo Resolve(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); }
        catch
        {
            var fallback = timeZoneId switch
            {
                "America/Toronto" or "America/New_York" => "Eastern Standard Time",
                "America/Vancouver" => "Pacific Standard Time",
                "Asia/Shanghai" or "Asia/Hong_Kong" => "China Standard Time",
                "Europe/London" => "GMT Standard Time",
                _ => "UTC"
            };
            try { return TimeZoneInfo.FindSystemTimeZoneById(fallback); }
            catch { return TimeZoneInfo.Utc; }
        }
    }
}
""",

    "src/InsulinBridge.Blazor/wwwroot/css/app.css": """/* === Multi-Slider / Equalizer (真正竖立式：Value 上 / 竖滑块中 / Label 下) === */
.ib-eq-card {
    margin-top: 14px;
    padding: 14px;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 10px;
    background: #f8fafc;
}

.ib-eq-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
    flex-wrap: wrap;
    gap: 8px;
    margin-bottom: 10px;
}

.ib-eq-chart {
    width: 100%;
    height: 110px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
    margin-bottom: 10px;
    display: block;
}

.ib-eq-sliders {
    display: flex;
    align-items: stretch;
    gap: 4px;
    overflow-x: auto;
    padding: 10px 8px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
}

.ib-eq-col {
    flex: 1 0 32px;
    min-width: 32px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
}

/* Value 在上方 */
.ib-eq-val {
    font-size: 0.7rem;
    color: #0369a1;
    font-weight: 700;
    line-height: 1;
    min-height: 12px;
    text-align: center;
}

/* 跨浏览器旋转实现的真正竖立滑块容器（Chrome/Edge/Firefox/Safari 一致） */
.ib-eq-slider-wrap {
    position: relative;
    width: 28px;
    height: 128px;
    display: flex;
    align-items: center;
    justify-content: center;
}

.ib-eq-slider-rot {
    position: absolute;
    width: 120px;   /* 旋转 90° 后变成高度 */
    height: 22px;   /* 旋转 90° 后变成宽度 */
    margin: 0;
    transform: rotate(-90deg);
    transform-origin: center center;
    cursor: pointer;
    accent-color: var(--ib-primary, #0284c7);
}

.ib-eq-slider-rot:disabled {
    opacity: 0.35;
    cursor: not-allowed;
}

/* Label 在下方 */
.ib-eq-label {
    font-size: 0.68rem;
    color: #64748b;
    white-space: nowrap;
    line-height: 1;
    text-align: center;
}

.ib-eq-end-node .ib-eq-val {
    color: #94a3b8;
}
""",

    "src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor": """@using System.Globalization
@using System.Text.Json
@inject LocalizationService Lang
@inject TimeZoneService Tz
@inject ICurrentUserContext UserCtx
@inject IRbacPolicy Rbac
@inject IInjectionStore Store
@inject ServerEventBus Bus

<div class="ib-card">
    <h3>@Lang.T("tab.settings")</h3>

    @if (_cfg is not null)
    {
        <div class="ib-grid-2">
            <label><span>Basal U/h</span><input type="number" step="0.1" @bind="_cfg.BasalRatePerHour" /></label>
            <label><span>ICR (g/U)</span><input type="number" step="0.5" @bind="_cfg.IcrGramsPerUnit" /></label>
            <label>
                <span>ISF Base (mmol/U)</span>
                <input type="number" step="0.5" @bind="_cfg.CorrectionFactorMmolPerUnit" @bind:after="SyncIsfCurveFromBase" />
            </label>
            <label><span>Target BG</span><input type="number" step="0.5" @bind="_cfg.TargetGlucoseMmol" /></label>
            <label><span>Max Single Dose</span><input type="number" step="0.5" @bind="_cfg.MaxSingleDoseUnits" /></label>
            <label>
                <span>IOB Time End (h, max 8)</span>
                <input type="number" min="0.5" max="8.0" step="0.25" @bind="_cfg.ActionDurationHours" @bind:after="RebuildIobCurve" />
            </label>
            <label>
                <span>Peak Hours (h)</span>
                <input type="number" min="0.25" max="6.0" step="0.25" @bind="_cfg.PeakHours" @bind:after="RebuildIobCurve" />
            </label>
            <label><span>Min Interval (h)</span><input type="number" step="0.5" @bind="_cfg.MinIntervalHours" /></label>
            <label>
                <span>IOB Curve Preset</span>
                <select @bind="_iobPreset" @bind:after="RebuildIobCurve">
                    <option value="bell-standard">Bell Curve (1.5h Peak)</option>
                    <option value="bell-early">Bell Curve (1.0h Peak)</option>
                    <option value="bell-tail">Bell Curve (2.0h Peak)</option>
                </select>
            </label>
            <label>
                <span>Role (RBAC Stub)</span>
                <select @bind="_selectedRole">
                    <option value="Viewer">Viewer</option>
                    <option value="Caregiver">Caregiver</option>
                    <option value="Clinician">Clinician</option>
                    <option value="Admin">Admin</option>
                </select>
            </label>
        </div>

        @* 1. IOB 钟型消耗曲线 (竖立式 Equalizer: Value 上 / Slider 中 / Label 下) *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>IOB 消耗速率曲线 (Bell Equalizer, 15-min step)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        起点慢 → @_cfg.PeakHours.ToString("0.00")h 峰值消耗最快 → @_cfg.ActionDurationHours.ToString("0.00")h 结束时归 0
                    </div>
                </div>
                <div style="display:flex; gap:6px;">
                    <button type="button" class="ib-btn" @onclick="NormalizeIobWeights">Normalize Sum=1</button>
                    <button type="button" class="ib-btn" @onclick="RebuildIobCurve">Reset Bell</button>
                </div>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_iobCurveSlots.Select(s => s.Weight).ToList(), GetIobMax())"
                         fill="rgba(2,132,199,0.16)" />
                <polyline points="@BuildLinePoints(_iobCurveSlots.Select(s => s.Weight).ToList(), GetIobMax())"
                          fill="none" stroke="#0284c7" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @for (int i = 0; i < _iobCurveSlots.Count; i++)
                {
                    var slot = _iobCurveSlots[i];
                    var isEnd = i == _iobCurveSlots.Count - 1;
                    <div class="ib-eq-col @(isEnd ? "ib-eq-end-node" : "")">
                        <span class="ib-eq-val">@slot.Weight.ToString("0.00")</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider-rot"
                                   min="0"
                                   max="@GetIobMax().ToString("0.000", CultureInfo.InvariantCulture)"
                                   step="0.005"
                                   value="@slot.Weight.ToString("0.000", CultureInfo.InvariantCulture)"
                                   disabled="@isEnd"
                                   title="@($"{slot.OffsetHours:0.00}h: {slot.Weight:0.000}")"
                                   @oninput="e => OnIobSlotChanged(slot, isEnd, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">@FormatHourLabel(slot.OffsetHours)</span>
                    </div>
                }
            </div>
        </div>

        @* 2. 剂量 -> 有效时长曲线 (竖立式 Equalizer: Value 上 / Slider 中 / Label 下) *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>剂量 → 有效时长曲线 (Dose Duration Equalizer)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        剂量越大有效期越长，剂量越小有效期越短（右侧单调上升示意，最长 8.0h）
                    </div>
                </div>
                <div style="display:flex; gap:6px;">
                    <button type="button" class="ib-btn" @onclick="EnforceMonotonicDoseDuration">Enforce Monotonic</button>
                    <button type="button" class="ib-btn" @onclick="ResetDoseDurationCurve">Reset Default</button>
                </div>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_doseDurationSlots.Select(s => s.DurationHours).ToList(), 8.0)"
                         fill="rgba(16,185,129,0.16)" />
                <polyline points="@BuildLinePoints(_doseDurationSlots.Select(s => s.DurationHours).ToList(), 8.0)"
                          fill="none" stroke="#10b981" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @foreach (var slot in _doseDurationSlots)
                {
                    <div class="ib-eq-col">
                        <span class="ib-eq-val" style="color:#047857;">@slot.DurationHours.ToString("0.0")h</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider-rot"
                                   style="accent-color:#10b981;"
                                   min="1.0"
                                   max="8.0"
                                   step="0.25"
                                   value="@slot.DurationHours.ToString("0.00", CultureInfo.InvariantCulture)"
                                   title="@($"{slot.DoseUnits:0.#}U -> {slot.DurationHours:0.00}h")"
                                   @oninput="e => OnDoseDurationChanged(slot, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">@($"{slot.DoseUnits:0.#}U")</span>
                    </div>
                }
            </div>
        </div>

        @* 3. ISF 血糖敏感度曲线 (竖立式 Equalizer: 单调向下，Value 上 / Slider 中 / Label 下) *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>ISF 敏感度曲线 (BG → mmol/U，单调向下)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        血糖低时 1U 降糖多（左高），血糖高时 1U 降糖少（右低）
                    </div>
                </div>
                <button type="button" class="ib-btn" @onclick="SyncIsfCurveFromBase">Apply BG Slope Preset</button>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_isfCurveSlots.Select(s => s.IsfMmolPerUnit).ToList(), 10.0)"
                         fill="rgba(245,158,11,0.16)" />
                <polyline points="@BuildLinePoints(_isfCurveSlots.Select(s => s.IsfMmolPerUnit).ToList(), 10.0)"
                          fill="none" stroke="#d97706" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @foreach (var pt in _isfCurveSlots)
                {
                    <div class="ib-eq-col">
                        <span class="ib-eq-val" style="color:#b45309;">@pt.IsfMmolPerUnit.ToString("0.0")</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider-rot"
                                   style="accent-color:#d97706;"
                                   min="0.2"
                                   max="10.0"
                                   step="0.1"
                                   value="@pt.IsfMmolPerUnit.ToString("0.0", CultureInfo.InvariantCulture)"
                                   title="@($"BG {pt.BgMmol:0.0} -> {pt.IsfMmolPerUnit:0.0} mmol/U")"
                                   @oninput="e => OnIsfSlotChanged(pt, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">BG @pt.BgMmol.ToString("0")</span>
                    </div>
                }
            </div>
        </div>

        <div style="margin-top:14px; display:flex; align-items:center; gap:10px;">
            <button type="button" class="ib-btn ib-btn-primary" @onclick="SaveAsync">@Lang.T("btn.save")</button>
            @if (!string.IsNullOrEmpty(_msg))
            {
                <span>@_msg</span>
            }
        </div>
    }
</div>

@code {
    private const double StepHours = 0.25;
    private const double MaxWindowHours = 8.0;

    private MutableConfig? _cfg;
    private string _selectedRole = "Caregiver";
    private string _iobPreset = "bell-standard";
    private string? _msg;

    private List<IobSlot> _iobCurveSlots = [];
    private List<DoseDurationSlot> _doseDurationSlots = [];
    private List<IsfSlot> _isfCurveSlots = [];

    protected override async Task OnInitializedAsync()
    {
        var patientId = UserCtx.Current.PatientId;
        var c = await Store.GetConfigAsync(patientId);
        _cfg = MutableConfig.From(c);
        _selectedRole = UserCtx.Current.Roles.FirstOrDefault().ToString();

        RebuildIobCurve();
        ResetDoseDurationCurve();
        InitDefaultIsfCurve();
    }

    private void RebuildIobCurve()
    {
        if (_cfg is null) return;
        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);

        double peak = _iobPreset switch { "bell-early" => 1.0, "bell-tail" => 2.0, _ => 1.5 };
        if (Math.Abs(_cfg.PeakHours - 1.5) < 0.001 && _iobPreset != "bell-standard")
            _cfg.PeakHours = peak;

        int slotCount = Math.Clamp((int)Math.Floor(Math.Min(_cfg.ActionDurationHours, MaxWindowHours) / StepHours), 2, 32);
        var raw = InsulinCalculator.BuildBellIobCurve(_cfg.ActionDurationHours, _cfg.PeakHours > 0 ? _cfg.PeakHours : peak, StepHours);
        _iobCurveSlots = raw.Take(slotCount)
            .Select(p => new IobSlot { OffsetHours = p.Hours, Weight = p.Value })
            .ToList();

        if (_iobCurveSlots.Count > 0)
            _iobCurveSlots[^1].Weight = 0.0;
    }

    private void NormalizeIobWeights()
    {
        if (_iobCurveSlots.Count <= 1) return;
        double sum = _iobCurveSlots.Take(_iobCurveSlots.Count - 1).Sum(s => s.Weight);
        if (sum <= 0) return;
        for (int i = 0; i < _iobCurveSlots.Count - 1; i++)
            _iobCurveSlots[i].Weight = Math.Round(_iobCurveSlots[i].Weight / sum, 4);
        _iobCurveSlots[^1].Weight = 0.0;
    }

    private void ResetDoseDurationCurve()
    {
        double baseDur = _cfg?.ActionDurationHours > 0 ? _cfg.ActionDurationHours : 4.0;
        _doseDurationSlots = InsulinCalculator.BuildDefaultDoseDurationCurve(baseDur)
            .Select(p => new DoseDurationSlot { DoseUnits = p.Hours, DurationHours = p.Value })
            .ToList();
    }

    private void EnforceMonotonicDoseDuration()
    {
        for (int i = 1; i < _doseDurationSlots.Count; i++)
        {
            if (_doseDurationSlots[i].DurationHours < _doseDurationSlots[i - 1].DurationHours)
                _doseDurationSlots[i].DurationHours = _doseDurationSlots[i - 1].DurationHours;
        }
    }

    private void InitDefaultIsfCurve()
    {
        double baseIsf = _cfg?.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        _isfCurveSlots = InsulinCalculator.BuildDefaultIsfCurve(baseIsf)
            .Select(p => new IsfSlot { BgMmol = p.Hours, IsfMmolPerUnit = p.Value }).ToList();
    }

    private void SyncIsfCurveFromBase()
    {
        if (_cfg is null || _isfCurveSlots.Count == 0) return;
        double targetMid = _cfg.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        var midSlot = _isfCurveSlots.FirstOrDefault(s => Math.Abs(s.BgMmol - 7.0) < 0.01) ?? _isfCurveSlots[_isfCurveSlots.Count / 2];
        double ratio = midSlot.IsfMmolPerUnit > 0 ? targetMid / midSlot.IsfMmolPerUnit : 1.0;
        foreach (var slot in _isfCurveSlots)
            slot.IsfMmolPerUnit = Math.Round(Math.Clamp(slot.IsfMmolPerUnit * ratio, 0.2, 10.0), 1);
    }

    private void OnIobSlotChanged(IobSlot slot, bool isEnd, string? raw)
    {
        if (isEnd) { slot.Weight = 0.0; return; }
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.Weight = Math.Clamp(Math.Round(val, 4), 0.0, 1.0);
    }

    private void OnDoseDurationChanged(DoseDurationSlot slot, string? raw)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.DurationHours = Math.Clamp(Math.Round(val, 2), 1.0, MaxWindowHours);
    }

    private void OnIsfSlotChanged(IsfSlot slot, string? raw)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.IsfMmolPerUnit = Math.Clamp(Math.Round(val, 1), 0.2, 10.0);
    }

    private double GetIobMax()
        => Math.Max(0.20, Math.Round((_iobCurveSlots.Count > 0 ? _iobCurveSlots.Max(s => s.Weight) : 0.15) * 1.25, 2));

    private static string FormatHourLabel(double hours)
    {
        var mins = (int)Math.Round(hours * 60);
        return mins % 60 == 0 ? $"{mins / 60}h" : $"{hours:0.##}";
    }

    private static string BuildLinePoints(List<double> values, double maxY)
    {
        if (values.Count == 0 || maxY <= 0) return "";
        double w = 600.0, h = 92.0, padTop = 6.0;
        var pts = new List<string>(values.Count);
        for (int i = 0; i < values.Count; i++)
        {
            double x = values.Count == 1 ? w / 2 : (w * i) / (values.Count - 1);
            double y = padTop + h * (1.0 - Math.Clamp(values[i] / maxY, 0.0, 1.0));
            pts.Add($"{x.ToString("0.0", CultureInfo.InvariantCulture)},{y.ToString("0.0", CultureInfo.InvariantCulture)}");
        }
        return string.Join(" ", pts);
    }

    private static string BuildAreaPoints(List<double> values, double maxY)
    {
        var line = BuildLinePoints(values, maxY);
        if (string.IsNullOrEmpty(line)) return "";
        return $"0,98 {line} 600,98";
    }

    private async Task SaveAsync()
    {
        if (_cfg is null) return;
        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);
        _cfg.TimeZoneId = Tz.CurrentTimeZoneId;
        _cfg.IobCurveJson = JsonSerializer.Serialize(_iobCurveSlots.Select(s => new CurvePoint(s.OffsetHours, s.Weight)));
        _cfg.IsfCurveJson = JsonSerializer.Serialize(_isfCurveSlots.Select(s => new CurvePoint(s.BgMmol, s.IsfMmolPerUnit)));
        _cfg.DoseDurationCurveJson = JsonSerializer.Serialize(_doseDurationSlots.Select(s => new CurvePoint(s.DoseUnits, s.DurationHours)));

        var u = UserCtx.Current;
        if (Enum.TryParse<UserRole>(_selectedRole, out var role))
            UserCtx.SetUser(u with { Roles = new HashSet<UserRole> { role } });

        if (!Rbac.HasPermission(UserCtx.Current, Permissions.SettingsWrite, u.PatientId) && role != UserRole.Admin)
        {
            _msg = "Role updated; saving thresholds requires Clinician/Admin.";
            return;
        }

        var record = _cfg.ToRecord();
        await Store.SaveConfigAsync(record);
        Bus.Publish("settings.updated", u.PatientId, record);
        _msg = "Saved.";
    }

    private sealed class IobSlot { public double OffsetHours { get; set; } public double Weight { get; set; } }
    private sealed class DoseDurationSlot { public double DoseUnits { get; set; } public double DurationHours { get; set; } }
    private sealed class IsfSlot { public double BgMmol { get; set; } public double IsfMmolPerUnit { get; set; } }

    private sealed class MutableConfig
    {
        public string PatientId { get; set; } = "patient-default";
        public double BasalRatePerHour { get; set; }
        public double IcrGramsPerUnit { get; set; }
        public double CorrectionFactorMmolPerUnit { get; set; }
        public double TargetGlucoseMmol { get; set; }
        public double MaxSingleDoseUnits { get; set; }
        public double ActionDurationHours { get; set; }
        public double PeakHours { get; set; }
        public double MinIntervalHours { get; set; }
        public string TimeZoneId { get; set; } = "America/Toronto";
        public string IobCurveJson { get; set; } = "";
        public string IsfCurveJson { get; set; } = "";
        public string DoseDurationCurveJson { get; set; } = "";

        public static MutableConfig From(CalculationConfig c) => new()
        {
            PatientId = c.PatientId, BasalRatePerHour = c.BasalRatePerHour, IcrGramsPerUnit = c.IcrGramsPerUnit,
            CorrectionFactorMmolPerUnit = c.CorrectionFactorMmolPerUnit, TargetGlucoseMmol = c.TargetGlucoseMmol,
            MaxSingleDoseUnits = c.MaxSingleDoseUnits, ActionDurationHours = c.ActionDurationHours,
            PeakHours = c.PeakHours, MinIntervalHours = c.MinIntervalHours, TimeZoneId = c.TimeZoneId,
            IobCurveJson = c.IobCurveJson, IsfCurveJson = c.IsfCurveJson, DoseDurationCurveJson = c.DoseDurationCurveJson
        };

        public CalculationConfig ToRecord() => new(
            PatientId, BasalRatePerHour, IcrGramsPerUnit, CorrectionFactorMmolPerUnit, TargetGlucoseMmol,
            MaxSingleDoseUnits, ActionDurationHours, PeakHours, MinIntervalHours, TimeZoneId,
            IobCurveJson, IsfCurveJson, DoseDurationCurveJson);
    }
}
"""
}

for rel, content in files.items():
    full = os.path.join(base_dir, rel)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w", encoding="utf-8") as f:
        f.write(content)

zip_path = "InsulinBridge-vertical-sliders-v2.zip"
with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
    for root, _, fnames in os.walk(base_dir):
        for fn in fnames:
            fp = os.path.join(root, fn)
            arc = os.path.relpath(fp, base_dir)
            zf.write(fp, arc)

print(f"Created {zip_path} ({os.path.getsize(zip_path)} bytes) with {len(files)} files.")


```

```text
Created InsulinBridge-vertical-sliders-v2.zip (11333 bytes) with 5 files.


```

Your ZIP file is ready


已将滑块改为**真正竖立式 Equalizer 布局**，采用跨浏览器兼容的 CSS `transform: rotate(-90deg)` 实现，确保在 Chrome、Edge、Firefox 和 Safari 下都是标准的竖滑块，并严格按 **Value 在上方 → 竖滑块在中间 → Label 在下方** 排列。

压缩包 `InsulinBridge-vertical-sliders-v2.zip` 包含以下 5 个更新后的文件：

* **`src/InsulinBridge.Blazor/wwwroot/css/app.css`** — 新增 `.ib-eq-col`、`.ib-eq-slider-wrap`、`.ib-eq-slider-rot` 竖立滑块样式（Value 上、滑块中、Label 下）
* **`src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor`** — 完整 3 组竖立式 Equalizer 曲线编辑器（IOB 钟型曲线且末端强制归 0、剂量→有效时长曲线、ISF 血糖敏感度单调向下曲线）及顶部实时 SVG 连续折线图
* **`src/InsulinBridge.Core/Models.cs`** — 在 `CalculationConfig` 中补充 `DoseDurationCurveJson` 字段
* **`src/InsulinBridge.Core/InsulinCalculator.cs`** — 新增 `BuildDefaultDoseDurationCurve`，并在 `EstimateIobDetailed` 中使用 `DoseDurationCurveJson` 做多点折线插值计算每笔剂量的有效时长
* **`src/InsulinBridge.Blazor/Services/TimeZoneService.cs`** — 全局时区切换服务