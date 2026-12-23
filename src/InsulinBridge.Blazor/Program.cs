using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using InsulinBridge.Blazor.Components;
using InsulinBridge.Blazor.Services;
using InsulinBridge.Core;

var builder = WebApplication.CreateBuilder(args);
var dbPath = builder.Configuration["Sqlite:Path"] ?? Path.Combine(builder.Environment.ContentRootPath , "App_Data" , "insulinbridge.db");

builder.Services.AddSingleton<IInjectionStore>(_ => new SqliteLogStore(dbPath));
builder.Services.AddSingleton<ICurrentUserContext , InMemoryCurrentUserContext>();
builder.Services.AddSingleton<IRbacPolicy , DefaultRbacPolicy>();
builder.Services.AddSingleton<ServerEventBus>();
builder.Services.AddSingleton<LocalizationService>();
builder.Services.AddScoped<TabulatorInterop>();
builder.Services.AddSingleton<TimeZoneService>();


builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("export" , ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local" , _ => new FixedWindowRateLimiterOptions { PermitLimit = 60 , Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("import" , ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local" , _ => new FixedWindowRateLimiterOptions { PermitLimit = 10 , Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
app.Services.GetRequiredService<LocalizationService>().LoadFromCsv(Path.Combine(app.Environment.WebRootPath , "i18n" , "lang.csv"));
await app.Services.GetRequiredService<IInjectionStore>().InitializeAsync();

app.UseRateLimiter();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapGet("/api/injections/export" , async (string? patientId , string? format , int? limit , IInjectionStore s , ICurrentUserContext u , IRbacPolicy rbac) =>
{
    var pid = string.IsNullOrWhiteSpace(patientId) ? u.Current.PatientId : patientId;
    if (!rbac.HasPermission(u.Current , Permissions.DataExport , pid))
        return Results.Forbid();
    var rows = await s.QueryRangeAsync(pid , limit: limit);
    if (string.Equals(format , "json" , StringComparison.OrdinalIgnoreCase))
        return Results.Text(JsonSerializer.Serialize(rows) , "application/json");
    var sb = new StringBuilder();
    sb.AppendLine("RecordType,TimestampUtc,Units,CarbsGrams,DurationHours,GlucoseMmol,Purpose");
    foreach (var r in rows)
    {
        sb.AppendLine($"{r.RecordType},{r.TimestampUtc:O},{r.Units},{r.CarbsGrams},{r.DurationHours},{r.GlucoseMmol},{CsvEscape(r.Purpose)}");
    }
    return Results.Text(sb.ToString() , "text/csv");
}).RequireRateLimiting("export");

app.MapPost("/api/injections/import" , async (HttpRequest req , IInjectionStore s , ICurrentUserContext u , IRbacPolicy rbac , ServerEventBus bus) =>
{
    var pid = u.Current.PatientId;
    if (!rbac.HasPermission(u.Current , Permissions.DataImport , pid))
        return Results.Forbid();
    using var reader = new StreamReader(req.Body);
    var list = new List<(int , InjectionCreateCommand)>();
    int line = 0;
    while (await reader.ReadLineAsync() is { } text)
    { line++; if (line == 1 && text.StartsWith("RecordType" , StringComparison.OrdinalIgnoreCase)) continue; var cols = text.Split(','); if (cols.Length < 6 || !DateTimeOffset.TryParse(cols[1] , CultureInfo.InvariantCulture , DateTimeStyles.RoundtripKind , out var ts)) continue; list.Add((line , new InjectionCreateCommand(pid , cols[0].Trim() , ts.ToUniversalTime() , double.TryParse(cols[2] , out var un) ? un : 0 , double.TryParse(cols[3] , out var c) ? c : 0 , double.TryParse(cols[4] , out var d) ? d : 0 , double.TryParse(cols[5] , out var g) ? g : 0 , cols.Length > 6 ? string.Join("," , cols.Skip(6)) : ""))); }
    var res = await s.ImportRecordsAsync(pid , list);
    if (res.Inserted > 0)
        bus.Publish("data.imported" , pid , res);
    return Results.Ok(res);
}).RequireRateLimiting("import");

app.MapGet("/api/events" , async (HttpContext ctx , ServerEventBus bus , ICurrentUserContext u) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    long lastId = long.TryParse(ctx.Request.Headers["Last-Event-ID"] , out var p) ? p : 0;
    foreach (var m in bus.GetSince(lastId))
    {
        await ctx.Response.WriteAsync($"id: {m.EventId}\nevent: {m.Type}\ndata: {m.PayloadJson}\n\n");
        await ctx.Response.Body.FlushAsync();
    }

    var tcs = new TaskCompletionSource();
    using var sub = bus.Subscribe(evt =>
    {
        if (evt.PatientId != u.Current.PatientId)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                await ctx.Response.WriteAsync($"id: {evt.EventId}\nevent: {evt.Type}\ndata: {evt.PayloadJson}\n\n");
                await ctx.Response.Body.FlushAsync();
            }
            catch
            {
                tcs.TrySetResult();
            }
        });
    });

    ctx.RequestAborted.Register(() => tcs.TrySetResult());
    await tcs.Task;
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

static string CsvEscape(string? val) => $"\"{(val ?? "").Replace("\"" , "\"\"")}\"";
