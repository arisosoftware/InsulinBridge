namespace InsulinBridge.Core;

public static class InsulinCalculator
{
    public static string BuildDedupeKey(
        DateTimeOffset timestamp,
        double units,
        double glucoseMmol,
        double carbsGrams = 0,
        int bucketMinutes = 5,
        string recordType = RecordTypes.InsulinInject)
    {
        long bucketSizeSeconds = Math.Max(60L, bucketMinutes * 60L);
        long bucket = timestamp.ToUnixTimeSeconds() / bucketSizeSeconds;
        string normType = RecordTypes.Normalize(recordType);
        return $"{normType}|{bucket}|{Math.Round(units, 2):F2}|{Math.Round(glucoseMmol, 1):F1}|{Math.Round(carbsGrams, 1):F1}";
    }

    public static IobEstimateResult EstimateIobDetailed(
        IReadOnlyList<InjectionRecord> history,
        DateTimeOffset now,
        CalculationConfig cfg)
    {
        double total = 0.0;
        var details = new List<IobDetailItem>();

        foreach (var item in history)
        {
            if (RecordTypes.Normalize(item.RecordType) != RecordTypes.InsulinInject || item.Units <= 0)
                continue;

            double duration = item.DurationHours > 0 ? item.DurationHours : cfg.DurationHours;
            if (duration <= 0) continue;
            double elapsedHours = (now - item.Timestamp).TotalHours;
            if (elapsedHours <= 0 || elapsedHours >= duration)
                continue;

            double ratio = Math.Clamp(1.0 - elapsedHours / duration, 0.0, 1.0);
            double remaining = item.Units * ratio;
            total += remaining;

            details.Add(new IobDetailItem(
                item.Id,
                item.Timestamp,
                Math.Round(item.Units, 2),
                Math.Round(elapsedHours, 2),
                Math.Round(duration, 2),
                Math.Round(ratio, 4),
                Math.Round(remaining, 2),
                item.Purpose ?? string.Empty
            ));
        }

        return new IobEstimateResult(Math.Round(total, 2), details.OrderByDescending(d => d.Timestamp).ToList());
    }

    public static double EstimateIob(
        IReadOnlyList<InjectionRecord> history,
        DateTimeOffset now,
        CalculationConfig cfg)
        => EstimateIobDetailed(history, now, cfg).TotalIob;

    public static DoseCalculationResult CalculateMergedDose(
        DoseCalculationRequest req,
        IReadOnlyList<InjectionRecord> history,
        CalculationConfig cfg)
    {
        var warnings = new List<string>();
        var iobRes = EstimateIobDetailed(history, req.AtTime, cfg);
        double iob = iobRes.TotalIob;

        double basal = Math.Max(0.0, req.CoverageHours * cfg.BasalRatePerHour);
        double bolus = req.CarbsGrams > 0 ? req.CarbsGrams / cfg.CarbsPerUnitIcr : 0.0;
        double rawCorr = req.CurrentGlucoseMmol > cfg.TargetGlucoseMmol
            ? (req.CurrentGlucoseMmol - cfg.TargetGlucoseMmol) / cfg.CorrectionFactorMmolPerUnit
            : 0.0;

        double effectiveCorr = req.CarbsGrams < 10
            ? Math.Max(0.0, rawCorr - iob * 0.5)
            : rawCorr;

        double total = RoundToHalfUnit(basal + bolus + effectiveCorr);

        var injectionsOnly = history
            .Where(x => RecordTypes.Normalize(x.RecordType) == RecordTypes.InsulinInject && x.Units > 0)
            .ToList();

        double? hoursSinceLast = null;
        if (injectionsOnly.Count > 0)
        {
            var latest = injectionsOnly.MaxBy(x => x.Timestamp)!;
            hoursSinceLast = Math.Round((req.AtTime - latest.Timestamp).TotalHours, 2);

            if (hoursSinceLast < cfg.MinSpacingHours)
                warnings.Add($"重叠预警：距上一针仅 {hoursSinceLast:F1}h（阈值 {cfg.MinSpacingHours:F1}h），IOB={iob:F2}U。");

            var peak = latest.Timestamp.AddHours(cfg.PeakHours);
            if (Math.Abs((req.AtTime - peak).TotalMinutes) <= 45)
                warnings.Add($"达峰窗口：上一针接近 {peak:HH:mm} 峰值区。");
        }

        if (total > cfg.MaxSingleDoseUnits)
            warnings.Add($"单针上限提示：{total:F1}U 超过 {cfg.MaxSingleDoseUnits:F1}U。");

        if (req.CurrentGlucoseMmol < 4.0)
            warnings.Add("低血糖优先：当前 < 4.0 mmol/L，先执行 15-15 法则。");

        return new DoseCalculationResult(
            Math.Round(basal, 1),
            Math.Round(bolus, 1),
            Math.Round(effectiveCorr, 1),
            total,
            iob,
            iobRes.Details,
            hoursSinceLast,
            warnings
        );
    }

    public static double RoundToHalfUnit(double value)
        => Math.Max(0.0, Math.Round(value * 2.0, MidpointRounding.AwayFromZero) / 2.0);
}
