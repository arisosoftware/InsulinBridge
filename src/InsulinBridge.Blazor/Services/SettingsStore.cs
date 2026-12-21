using System.Text.Json;
using InsulinBridge.Core;

namespace InsulinBridge.Blazor.Services;

public sealed class SettingsStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private CalculationConfig _current;

    public SettingsStore(string path)
    {
        _path = path;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(path))
        {
            try
            {
                _current = JsonSerializer.Deserialize<CalculationConfig>(File.ReadAllText(path)) ?? new CalculationConfig();
            }
            catch
            {
                _current = new CalculationConfig();
            }
        }
        else
        {
            _current = new CalculationConfig();
            Save(_current);
        }
    }

    public CalculationConfig Current { get { lock (_gate) return _current; } }

    public CalculationConfig Update(CalculationConfig next)
    {
        lock (_gate)
        {
            _current = next;
            Save(next);
            return _current;
        }
    }

    private void Save(CalculationConfig cfg)
        => File.WriteAllText(_path, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
}
