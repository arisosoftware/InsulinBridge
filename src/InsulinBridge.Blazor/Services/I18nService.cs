using System.Text;

namespace InsulinBridge.Blazor.Services;

public sealed class I18nService
{
    private readonly Dictionary<string, (string Zh, string En)> _dict = new(StringComparer.OrdinalIgnoreCase);

    public I18nService(string csvPath)
    {
        if (File.Exists(csvPath))
            LoadCsv(File.ReadAllText(csvPath, Encoding.UTF8));
    }

    public string T(string key, string lang)
    {
        if (_dict.TryGetValue(key, out var pair))
            return string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? pair.En : pair.Zh;
        return key;
    }

    private void LoadCsv(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i < lines.Length; i++)
        {
            var cols = ParseCsvLine(lines[i]);
            if (cols.Count >= 3 && !string.IsNullOrWhiteSpace(cols[0]))
            {
                _dict[cols[0].Trim()] = (cols[1].Trim(), cols[2].Trim());
            }
        }
    }

    public static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
        }
        result.Add(sb.ToString());
        return result;
    }
}
