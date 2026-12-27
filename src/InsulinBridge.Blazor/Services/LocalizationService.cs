namespace InsulinBridge.Blazor.Services;

public sealed class LocalizationService
{
    private readonly Dictionary<string , (string Zh , string En)> _dict = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    public string CurrentLang { get; private set; } = "zh";
    public event Action? OnLangChanged;

    public void LoadFromCsv(string csvPath)
    {
        if (_loaded || !File.Exists(csvPath))
            return;
        foreach (var line in File.ReadAllLines(csvPath))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("key," , StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = SplitCsv(line);
            if (parts.Count >= 3)
                _dict[parts[0].Trim()] = (parts[1] , parts[2]);
        }
        _loaded = true;
    }

    public string T(string key) => !_dict.TryGetValue(key , out var p) ? key : (CurrentLang == "en" ? p.En : p.Zh);
    public void SetLanguage(string lang) { var n = string.Equals(lang , "en" , StringComparison.OrdinalIgnoreCase) ? "en" : "zh"; if (CurrentLang == n) return; CurrentLang = n; OnLangChanged?.Invoke(); }

    private static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        foreach (char c in line)
        { if (c == '"') q = !q; else if (c == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); } else sb.Append(c); }
        res.Add(sb.ToString());
        return res;
    }
}
