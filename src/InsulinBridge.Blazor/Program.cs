using System.Globalization;
using System.Text;
using InsulinBridge.Core;
using InsulinBridge.Blazor.Components;
using InsulinBridge.Blazor.Services;

var builder = WebApplication.CreateBuilder(args);

var dataDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
var dbPath = Path.Combine(dataDir, "insulin_bridge.db");
var settingsPath = Path.Combine(dataDir, "settings.json");
var langCsvPath = Path.Combine(builder.Environment.WebRootPath, "lang.csv");

builder.Services.AddSingleton<IInjectionStore>(_ => new SqliteLogStore(dbPath));
builder.Services.AddSingleton(_ => new SettingsStore(settingsPath));
builder.Services.AddSingleton<AppEventBus>();
builder.Services.AddSingleton(_ => new I18nService(langCsvPath));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();

// Export CSV / JSON
app.MapGet("/api/injections/export", (
    IInjectionStore store,
    string format = "csv",
    bool dedupe = true,
    int limit = 0,
    string? type = null) =>
{
    var allItems = store.QueryRange(null, null, dedupe, recordType: type);
    var items = limit > 0 ? allItems.Take(limit).ToList() : allItems;
    var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmm");

    var sb = new StringBuilder();
    sb.AppendLine("Id,Timestamp,RecordType,Units,DurationHours,CarbsGrams,GlucoseMmol,Purpose");
    foreach (var x in items)
    {
        sb.Append(CsvEscape(x.Id.ToString())).Append(',')
          .Append(CsvEscape(x.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',')
          .Append(CsvEscape(RecordTypes.Normalize(x.RecordType))).Append(',')
          .Append(x.Units.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(x.DurationHours.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
          .Append(x.CarbsGrams.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
          .Append(x.GlucoseMmol.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
          .AppendLine(CsvEscape(x.Purpose));
    }

    var utf8Bom = Encoding.UTF8.GetPreamble();
    var body = Encoding.UTF8.GetBytes(sb.ToString());
    var bytes = new byte[utf8Bom.Length + body.Length];
    Buffer.BlockCopy(utf8Bom, 0, bytes, 0, utf8Bom.Length);
    Buffer.BlockCopy(body, 0, bytes, utf8Bom.Length, body.Length);

    return Results.File(bytes, "text/csv; charset=utf-8", $"insulin_injections_{stamp}.csv");
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

static string CsvEscape(string? value)
{
    if (string.IsNullOrEmpty(value)) return string.Empty;
    if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        return $"\"{value.Replace("\"", "\"\"")}\"";
    return value;
}
