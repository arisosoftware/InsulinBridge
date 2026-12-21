using System.Text;

namespace InsulinBridge.Blazor.Services;

public sealed class CsvLocalizationService
{
    private readonly Dictionary<string, (string Zh, string En)> _entries = new(StringComparer.OrdinalIgnoreCase);
    public string CurrentLang { get; private set; } = "zh";
    public event Action? OnLanguageChanged;

    public CsvLocalizationService(IWebHostEnvironment env)
    {
        var csvPath = Path.Combine(env.WebRootPath, "shared", "lang.csv");
        if (File.Exists(csvPath))
            LoadCsv(csvPath);
    }

    public void SetLanguage(string lang)
    {
        var normalized = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
        if (CurrentLang == normalized) return;
        CurrentLang = normalized;
        OnLanguageChanged?.Invoke();
    }

    public string T(string key)
    {
        if (!_entries.TryGetValue(key, out var pair)) return key;
        return CurrentLang == "en" ? pair.En : pair.Zh;
    }

    private void LoadCsv(string path)
    {
        var lines = File.ReadAllText(path, Encoding.UTF8)
            .Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        for (int i = 1; i < lines.Length; i++)
        {
            var cols = ParseLine(lines[i].TrimStart('\uFEFF'));
            if (cols.Count >= 3 && !string.IsNullOrWhiteSpace(cols[0]))
                _entries[cols[0].Trim()] = (cols[1].Trim(), cols[2].Trim());
        }
    }

    private static List<string> ParseLine(string line)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { list.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        list.Add(sb.ToString());
        return list;
    }
}