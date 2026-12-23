using System.Security.Cryptography;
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
