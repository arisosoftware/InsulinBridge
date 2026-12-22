using System.Security.Cryptography;
using System.Text;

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
            return cmd with { Units = 0 , CarbsGrams = 0 , DurationHours = 0 , Purpose = purpose };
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

    public static string BuildDedupeKey(string patientId , string recordType , DateTimeOffset timestampUtc , double units , double glucoseMmol)
    {
        if (!RecordTypes.IsValid(recordType))
            throw new ArgumentException($"Invalid RecordType '{recordType}'.");
        long bucket = (long)Math.Floor(timestampUtc.ToUnixTimeSeconds() / 300.0) * 300L;
        string raw = $"{patientId}|{recordType}|{bucket}|{Math.Round(units , 2):F2}|{Math.Round(glucoseMmol , 1):F1}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    public static IobEstimateResult EstimateIobDetailed(IEnumerable<InjectionRecord> history , DateTimeOffset nowUtc , CalculationConfig cfg)
    {
        var details = new List<IobDetailItem>();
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
            if (elapsed >= cfg.ActionDurationHours)
                continue;
            double ratio = Math.Clamp(1.0 - (elapsed / cfg.ActionDurationHours) , 0.0 , 1.0);
            double rem = Math.Round(rec.Units * ratio , 2);
            total += rem;
            details.Add(new IobDetailItem(rec.Id , rec.TimestampUtc , rec.Units , Math.Round(elapsed , 2) , cfg.ActionDurationHours , Math.Round(ratio , 3) , rem , Math.Abs(elapsed - cfg.PeakHours) <= 0.5 , rec.Purpose));
        }
        bool blocked = !double.IsPositiveInfinity(minElapsed) && minElapsed < cfg.MinIntervalHours;
        double? nearest = double.IsPositiveInfinity(minElapsed) ? null : Math.Round(minElapsed , 2);
        return new IobEstimateResult(Math.Round(total , 2) , details.OrderByDescending(d => d.TimestampUtc).ToList() , nearest , blocked);
    }

    public static CalcResultDto CalculateMergedDose(CalcRequest req , CalculationConfig cfg , IobEstimateResult iob)
    {
        double basal = Math.Max(0 , req.BasalWindowHours) * Math.Max(0 , cfg.BasalRatePerHour);
        double meal = cfg.IcrGramsPerUnit > 0 ? Math.Max(0 , req.CarbsGrams) / cfg.IcrGramsPerUnit : 0;
        double corr = (cfg.CorrectionFactorMmolPerUnit > 0 && req.CurrentGlucoseMmol > cfg.TargetGlucoseMmol) ? (req.CurrentGlucoseMmol - cfg.TargetGlucoseMmol) / cfg.CorrectionFactorMmolPerUnit : 0;
        double sub = req.SubtractIob ? iob.TotalIob : 0;
        double eff = Math.Max(0 , basal + meal + corr - sub);
        bool clamped = eff > cfg.MaxSingleDoseUnits;
        return new CalcResultDto(Math.Round(basal , 1) , Math.Round(meal , 1) , Math.Round(corr , 1) , Math.Round(sub , 2) , Math.Round(Math.Min(eff , cfg.MaxSingleDoseUnits) , 1) , clamped , iob.IsStackingBlocked , req.CurrentGlucoseMmol is > 0 and < 3.9);
    }
}
