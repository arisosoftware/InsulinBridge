namespace InsulinBridge.Blazor.Services;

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
