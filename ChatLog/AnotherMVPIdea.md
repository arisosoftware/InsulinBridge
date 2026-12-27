```python
import os
import zipfile

base_dir = "ResearchMvp"
os.makedirs(base_dir, exist_ok=True)

files = {}

files["ResearchMvp.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Markdig" Version="0.37.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="8.0.10" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.10">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>

</Project>
"""

files["appsettings.json"] = """{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=research_mvp.db"
  },
  "Vlm": {
    "Enabled": false,
    "Endpoint": "https://api.openai.com/v1/chat/completions",
    "ApiKey": "YOUR_API_KEY_HERE",
    "Model": "gpt-4o-mini",
    "SystemPrompt": "你是一个严谨的金融投研表格提取助手。请将图片中的所有表格、关键指标和财务数据准确转换为标准 Markdown 表格。如果图片中包含多个表格，请逐一提取并附上简短标题。同时在第一行用 [SUMMARY: 一句话摘要] 格式输出图表核心结论。不要输出多余的寒暄。"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
"""

files["Models/PolicyDocument.cs"] = """namespace ResearchMvp.Models;

/// <summary>
/// 投研文档 / Policy 缓存表
/// </summary>
public class PolicyDocument
{
    public int Id { get; set; }
    public string StockTicker { get; set; } = string.Empty; // 如 "AAPL"
    public string Title { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;   // 原文链接备查
    public string MarkdownContent { get; set; } = string.Empty; // 只存标准 Markdown 和 ![alt](/uploads/{guid}.png)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
"""

files["Models/MediaAsset.cs"] = """using System.ComponentModel.DataAnnotations;

namespace ResearchMvp.Models;

/// <summary>
/// 图床资产与 RAG 隐藏元数据表（以 GUID 为主键）
/// </summary>
public class MediaAsset
{
    [Key]
    public Guid AssetGuid { get; set; }
    public string FilePath { get; set; } = string.Empty;          // 如 "/uploads/550e8400....png"
    public string ImageHint { get; set; } = string.Empty;         // 人类/检索简述
    public string RagStructuredText { get; set; } = string.Empty; // 复杂表格提取的 Markdown/JSON 隐藏文本
    public string ExtractionStatus { get; set; } = "Pending";     // Pending | Processing | Completed | Failed
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
"""

files["Data/AppDbContext.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Models;

namespace ResearchMvp.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
}
"""

files["Services/VlmOptions.cs"] = """namespace ResearchMvp.Services;

public class VlmOptions
{
    public const string SectionName = "Vlm";

    /// <summary>
    /// 是否启用真实 VLM API 调用；为 false 时使用内置 Mock 模式方便本地 MVP 联调。
    /// </summary>
    public bool Enabled { get; set; } = false;
    public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string SystemPrompt { get; set; } =
        "你是一个严谨的金融投研表格提取助手。请将图片中的表格转换为标准 Markdown 表格。";
}
"""

files["Services/VlmExtractionQueue.cs"] = """using System.Threading.Channels;

namespace ResearchMvp.Services;

public record VlmExtractionJob(Guid AssetGuid, string FullFilePath);

public interface IVlmExtractionQueue
{
    ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default);
    ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 基于 System.Threading.Channels 的轻量内存任务队列，零外部依赖（MVP 阶段无需 Redis/RabbitMQ）。
/// </summary>
public sealed class VlmExtractionQueue : IVlmExtractionQueue
{
    private readonly Channel<VlmExtractionJob> _channel;

    public VlmExtractionQueue(int capacity = 200)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        };
        _channel = Channel.CreateBounded<VlmExtractionJob>(options);
    }

    public ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
"""

files["Services/VlmClient.cs"] = """using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ResearchMvp.Services;

public record VlmExtractionResult(string SummaryHint, string MarkdownTable);

public interface IVlmClient
{
    Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default);
}

/// <summary>
/// 兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板。
/// 可直接对接 GPT-4o / Qwen-VL-Max / Gemini OpenAI-compatible 网关等。
/// </summary>
public sealed class OpenAiCompatibleVlmClient : IVlmClient
{
    private readonly HttpClient _httpClient;
    private readonly VlmOptions _options;
    private readonly ILogger<OpenAiCompatibleVlmClient> _logger;

    public OpenAiCompatibleVlmClient(
        HttpClient httpClient,
        IOptions<VlmOptions> options,
        ILogger<OpenAiCompatibleVlmClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("VLM 未开启真实调用（Vlm:Enabled=false），返回 Mock 提取结果：{Path}", fullFilePath);
            await Task.Delay(1200, cancellationToken); // 模拟异步推理耗时
            return new VlmExtractionResult(
                SummaryHint: "Mock：财务指标同比对比表（请在 appsettings.json 配置 Vlm:Enabled=true）",
                MarkdownTable: """
| 指标 | FY24 | FY25 | YoY |
| :--- | ---: | ---: | ---: |
| 营业收入 (\$B) | 383.2 | 391.0 | +2.0% |
| 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
| 净利润 (\$B) | 97.0 | 101.2 | +4.3% |
""".Trim()
            );
        }

        if (!File.Exists(fullFilePath))
            throw new FileNotFoundException("未找到待解析的截图文件", fullFilePath);

        var imageBytes = await File.ReadAllBytesAsync(fullFilePath, cancellationToken);
        var base64 = Convert.ToBase64String(imageBytes);
        var mimeType = Path.GetExtension(fullFilePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/png"
        };

        var payload = new
        {
            model = _options.Model,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = _options.SystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "请提取该投研截图中的所有表格并转换为 Markdown，同时给出 [SUMMARY: ...] 摘要。" },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64}" } }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"VLM API 调用失败 ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var rawText = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        var summary = "VLM 自动提取图表";
        var markdown = rawText.Trim();

        // 解析首行可选的 [SUMMARY: ...]
        var lines = markdown.Split('\n');
        if (lines.Length > 0 && lines[0].Trim().StartsWith("[SUMMARY:", StringComparison.OrdinalIgnoreCase))
        {
            var first = lines[0].Trim();
            summary = first.Replace("[SUMMARY:", "", StringComparison.OrdinalIgnoreCase).TrimEnd(']').Trim();
            markdown = string.Join('\n', lines.Skip(1)).Trim();
        }

        return new VlmExtractionResult(summary, markdown);
    }
}
"""

files["Services/VlmBackgroundWorker.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;

namespace ResearchMvp.Services;

/// <summary>
/// 后台消费者服务：监听 VlmExtractionQueue，调用 VLM 提取 Markdown 表格并回写 SQLite。
/// </summary>
public sealed class VlmBackgroundWorker : BackgroundService
{
    private readonly IVlmExtractionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VlmBackgroundWorker> _logger;

    public VlmBackgroundWorker(
        IVlmExtractionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<VlmBackgroundWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("VlmBackgroundWorker 已启动，等待截图解析任务...");

        while (!stoppingToken.IsCancellationRequested)
        {
            VlmExtractionJob job;
            try
            {
                job = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await ProcessJobAsync(job, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理 VLM 解析任务失败: AssetGuid={Guid}", job.AssetGuid);
            }
        }
    }

    private async Task ProcessJobAsync(VlmExtractionJob job, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vlmClient = scope.ServiceProvider.GetRequiredService<IVlmClient>();

        var asset = await db.MediaAssets.FirstOrDefaultAsync(a => a.AssetGuid == job.AssetGuid, ct);
        if (asset is null)
        {
            _logger.LogWarning("未找到对应 MediaAsset 记录，跳过: {Guid}", job.AssetGuid);
            return;
        }

        asset.ExtractionStatus = "Processing";
        asset.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await vlmClient.ExtractTableMarkdownAsync(job.FullFilePath, ct);

            // 避免覆盖用户已经手动填写的内容：仅在为空或仍为默认占位文本时更新 ImageHint
            if (string.IsNullOrWhiteSpace(asset.ImageHint) || asset.ImageHint == "待补充图表摘要")
            {
                asset.ImageHint = result.SummaryHint;
            }

            asset.RagStructuredText = result.MarkdownTable;
            asset.ExtractionStatus = "Completed";
            asset.LastError = null;
            asset.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            _logger.LogInformation("VLM 解析完成并写入 SQLite: AssetGuid={Guid}", job.AssetGuid);
        }
        catch (Exception ex)
        {
            asset.ExtractionStatus = "Failed";
            asset.LastError = ex.Message;
            asset.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
"""

files["Program.cs"] = """using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;
using ResearchMvp.Models;
using ResearchMvp.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Razor Pages & EF Core SQLite
builder.Services.AddRazorPages();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=research_mvp.db"));

// 2. VLM 后台任务队列与 Worker 注册
builder.Services.Configure<VlmOptions>(builder.Configuration.GetSection(VlmOptions.SectionName));
builder.Services.AddSingleton<IVlmExtractionQueue, VlmExtractionQueue>();
builder.Services.AddHttpClient<IVlmClient, OpenAiCompatibleVlmClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddHostedService<VlmBackgroundWorker>();

var app = builder.Build();

// 自动建表（MVP 阶段省去手动迁移命令）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();

// ==================== Minimal APIs ====================

// A. 上传剪贴板截图，生成 GUID 并触发 VLM 后台解析
app.MapPost("/api/media/upload", async (
    IFormFile file,
    AppDbContext db,
    IWebHostEnvironment env,
    IVlmExtractionQueue queue,
    CancellationToken ct) =>
{
    if (file == null || file.Length == 0)
        return Results.BadRequest(new { error = "未接收到有效图片文件" });

    var guid = Guid.NewGuid();
    var ext = Path.GetExtension(file.FileName);
    if (string.IsNullOrEmpty(ext)) ext = ".png";

    var uploadDir = Path.Combine(env.WebRootPath, "uploads");
    Directory.CreateDirectory(uploadDir);
    var fileName = $"{guid}{ext}";
    var fullPath = Path.Combine(uploadDir, fileName);

    await using (var stream = new FileStream(fullPath, FileMode.Create))
    {
        await file.CopyToAsync(stream, ct);
    }

    var publicUrl = $"/uploads/{fileName}";
    var asset = new MediaAsset
    {
        AssetGuid = guid,
        FilePath = publicUrl,
        ImageHint = "待补充图表摘要",
        RagStructuredText = "",
        ExtractionStatus = "Pending",
        CreatedAt = DateTime.UtcNow
    };

    db.MediaAssets.Add(asset);
    await db.SaveChangesAsync(ct);

    // 推入后台队列异步调用 VLM
    await queue.EnqueueAsync(new VlmExtractionJob(guid, fullPath), ct);

    return Results.Ok(new
    {
        guid,
        url = publicUrl,
        status = asset.ExtractionStatus
    });
});

// B. 查询单个或批量 MediaAsset 元数据（供编辑页侧边栏轮询 VLM 状态）
app.MapGet("/api/media/{guid:guid}", async (Guid guid, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    return asset is null ? Results.NotFound() : Results.Ok(asset);
});

app.MapPost("/api/media/batch", async (Guid[] guids, AppDbContext db) =>
{
    if (guids == null || guids.Length == 0)
        return Results.Ok(Array.Empty<MediaAsset>());

    var assets = await db.MediaAssets
        .Where(a => guids.Contains(a.AssetGuid))
        .ToListAsync();

    return Results.Ok(assets);
});

// C. 人工修正/保存 ImageHint 与 RagStructuredText
app.MapPut("/api/media/{guid:guid}", async (Guid guid, UpdateMediaAssetDto dto, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    if (asset is null) return Results.NotFound();

    asset.ImageHint = dto.ImageHint ?? string.Empty;
    asset.RagStructuredText = dto.RagStructuredText ?? string.Empty;
    asset.UpdatedAt = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(asset);
});

// D. RAG 导出/切片验证接口（将正文图片链接替换为旁路结构化 Markdown）
app.MapGet("/api/documents/{id:int}/rag-payload", async (int id, AppDbContext db) =>
{
    var doc = await db.PolicyDocuments.FindAsync(id);
    if (doc is null) return Results.NotFound();

    var enrichedText = Regex.Replace(
        doc.MarkdownContent,
        @"!\[(.*?)\]\(/uploads/([0-9a-fA-F-]+)\.[a-zA-Z]+\)",
        match =>
        {
            var alt = match.Groups[1].Value;
            if (Guid.TryParse(match.Groups[2].Value, out var guid))
            {
                var asset = db.MediaAssets.Find(guid);
                if (asset != null)
                {
                    return $"\n[图表数据: {alt} | 摘要: {asset.ImageHint}]\n{asset.RagStructuredText}\n";
                }
            }
            return match.Value;
        });

    return Results.Ok(new { doc.StockTicker, doc.Title, EnrichedForRag = enrichedText });
});

app.Run();

public record UpdateMediaAssetDto(string? ImageHint, string? RagStructuredText);
"""

files["Pages/Documents/Edit.cshtml.cs"] = """using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ResearchMvp.Data;
using ResearchMvp.Models;

namespace ResearchMvp.Pages.Documents;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;

    public EditModel(AppDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public PolicyDocument Document { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var existing = await _db.PolicyDocuments.FindAsync(id.Value);
            if (existing is null) return NotFound();
            Document = existing;
        }
        else
        {
            Document = new PolicyDocument
            {
                StockTicker = "AAPL",
                Title = "新投研文档",
                MarkdownContent = "# 投研笔记\n\n在此处直接 Ctrl+V 粘贴表格截图，系统会自动上传并调用后台 VLM 提取 Markdown 表格。\n"
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        Document.UpdatedAt = DateTime.UtcNow;

        if (Document.Id == 0)
        {
            _db.PolicyDocuments.Add(Document);
        }
        else
        {
            var existing = await _db.PolicyDocuments.FindAsync(Document.Id);
            if (existing is null) return NotFound();

            existing.StockTicker = Document.StockTicker;
            existing.Title = Document.Title;
            existing.SourceUrl = Document.SourceUrl;
            existing.MarkdownContent = Document.MarkdownContent;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        StatusMessage = "文档已保存至 SQLite。";
        return RedirectToPage(new { id = Document.Id });
    }
}
"""

files["Pages/Documents/Edit.cshtml"] = """@page "{id:int?}"
@model ResearchMvp.Pages.Documents.EditModel
@{
    ViewData["Title"] = Model.Document.Id == 0 ? "新建投研文档" : $"编辑: {Model.Document.Title}";
}

<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.css">
<style>
    .editor-shell {
        display: grid;
        grid-template-columns: 1fr 380px;
        gap: 1.25rem;
        align-items: start;
    }
    @@media (max-width: 1024px) {
        .editor-shell {
            grid-template-columns: 1fr;
        }
    }
    .asset-sidebar {
        background: #f8fafc;
        border: 1px solid #e2e8f0;
        border-radius: 10px;
        padding: 1rem;
        position: sticky;
        top: 1rem;
        max-height: calc(100vh - 2rem);
        overflow-y: auto;
    }
    .asset-card {
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        padding: 0.75rem;
        margin-bottom: 0.85rem;
        transition: border-color 0.2s;
    }
    .asset-card:hover {
        border-color: #3b82f6;
    }
    .asset-thumb {
        width: 100%;
        max-height: 150px;
        object-fit: contain;
        background: #f1f5f9;
        border-radius: 6px;
        margin-bottom: 0.5rem;
        cursor: zoom-in;
    }
    .badge-status {
        font-size: 0.75rem;
        padding: 0.15rem 0.45rem;
        border-radius: 999px;
        font-weight: 600;
    }
    .badge-pending { background: #fef3c7; color: #92400e; }
    .badge-processing { background: #dbeafe; color: #1e40af; }
    .badge-completed { background: #dcfce7; color: #166534; }
    .badge-failed { background: #fee2e2; color: #991b1b; }
    .EasyMDEContainer .CodeMirror {
        min-height: 520px;
    }
</style>

<div class="container-fluid py-3">
    <div class="d-flex justify-content-between align-items-center mb-3">
        <h4 class="mb-0">@ViewData["Title"]</h4>
        <div class="d-flex gap-2">
            @if (Model.Document.Id > 0)
            {
                <a class="btn btn-outline-secondary btn-sm" href="/api/documents/@Model.Document.Id/rag-payload" target="_blank">
                    预览 RAG Payload
                </a>
            }
            <button type="button" class="btn btn-outline-primary btn-sm" id="btnRefreshAssets">
                刷新侧边栏图表
            </button>
        </div>
    </div>

    @if (!string.IsNullOrEmpty(Model.StatusMessage))
    {
        <div class="alert alert-success py-2">@Model.StatusMessage</div>
    }

    <form method="post" id="docForm">
        <input type="hidden" asp-for="Document.Id" />

        <div class="row g-2 mb-3">
            <div class="col-md-2">
                <label class="form-label small text-muted mb-1">股票代码 (Ticker)</label>
                <input asp-for="Document.StockTicker" class="form-control form-control-sm" placeholder="AAPL" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">文档标题</label>
                <input asp-for="Document.Title" class="form-control form-control-sm" placeholder="Q4 财报电话会纪要" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">原文链接 (Source URL)</label>
                <input asp-for="Document.SourceUrl" class="form-control form-control-sm" placeholder="https://..." />
            </div>
        </div>

        <div class="editor-shell">
            <!-- 左侧：EasyMDE 编辑器 -->
            <div>
                <textarea id="markdownEditor" asp-for="Document.MarkdownContent"></textarea>
                <div class="mt-2 d-flex justify-content-between align-items-center">
                    <span class="small text-muted" id="uploadStatus">提示：直接在编辑器中 Ctrl+V 粘贴截图，自动上传并触发后台 VLM 提取表格。</span>
                    <button type="submit" class="btn btn-primary px-4">保存文档</button>
                </div>
            </div>

            <!-- 右侧：资产抽屉（联动 RagStructuredText） -->
            <aside class="asset-sidebar">
                <div class="d-flex justify-content-between align-items-center mb-2">
                    <h6 class="mb-0">本文引用图表资产 (<span id="assetCount">0</span>)</h6>
                </div>
                <p class="small text-muted mb-3">
                    自动扫描正文中的 <code>/uploads/{guid}.*</code>，后台 VLM 解析完成后自动填充 Markdown 表格，可在此人工修正并保存。
                </p>
                <div id="assetList">
                    <div class="text-muted small">正文中尚未检测到上传截图。</div>
                </div>
            </aside>
        </div>
    </form>
</div>

<script src="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.js"></script>
<script>
    (function () {
        const statusEl = document.getElementById('uploadStatus');
        const assetListEl = document.getElementById('assetList');
        const assetCountEl = document.getElementById('assetCount');
        const btnRefresh = document.getElementById('btnRefreshAssets');

        // 1. 初始化 EasyMDE
        const easyMDE = new EasyMDE({
            element: document.getElementById('markdownEditor'),
            spellChecker: false,
            autosave: { enabled: false },
            placeholder: "输入 Markdown 内容，或直接 Ctrl+V 粘贴剪贴板截图...",
            toolbar: [
                "bold", "italic", "heading", "|",
                "quote", "unordered-list", "ordered-list", "table", "|",
                "link", "image", "code", "|",
                "preview", "side-by-side", "fullscreen"
            ]
        });

        // 2. 拦截剪贴板粘贴事件：上传截图 -> 插入 Markdown -> 触发侧边栏联动
        easyMDE.codemirror.on('paste', async (cm, event) => {
            const items = (event.clipboardData || window.clipboardData)?.items;
            if (!items) return;

            for (const item of items) {
                if (item.type.indexOf('image') === 0) {
                    event.preventDefault();
                    const blob = item.getAsFile();
                    if (!blob) continue;

                    const placeholder = `![正在上传截图...](uploading-${Date.now()})`;
                    const cursor = cm.getCursor();
                    cm.replaceRange(placeholder, cursor);
                    statusEl.textContent = "正在上传截图至 /api/media/upload ...";

                    try {
                        const formData = new FormData();
                        formData.append('file', blob, `paste-${Date.now()}.png`);

                        const resp = await fetch('/api/media/upload', {
                            method: 'POST',
                            body: formData
                        });

                        if (!resp.ok) throw new Error(`上传失败: HTTP ${resp.status}`);
                        const data = await resp.json();

                        // 将占位符替换为正式图床 URL
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![图表待补充](${data.url})`));
                        statusEl.textContent = `上传成功 (${data.guid})，已提交后台 VLM 提取任务...`;

                        // 立即扫描并启动轮询
                        await syncAssetsFromMarkdown();
                        startPollingIfNeeded();
                    } catch (err) {
                        console.error(err);
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![上传失败]()`));
                        statusEl.textContent = `上传失败：${err.message}`;
                    }
                    break;
                }
            }
        });

        // 3. 正则扫描正文中的所有 /uploads/{guid}.*
        function extractGuidsFromMarkdown(markdown) {
            const regex = /\/uploads\/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.[a-zA-Z0-9]+/g;
            const set = new Set();
            let match;
            while ((match = regex.exec(markdown)) !== null) {
                set.add(match[1].toLowerCase());
            }
            return Array.from(set);
        }

        function getBadgeClass(status) {
            switch ((status || '').toLowerCase()) {
                case 'completed': return 'badge-completed';
                case 'processing': return 'badge-processing';
                case 'failed': return 'badge-failed';
                default: return 'badge-pending';
            }
        }

        // 记录正在编辑中的 textarea，避免轮询刷新覆盖用户输入
        const dirtyGuids = new Set();
        let pollTimer = null;

        async function syncAssetsFromMarkdown() {
            const guids = extractGuidsFromMarkdown(easyMDE.value());
            assetCountEl.textContent = guids.length;

            if (guids.length === 0) {
                assetListEl.innerHTML = '<div class="text-muted small">正文中尚未检测到上传截图。</div>';
                return false;
            }

            const resp = await fetch('/api/media/batch', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(guids)
            });
            if (!resp.ok) return false;

            const assets = await resp.json();
            const hasPending = assets.some(a => a.extractionStatus === 'Pending' || a.extractionStatus === 'Processing');

            assets.forEach(asset => {
                const guid = asset.assetGuid.toLowerCase();
                let card = document.getElementById(`asset-card-${guid}`);
                if (!card) {
                    card = document.createElement('div');
                    card.className = 'asset-card';
                    card.id = `asset-card-${guid}`;
                    card.innerHTML = `
                        <div class="d-flex justify-content-between align-items-center mb-1">
                            <span class="small text-muted text-truncate" title="${guid}">${guid.slice(0, 8)}...</span>
                            <span class="badge-status ${getBadgeClass(asset.extractionStatus)}" id="badge-${guid}">${asset.extractionStatus}</span>
                        </div>
                        <a href="${asset.filePath}" target="_blank">
                            <img src="${asset.filePath}" class="asset-thumb" alt="thumb" />
                        </a>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">摘要 (ImageHint)</label>
                            <textarea class="form-control form-control-sm" rows="2" id="hint-${guid}"></textarea>
                        </div>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">结构化表格 (RagStructuredText)</label>
                            <textarea class="form-control form-control-sm font-monospace" rows="5" id="rag-${guid}" placeholder="等待 VLM 自动提取，或手动输入 Markdown 表格..."></textarea>
                        </div>
                        <div class="d-flex justify-content-between align-items-center">
                            <span class="small text-danger" id="err-${guid}"></span>
                            <button type="button" class="btn btn-sm btn-success" data-save-guid="${guid}">保存元数据</button>
                        </div>
                    `;
                    assetListEl.innerHTML === '<div class="text-muted small">正文中尚未检测到上传截图。</div>' && (assetListEl.innerHTML = '');
                    assetListEl.appendChild(card);

                    const hintInput = card.querySelector(`#hint-${guid}`);
                    const ragInput = card.querySelector(`#rag-${guid}`);
                    const saveBtn = card.querySelector(`[data-save-guid="${guid}"]`);

                    hintInput.addEventListener('input', () => dirtyGuids.add(guid));
                    ragInput.addEventListener('input', () => dirtyGuids.add(guid));

                    saveBtn.addEventListener('click', async () => {
                        saveBtn.disabled = true;
                        saveBtn.textContent = '保存中...';
                        try {
                            const putResp = await fetch(`/api/media/${guid}`, {
                                method: 'PUT',
                                headers: { 'Content-Type': 'application/json' },
                                body: JSON.stringify({
                                    imageHint: hintInput.value,
                                    ragStructuredText: ragInput.value
                                })
                            });
                            if (!putResp.ok) throw new Error(`HTTP ${putResp.status}`);
                            dirtyGuids.delete(guid);
                            saveBtn.textContent = '已保存';
                            setTimeout(() => { saveBtn.textContent = '保存元数据'; saveBtn.disabled = false; }, 1200);
                        } catch (e) {
                            alert(`保存失败: ${e.message}`);
                            saveBtn.textContent = '保存元数据';
                            saveBtn.disabled = false;
                        }
                    });
                }

                // 更新状态徽章
                const badge = document.getElementById(`badge-${guid}`);
                if (badge) {
                    badge.className = `badge-status ${getBadgeClass(asset.extractionStatus)}`;
                    badge.textContent = asset.extractionStatus;
                }

                const errEl = document.getElementById(`err-${guid}`);
                if (errEl) {
                    errEl.textContent = asset.lastError ? `错误: ${asset.lastError}` : '';
                }

                // 仅在用户未手动修改该卡片时刷新 textarea
                if (!dirtyGuids.has(guid)) {
                    const hintEl = document.getElementById(`hint-${guid}`);
                    const ragEl = document.getElementById(`rag-${guid}`);
                    if (hintEl && hintEl.value !== (asset.imageHint || '')) hintEl.value = asset.imageHint || '';
                    if (ragEl && ragEl.value !== (asset.ragStructuredText || '')) ragEl.value = asset.ragStructuredText || '';
                }
            });

            // 移除正文中已删除的图片卡片
            Array.from(assetListEl.querySelectorAll('.asset-card')).forEach(card => {
                const id = card.id.replace('asset-card-', '');
                if (!guids.includes(id)) card.remove();
            });

            return hasPending;
        }

        function startPollingIfNeeded() {
            if (pollTimer) return;
            pollTimer = setInterval(async () => {
                const stillPending = await syncAssetsFromMarkdown();
                if (!stillPending) {
                    clearInterval(pollTimer);
                    pollTimer = null;
                    statusEl.textContent = "所有截图的后台 VLM 提取任务已处理完毕。";
                }
            }, 2500);
        }

        // 正文变化防抖扫描
        let debounceTimer = null;
        easyMDE.codemirror.on('change', () => {
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => {
                syncAssetsFromMarkdown();
            }, 600);
        });

        btnRefresh.addEventListener('click', () => {
            syncAssetsFromMarkdown().then(pending => {
                if (pending) startPollingIfNeeded();
            });
        });

        // 首次加载时同步侧边栏
        syncAssetsFromMarkdown().then(pending => {
            if (pending) startPollingIfNeeded();
        });
    })();
</script>
"""

files["doc/system-architect.md"] = """# 系统架构文档 (System Architecture)

## 1. 架构目标
本 MVP 旨在用最少的依赖与零前端构建链，跑通 **投研 Markdown 知识入库 → 剪贴板截图自动落盘并生成 GUID → 后台多模态大模型（VLM）异步提取表格 → RAG 旁路文本注入** 的完整闭环。

## 2. 技术栈
- **Web 框架**：ASP.NET Core 8 Razor Pages + Minimal APIs
- **数据存储**：EF Core 8 + SQLite（单文件 `research_mvp.db`）
- **文件存储**：本地静态目录 `wwwroot/uploads/{guid}.png`
- **前端编辑器**：EasyMDE (CDN 引入，零 npm/webpack 编译)
- **异步任务**：`System.Threading.Channels` 内存队列 + `BackgroundService` (`VlmBackgroundWorker`)
- **VLM 接入**：兼容 OpenAI Chat Completions 多模态协议的 `OpenAiCompatibleVlmClient`

## 3. 核心组件与数据流

```text
[投研人员浏览器: Pages/Documents/Edit.cshtml]
       │  (1) Ctrl+V 粘贴截图
       ▼
[POST /api/media/upload]
       │  (2) 写入 wwwroot/uploads/{guid}.png
       │  (3) SQLite 插入 MediaAssets (Status = Pending)
       │  (4) 入队 VlmExtractionQueue
       ▼
[VlmBackgroundWorker (BackgroundService)]
       │  (5) 异步出队，更新 Status = Processing
       │  (6) 调用 OpenAiCompatibleVlmClient (Base64 Image -> Markdown Table)
       │  (7) 回写 RagStructuredText 与 ImageHint，Status = Completed
       ▼
[侧边栏自动轮询 /api/media/batch] ◄── 投研人员可随时人工修正并 PUT /api/media/{guid}
       │
       ▼
[GET /api/documents/{id}/rag-payload]
       └── 正则匹配正文 /uploads/{guid}.*，将 RagStructuredText 无缝注入用于 Embedding/RAG

```

## 4. 演进路径

1. **队列持久化**：将内存 `Channel` 替换为 Hangfire / SQLite 任务表或 Redis Stream，避免进程重启丢失未完成任务。
2. **对象存储**：将 `wwwroot/uploads` 替换为 S3 / OSS / Azure Blob，并在 `MediaAsset` 中保存 CDN URL。
3. **RAG 切片引擎**：在 `rag-payload` 基础上接入向量数据库（如 Qdrant / pgvector），按 Markdown 标题层级切片。
"""

files["doc/design.md"] = """# 详细设计文档 (Design Specification)

## 1. 数据模型设计 (SQLite)

### 1.1 `PolicyDocuments`（投研文档表）

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `Id` | `INTEGER (PK)` | 自增主键 |
| `StockTicker` | `TEXT` | 股票代码，如 `AAPL` |
| `Title` | `TEXT` | 文档标题 |
| `SourceUrl` | `TEXT` | 原文链接备查 |
| `MarkdownContent` | `TEXT` | 标准 Markdown 正文（仅含 `![alt](/uploads/{guid}.png)`） |
| `UpdatedAt` | `DATETIME` | 最后更新时间 (UTC) |

### 1.2 `MediaAssets`（图床资产与 RAG 隐藏元数据表）

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `AssetGuid` | `TEXT (PK)` | GUID 主键 |
| `FilePath` | `TEXT` | 对外访问路径，如 `/uploads/{guid}.png` |
| `ImageHint` | `TEXT` | 图表摘要（供人工与检索理解） |
| `RagStructuredText` | `TEXT` | VLM 提取或人工修正的 Markdown 表格文本 |
| `ExtractionStatus` | `TEXT` | `Pending` / `Processing` / `Completed` / `Failed` |
| `LastError` | `TEXT?` | 失败原因记录 |
| `CreatedAt` | `DATETIME` | 创建时间 (UTC) |
| `UpdatedAt` | `DATETIME?` | 更新时间 (UTC) |

## 2. API 接口契约

* **`POST /api/media/upload`**：接收 `multipart/form-data` (`file`)，保存图片、写入 `MediaAssets`、入队 VLM 任务，返回 `{ guid, url, status }`。
* **`GET /api/media/{guid}`**：查询单张图片资产详情与提取状态。
* **`POST /api/media/batch`**：接收 `Guid[]`，批量返回当前文档引用的所有图片元数据，供编辑页侧边栏渲染与轮询。
* **`PUT /api/media/{guid}`**：接收 `{ imageHint, ragStructuredText }`，人工覆盖保存元数据。
* **`GET /api/documents/{id}/rag-payload`**：通过正则将正文中的图片引用替换为 `[图表数据: alt | 摘要: ImageHint]\n{RagStructuredText}`，输出给下游 RAG 向量化链路。

## 3. 前端编辑页联动设计 (`Pages/Documents/Edit.cshtml`)

1. **剪贴板拦截**：监听 EasyMDE 内部 CodeMirror 的 `paste` 事件，识别 `image/*` 类型后阻止默认粘贴，先插入占位符，上传完成后替换为真实 `/uploads/{guid}.png`。
2. **正则扫描与双向绑定**：每次粘贴或正文变更（600ms 防抖）后扫描 `/uploads/{guid}.*`，调用 `/api/media/batch` 同步右侧资产卡片。
3. **防覆盖轮询**：当存在 `Pending` 或 `Processing` 资产时，每 2.5 秒轮询一次；一旦用户修改某张卡片的 `<textarea>`，将其加入 `dirtyGuids` 集合，防止轮询覆盖用户输入，直到点击「保存元数据」。

## 4. VLM 后台任务设计

* 默认 `Vlm:Enabled = false`，开箱即用返回 Mock 表格数据以便本地联调。
* 将 `appsettings.json` 中的 `Vlm:Enabled` 设为 `true` 并填入 `Endpoint` / `ApiKey` / `Model`，即可无缝切换至 GPT-4o、Qwen-VL 或任意兼容 OpenAI 协议的多模态模型。
"""

# Write all files

for rel_path, content in files.items():
full_path = os.path.join(base_dir, rel_path)
os.makedirs(os.path.dirname(full_path), exist_ok=True)
with open(full_path, "w", encoding="utf-8") as f:
f.write(content)

# Create zip

zip_name = "ResearchMvp_AspNetCore8.zip"
with zipfile.ZipFile(zip_name, "w", zipfile.ZIP_DEFLATED) as zf:
for root, _, filenames in os.walk(base_dir):
for fname in filenames:
fpath = os.path.join(root, fname)
arcname = os.path.relpath(fpath, start=".")
zf.write(fpath, arcname)

print(f"Created {zip_name} successfully. Size: {os.path.getsize(zip_name)} bytes")

```

```text?code_stdout&code_event_index=1
Traceback (most recent call last):
  File "<xbox-string>", line 203
    | 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
                                   ^
SyntaxError: invalid decimal literal


```

```python
import os
import zipfile

base_dir = "ResearchMvp"
os.makedirs(base_dir, exist_ok=True)

files = {}

files["ResearchMvp.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Markdig" Version="0.37.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="8.0.10" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.10">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>

</Project>
"""

files["appsettings.json"] = """{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=research_mvp.db"
  },
  "Vlm": {
    "Enabled": false,
    "Endpoint": "https://api.openai.com/v1/chat/completions",
    "ApiKey": "YOUR_API_KEY_HERE",
    "Model": "gpt-4o-mini",
    "SystemPrompt": "你是一个严谨的金融投研表格提取助手。请将图片中的所有表格、关键指标和财务数据准确转换为标准 Markdown 表格。如果图片中包含多个表格，请逐一提取并附上简短标题。同时在第一行用 [SUMMARY: 一句话摘要] 格式输出图表核心结论。不要输出多余的寒暄。"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
"""

files["Models/PolicyDocument.cs"] = """namespace ResearchMvp.Models;

/// <summary>
/// 投研文档 / Policy 缓存表
/// </summary>
public class PolicyDocument
{
    public int Id { get; set; }
    public string StockTicker { get; set; } = string.Empty; // 如 "AAPL"
    public string Title { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;   // 原文链接备查
    public string MarkdownContent { get; set; } = string.Empty; // 只存标准 Markdown 和 ![alt](/uploads/{guid}.png)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
"""

files["Models/MediaAsset.cs"] = """using System.ComponentModel.DataAnnotations;

namespace ResearchMvp.Models;

/// <summary>
/// 图床资产与 RAG 隐藏元数据表（以 GUID 为主键）
/// </summary>
public class MediaAsset
{
    [Key]
    public Guid AssetGuid { get; set; }
    public string FilePath { get; set; } = string.Empty;          // 如 "/uploads/550e8400....png"
    public string ImageHint { get; set; } = string.Empty;         // 人类/检索简述
    public string RagStructuredText { get; set; } = string.Empty; // 复杂表格提取的 Markdown/JSON 隐藏文本
    public string ExtractionStatus { get; set; } = "Pending";     // Pending | Processing | Completed | Failed
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
"""

files["Data/AppDbContext.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Models;

namespace ResearchMvp.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
}
"""

files["Services/VlmOptions.cs"] = """namespace ResearchMvp.Services;

public class VlmOptions
{
    public const string SectionName = "Vlm";

    /// <summary>
    /// 是否启用真实 VLM API 调用；为 false 时使用内置 Mock 模式方便本地 MVP 联调。
    /// </summary>
    public bool Enabled { get; set; } = false;
    public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string SystemPrompt { get; set; } =
        "你是一个严谨的金融投研表格提取助手。请将图片中的表格转换为标准 Markdown 表格。";
}
"""

files["Services/VlmExtractionQueue.cs"] = """using System.Threading.Channels;

namespace ResearchMvp.Services;

public record VlmExtractionJob(Guid AssetGuid, string FullFilePath);

public interface IVlmExtractionQueue
{
    ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default);
    ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 基于 System.Threading.Channels 的轻量内存任务队列，零外部依赖（MVP 阶段无需 Redis/RabbitMQ）。
/// </summary>
public sealed class VlmExtractionQueue : IVlmExtractionQueue
{
    private readonly Channel<VlmExtractionJob> _channel;

    public VlmExtractionQueue(int capacity = 200)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        };
        _channel = Channel.CreateBounded<VlmExtractionJob>(options);
    }

    public ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
"""

files["Services/VlmClient.cs"] = '''using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ResearchMvp.Services;

public record VlmExtractionResult(string SummaryHint, string MarkdownTable);

public interface IVlmClient
{
    Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default);
}

/// <summary>
/// 兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板。
/// 可直接对接 GPT-4o / Qwen-VL-Max / Gemini OpenAI-compatible 网关等。
/// </summary>
public sealed class OpenAiCompatibleVlmClient : IVlmClient
{
    private readonly HttpClient _httpClient;
    private readonly VlmOptions _options;
    private readonly ILogger<OpenAiCompatibleVlmClient> _logger;

    public OpenAiCompatibleVlmClient(
        HttpClient httpClient,
        IOptions<VlmOptions> options,
        ILogger<OpenAiCompatibleVlmClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("VLM 未开启真实调用（Vlm:Enabled=false），返回 Mock 提取结果：{Path}", fullFilePath);
            await Task.Delay(1200, cancellationToken); // 模拟异步推理耗时
            return new VlmExtractionResult(
                SummaryHint: "Mock：财务指标同比对比表（请在 appsettings.json 配置 Vlm:Enabled=true）",
                MarkdownTable: """
| 指标 | FY24 | FY25 | YoY |
| :--- | ---: | ---: | ---: |
| 营业收入 (\$B) | 383.2 | 391.0 | +2.0% |
| 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
| 净利润 (\$B) | 97.0 | 101.2 | +4.3% |
""".Trim()
            );
        }

        if (!File.Exists(fullFilePath))
            throw new FileNotFoundException("未找到待解析的截图文件", fullFilePath);

        var imageBytes = await File.ReadAllBytesAsync(fullFilePath, cancellationToken);
        var base64 = Convert.ToBase64String(imageBytes);
        var mimeType = Path.GetExtension(fullFilePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/png"
        };

        var payload = new
        {
            model = _options.Model,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = _options.SystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "请提取该投研截图中的所有表格并转换为 Markdown，同时给出 [SUMMARY: ...] 摘要。" },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64}" } }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"VLM API 调用失败 ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var rawText = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        var summary = "VLM 自动提取图表";
        var markdown = rawText.Trim();

        // 解析首行可选的 [SUMMARY: ...]
        var lines = markdown.Split('\n');
        if (lines.Length > 0 && lines[0].Trim().StartsWith("[SUMMARY:", StringComparison.OrdinalIgnoreCase))
        {
            var first = lines[0].Trim();
            summary = first.Replace("[SUMMARY:", "", StringComparison.OrdinalIgnoreCase).TrimEnd(']').Trim();
            markdown = string.Join('\n', lines.Skip(1)).Trim();
        }

        return new VlmExtractionResult(summary, markdown);
    }
}
'''

files["Services/VlmBackgroundWorker.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;

namespace ResearchMvp.Services;

/// <summary>
/// 后台消费者服务：监听 VlmExtractionQueue，调用 VLM 提取 Markdown 表格并回写 SQLite。
/// </summary>
public sealed class VlmBackgroundWorker : BackgroundService
{
    private readonly IVlmExtractionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VlmBackgroundWorker> _logger;

    public VlmBackgroundWorker(
        IVlmExtractionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<VlmBackgroundWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("VlmBackgroundWorker 已启动，等待截图解析任务...");

        while (!stoppingToken.IsCancellationRequested)
        {
            VlmExtractionJob job;
            try
            {
                job = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await ProcessJobAsync(job, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理 VLM 解析任务失败: AssetGuid={Guid}", job.AssetGuid);
            }
        }
    }

    private async Task ProcessJobAsync(VlmExtractionJob job, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vlmClient = scope.ServiceProvider.GetRequiredService<IVlmClient>();

        var asset = await db.MediaAssets.FirstOrDefaultAsync(a => a.AssetGuid == job.AssetGuid, ct);
        if (asset is null)
        {
            _logger.LogWarning("未找到对应 MediaAsset 记录，跳过: {Guid}", job.AssetGuid);
            return;
        }

        asset.ExtractionStatus = "Processing";
        asset.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await vlmClient.ExtractTableMarkdownAsync(job.FullFilePath, ct);

            // 避免覆盖用户已经手动填写的内容：仅在为空或仍为默认占位文本时更新 ImageHint
            if (string.IsNullOrWhiteSpace(asset.ImageHint) || asset.ImageHint == "待补充图表摘要")
            {
                asset.ImageHint = result.SummaryHint;
            }

            asset.RagStructuredText = result.MarkdownTable;
            asset.ExtractionStatus = "Completed";
            asset.LastError = null;
            asset.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            _logger.LogInformation("VLM 解析完成并写入 SQLite: AssetGuid={Guid}", job.AssetGuid);
        }
        catch (Exception ex)
        {
            asset.ExtractionStatus = "Failed";
            asset.LastError = ex.Message;
            asset.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
"""

files["Program.cs"] = """using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;
using ResearchMvp.Models;
using ResearchMvp.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Razor Pages & EF Core SQLite
builder.Services.AddRazorPages();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=research_mvp.db"));

// 2. VLM 后台任务队列与 Worker 注册
builder.Services.Configure<VlmOptions>(builder.Configuration.GetSection(VlmOptions.SectionName));
builder.Services.AddSingleton<IVlmExtractionQueue, VlmExtractionQueue>();
builder.Services.AddHttpClient<IVlmClient, OpenAiCompatibleVlmClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddHostedService<VlmBackgroundWorker>();

var app = builder.Build();

// 自动建表（MVP 阶段省去手动迁移命令）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();

// ==================== Minimal APIs ====================

// A. 上传剪贴板截图，生成 GUID 并触发 VLM 后台解析
app.MapPost("/api/media/upload", async (
    IFormFile file,
    AppDbContext db,
    IWebHostEnvironment env,
    IVlmExtractionQueue queue,
    CancellationToken ct) =>
{
    if (file == null || file.Length == 0)
        return Results.BadRequest(new { error = "未接收到有效图片文件" });

    var guid = Guid.NewGuid();
    var ext = Path.GetExtension(file.FileName);
    if (string.IsNullOrEmpty(ext)) ext = ".png";

    var uploadDir = Path.Combine(env.WebRootPath, "uploads");
    Directory.CreateDirectory(uploadDir);
    var fileName = $"{guid}{ext}";
    var fullPath = Path.Combine(uploadDir, fileName);

    await using (var stream = new FileStream(fullPath, FileMode.Create))
    {
        await file.CopyToAsync(stream, ct);
    }

    var publicUrl = $"/uploads/{fileName}";
    var asset = new MediaAsset
    {
        AssetGuid = guid,
        FilePath = publicUrl,
        ImageHint = "待补充图表摘要",
        RagStructuredText = "",
        ExtractionStatus = "Pending",
        CreatedAt = DateTime.UtcNow
    };

    db.MediaAssets.Add(asset);
    await db.SaveChangesAsync(ct);

    // 推入后台队列异步调用 VLM
    await queue.EnqueueAsync(new VlmExtractionJob(guid, fullPath), ct);

    return Results.Ok(new
    {
        guid,
        url = publicUrl,
        status = asset.ExtractionStatus
    });
});

// B. 查询单个或批量 MediaAsset 元数据（供编辑页侧边栏轮询 VLM 状态）
app.MapGet("/api/media/{guid:guid}", async (Guid guid, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    return asset is null ? Results.NotFound() : Results.Ok(asset);
});

app.MapPost("/api/media/batch", async (Guid[] guids, AppDbContext db) =>
{
    if (guids == null || guids.Length == 0)
        return Results.Ok(Array.Empty<MediaAsset>());

    var assets = await db.MediaAssets
        .Where(a => guids.Contains(a.AssetGuid))
        .ToListAsync();

    return Results.Ok(assets);
});

// C. 人工修正/保存 ImageHint 与 RagStructuredText
app.MapPut("/api/media/{guid:guid}", async (Guid guid, UpdateMediaAssetDto dto, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    if (asset is null) return Results.NotFound();

    asset.ImageHint = dto.ImageHint ?? string.Empty;
    asset.RagStructuredText = dto.RagStructuredText ?? string.Empty;
    asset.UpdatedAt = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(asset);
});

// D. RAG 导出/切片验证接口（将正文图片链接替换为旁路结构化 Markdown）
app.MapGet("/api/documents/{id:int}/rag-payload", async (int id, AppDbContext db) =>
{
    var doc = await db.PolicyDocuments.FindAsync(id);
    if (doc is null) return Results.NotFound();

    var enrichedText = Regex.Replace(
        doc.MarkdownContent,
        @"!\[(.*?)\]\(/uploads/([0-9a-fA-F-]+)\.[a-zA-Z]+\)",
        match =>
        {
            var alt = match.Groups[1].Value;
            if (Guid.TryParse(match.Groups[2].Value, out var guid))
            {
                var asset = db.MediaAssets.Find(guid);
                if (asset != null)
                {
                    return $"\n[图表数据: {alt} | 摘要: {asset.ImageHint}]\n{asset.RagStructuredText}\n";
                }
            }
            return match.Value;
        });

    return Results.Ok(new { doc.StockTicker, doc.Title, EnrichedForRag = enrichedText });
});

app.Run();

public record UpdateMediaAssetDto(string? ImageHint, string? RagStructuredText);
"""

files["Pages/Documents/Edit.cshtml.cs"] = """using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ResearchMvp.Data;
using ResearchMvp.Models;

namespace ResearchMvp.Pages.Documents;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;

    public EditModel(AppDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public PolicyDocument Document { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var existing = await _db.PolicyDocuments.FindAsync(id.Value);
            if (existing is null) return NotFound();
            Document = existing;
        }
        else
        {
            Document = new PolicyDocument
            {
                StockTicker = "AAPL",
                Title = "新投研文档",
                MarkdownContent = "# 投研笔记\n\n在此处直接 Ctrl+V 粘贴表格截图，系统会自动上传并调用后台 VLM 提取 Markdown 表格。\n"
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        Document.UpdatedAt = DateTime.UtcNow;

        if (Document.Id == 0)
        {
            _db.PolicyDocuments.Add(Document);
        }
        else
        {
            var existing = await _db.PolicyDocuments.FindAsync(Document.Id);
            if (existing is null) return NotFound();

            existing.StockTicker = Document.StockTicker;
            existing.Title = Document.Title;
            existing.SourceUrl = Document.SourceUrl;
            existing.MarkdownContent = Document.MarkdownContent;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        StatusMessage = "文档已保存至 SQLite。";
        return RedirectToPage(new { id = Document.Id });
    }
}
"""

files["Pages/Documents/Edit.cshtml"] = """@page "{id:int?}"
@model ResearchMvp.Pages.Documents.EditModel
@{
    ViewData["Title"] = Model.Document.Id == 0 ? "新建投研文档" : $"编辑: {Model.Document.Title}";
}

<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.css">
<style>
    .editor-shell {
        display: grid;
        grid-template-columns: 1fr 380px;
        gap: 1.25rem;
        align-items: start;
    }
    @@media (max-width: 1024px) {
        .editor-shell {
            grid-template-columns: 1fr;
        }
    }
    .asset-sidebar {
        background: #f8fafc;
        border: 1px solid #e2e8f0;
        border-radius: 10px;
        padding: 1rem;
        position: sticky;
        top: 1rem;
        max-height: calc(100vh - 2rem);
        overflow-y: auto;
    }
    .asset-card {
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        padding: 0.75rem;
        margin-bottom: 0.85rem;
        transition: border-color 0.2s;
    }
    .asset-card:hover {
        border-color: #3b82f6;
    }
    .asset-thumb {
        width: 100%;
        max-height: 150px;
        object-fit: contain;
        background: #f1f5f9;
        border-radius: 6px;
        margin-bottom: 0.5rem;
        cursor: zoom-in;
    }
    .badge-status {
        font-size: 0.75rem;
        padding: 0.15rem 0.45rem;
        border-radius: 999px;
        font-weight: 600;
    }
    .badge-pending { background: #fef3c7; color: #92400e; }
    .badge-processing { background: #dbeafe; color: #1e40af; }
    .badge-completed { background: #dcfce7; color: #166534; }
    .badge-failed { background: #fee2e2; color: #991b1b; }
    .EasyMDEContainer .CodeMirror {
        min-height: 520px;
    }
</style>

<div class="container-fluid py-3">
    <div class="d-flex justify-content-between align-items-center mb-3">
        <h4 class="mb-0">@ViewData["Title"]</h4>
        <div class="d-flex gap-2">
            @if (Model.Document.Id > 0)
            {
                <a class="btn btn-outline-secondary btn-sm" href="/api/documents/@Model.Document.Id/rag-payload" target="_blank">
                    预览 RAG Payload
                </a>
            }
            <button type="button" class="btn btn-outline-primary btn-sm" id="btnRefreshAssets">
                刷新侧边栏图表
            </button>
        </div>
    </div>

    @if (!string.IsNullOrEmpty(Model.StatusMessage))
    {
        <div class="alert alert-success py-2">@Model.StatusMessage</div>
    }

    <form method="post" id="docForm">
        <input type="hidden" asp-for="Document.Id" />

        <div class="row g-2 mb-3">
            <div class="col-md-2">
                <label class="form-label small text-muted mb-1">股票代码 (Ticker)</label>
                <input asp-for="Document.StockTicker" class="form-control form-control-sm" placeholder="AAPL" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">文档标题</label>
                <input asp-for="Document.Title" class="form-control form-control-sm" placeholder="Q4 财报电话会纪要" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">原文链接 (Source URL)</label>
                <input asp-for="Document.SourceUrl" class="form-control form-control-sm" placeholder="https://..." />
            </div>
        </div>

        <div class="editor-shell">
            <!-- 左侧：EasyMDE 编辑器 -->
            <div>
                <textarea id="markdownEditor" asp-for="Document.MarkdownContent"></textarea>
                <div class="mt-2 d-flex justify-content-between align-items-center">
                    <span class="small text-muted" id="uploadStatus">提示：直接在编辑器中 Ctrl+V 粘贴截图，自动上传并触发后台 VLM 提取表格。</span>
                    <button type="submit" class="btn btn-primary px-4">保存文档</button>
                </div>
            </div>

            <!-- 右侧：资产抽屉（联动 RagStructuredText） -->
            <aside class="asset-sidebar">
                <div class="d-flex justify-content-between align-items-center mb-2">
                    <h6 class="mb-0">本文引用图表资产 (<span id="assetCount">0</span>)</h6>
                </div>
                <p class="small text-muted mb-3">
                    自动扫描正文中的 <code>/uploads/{guid}.*</code>，后台 VLM 解析完成后自动填充 Markdown 表格，可在此人工修正并保存。
                </p>
                <div id="assetList">
                    <div class="text-muted small">正文中尚未检测到上传截图。</div>
                </div>
            </aside>
        </div>
    </form>
</div>

<script src="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.js"></script>
<script>
    (function () {
        const statusEl = document.getElementById('uploadStatus');
        const assetListEl = document.getElementById('assetList');
        const assetCountEl = document.getElementById('assetCount');
        const btnRefresh = document.getElementById('btnRefreshAssets');

        // 1. 初始化 EasyMDE
        const easyMDE = new EasyMDE({
            element: document.getElementById('markdownEditor'),
            spellChecker: false,
            autosave: { enabled: false },
            placeholder: "输入 Markdown 内容，或直接 Ctrl+V 粘贴剪贴板截图...",
            toolbar: [
                "bold", "italic", "heading", "|",
                "quote", "unordered-list", "ordered-list", "table", "|",
                "link", "image", "code", "|",
                "preview", "side-by-side", "fullscreen"
            ]
        });

        // 2. 拦截剪贴板粘贴事件：上传截图 -> 插入 Markdown -> 触发侧边栏联动
        easyMDE.codemirror.on('paste', async (cm, event) => {
            const items = (event.clipboardData || window.clipboardData)?.items;
            if (!items) return;

            for (const item of items) {
                if (item.type.indexOf('image') === 0) {
                    event.preventDefault();
                    const blob = item.getAsFile();
                    if (!blob) continue;

                    const placeholder = `![正在上传截图...](uploading-${Date.now()})`;
                    const cursor = cm.getCursor();
                    cm.replaceRange(placeholder, cursor);
                    statusEl.textContent = "正在上传截图至 /api/media/upload ...";

                    try {
                        const formData = new FormData();
                        formData.append('file', blob, `paste-${Date.now()}.png`);

                        const resp = await fetch('/api/media/upload', {
                            method: 'POST',
                            body: formData
                        });

                        if (!resp.ok) throw new Error(`上传失败: HTTP ${resp.status}`);
                        const data = await resp.json();

                        // 将占位符替换为正式图床 URL
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![图表待补充](${data.url})`));
                        statusEl.textContent = `上传成功 (${data.guid})，已提交后台 VLM 提取任务...`;

                        // 立即扫描并启动轮询
                        await syncAssetsFromMarkdown();
                        startPollingIfNeeded();
                    } catch (err) {
                        console.error(err);
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![上传失败]()`));
                        statusEl.textContent = `上传失败：${err.message}`;
                    }
                    break;
                }
            }
        });

        // 3. 正则扫描正文中的所有 /uploads/{guid}.*
        function extractGuidsFromMarkdown(markdown) {
            const regex = /\/uploads\/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.[a-zA-Z0-9]+/g;
            const set = new Set();
            let match;
            while ((match = regex.exec(markdown)) !== null) {
                set.add(match[1].toLowerCase());
            }
            return Array.from(set);
        }

        function getBadgeClass(status) {
            switch ((status || '').toLowerCase()) {
                case 'completed': return 'badge-completed';
                case 'processing': return 'badge-processing';
                case 'failed': return 'badge-failed';
                default: return 'badge-pending';
            }
        }

        // 记录正在编辑中的 textarea，避免轮询刷新覆盖用户输入
        const dirtyGuids = new Set();
        let pollTimer = null;

        async function syncAssetsFromMarkdown() {
            const guids = extractGuidsFromMarkdown(easyMDE.value());
            assetCountEl.textContent = guids.length;

            if (guids.length === 0) {
                assetListEl.innerHTML = '<div class="text-muted small">正文中尚未检测到上传截图。</div>';
                return false;
            }

            const resp = await fetch('/api/media/batch', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(guids)
            });
            if (!resp.ok) return false;

            const assets = await resp.json();
            const hasPending = assets.some(a => a.extractionStatus === 'Pending' || a.extractionStatus === 'Processing');

            assets.forEach(asset => {
                const guid = asset.assetGuid.toLowerCase();
                let card = document.getElementById(`asset-card-${guid}`);
                if (!card) {
                    card = document.createElement('div');
                    card.className = 'asset-card';
                    card.id = `asset-card-${guid}`;
                    card.innerHTML = `
                        <div class="d-flex justify-content-between align-items-center mb-1">
                            <span class="small text-muted text-truncate" title="${guid}">${guid.slice(0, 8)}...</span>
                            <span class="badge-status ${getBadgeClass(asset.extractionStatus)}" id="badge-${guid}">${asset.extractionStatus}</span>
                        </div>
                        <a href="${asset.filePath}" target="_blank">
                            <img src="${asset.filePath}" class="asset-thumb" alt="thumb" />
                        </a>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">摘要 (ImageHint)</label>
                            <textarea class="form-control form-control-sm" rows="2" id="hint-${guid}"></textarea>
                        </div>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">结构化表格 (RagStructuredText)</label>
                            <textarea class="form-control form-control-sm font-monospace" rows="5" id="rag-${guid}" placeholder="等待 VLM 自动提取，或手动输入 Markdown 表格..."></textarea>
                        </div>
                        <div class="d-flex justify-content-between align-items-center">
                            <span class="small text-danger" id="err-${guid}"></span>
                            <button type="button" class="btn btn-sm btn-success" data-save-guid="${guid}">保存元数据</button>
                        </div>
                    `;
                    assetListEl.innerHTML === '<div class="text-muted small">正文中尚未检测到上传截图。</div>' && (assetListEl.innerHTML = '');
                    assetListEl.appendChild(card);

                    const hintInput = card.querySelector(`#hint-${guid}`);
                    const ragInput = card.querySelector(`#rag-${guid}`);
                    const saveBtn = card.querySelector(`[data-save-guid="${guid}"]`);

                    hintInput.addEventListener('input', () => dirtyGuids.add(guid));
                    ragInput.addEventListener('input', () => dirtyGuids.add(guid));

                    saveBtn.addEventListener('click', async () => {
                        saveBtn.disabled = true;
                        saveBtn.textContent = '保存中...';
                        try {
                            const putResp = await fetch(`/api/media/${guid}`, {
                                method: 'PUT',
                                headers: { 'Content-Type': 'application/json' },
                                body: JSON.stringify({
                                    imageHint: hintInput.value,
                                    ragStructuredText: ragInput.value
                                })
                            });
                            if (!putResp.ok) throw new Error(`HTTP ${putResp.status}`);
                            dirtyGuids.delete(guid);
                            saveBtn.textContent = '已保存';
                            setTimeout(() => { saveBtn.textContent = '保存元数据'; saveBtn.disabled = false; }, 1200);
                        } catch (e) {
                            alert(`保存失败: ${e.message}`);
                            saveBtn.textContent = '保存元数据';
                            saveBtn.disabled = false;
                        }
                    });
                }

                // 更新状态徽章
                const badge = document.getElementById(`badge-${guid}`);
                if (badge) {
                    badge.className = `badge-status ${getBadgeClass(asset.extractionStatus)}`;
                    badge.textContent = asset.extractionStatus;
                }

                const errEl = document.getElementById(`err-${guid}`);
                if (errEl) {
                    errEl.textContent = asset.lastError ? `错误: ${asset.lastError}` : '';
                }

                // 仅在用户未手动修改该卡片时刷新 textarea
                if (!dirtyGuids.has(guid)) {
                    const hintEl = document.getElementById(`hint-${guid}`);
                    const ragEl = document.getElementById(`rag-${guid}`);
                    if (hintEl && hintEl.value !== (asset.imageHint || '')) hintEl.value = asset.imageHint || '';
                    if (ragEl && ragEl.value !== (asset.ragStructuredText || '')) ragEl.value = asset.ragStructuredText || '';
                }
            });

            // 移除正文中已删除的图片卡片
            Array.from(assetListEl.querySelectorAll('.asset-card')).forEach(card => {
                const id = card.id.replace('asset-card-', '');
                if (!guids.includes(id)) card.remove();
            });

            return hasPending;
        }

        function startPollingIfNeeded() {
            if (pollTimer) return;
            pollTimer = setInterval(async () => {
                const stillPending = await syncAssetsFromMarkdown();
                if (!stillPending) {
                    clearInterval(pollTimer);
                    pollTimer = null;
                    statusEl.textContent = "所有截图的后台 VLM 提取任务已处理完毕。";
                }
            }, 2500);
        }

        // 正文变化防抖扫描
        let debounceTimer = null;
        easyMDE.codemirror.on('change', () => {
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => {
                syncAssetsFromMarkdown();
            }, 600);
        });

        btnRefresh.addEventListener('click', () => {
            syncAssetsFromMarkdown().then(pending => {
                if (pending) startPollingIfNeeded();
            });
        });

        // 首次加载时同步侧边栏
        syncAssetsFromMarkdown().then(pending => {
            if (pending) startPollingIfNeeded();
        });
    })();
</script>
"""

files["doc/system-architect.md"] = """# 系统架构文档 (System Architecture)

## 1. 架构目标
本 MVP 旨在用最少的依赖与零前端构建链，跑通 **投研 Markdown 知识入库 → 剪贴板截图自动落盘并生成 GUID → 后台多模态大模型（VLM）异步提取表格 → RAG 旁路文本注入** 的完整闭环。

## 2. 技术栈
- **Web 框架**：ASP.NET Core 8 Razor Pages + Minimal APIs
- **数据存储**：EF Core 8 + SQLite（单文件 `research_mvp.db`）
- **文件存储**：本地静态目录 `wwwroot/uploads/{guid}.png`
- **前端编辑器**：EasyMDE (CDN 引入，零 npm/webpack 编译)
- **异步任务**：`System.Threading.Channels` 内存队列 + `BackgroundService` (`VlmBackgroundWorker`)
- **VLM 接入**：兼容 OpenAI Chat Completions 多模态协议的 `OpenAiCompatibleVlmClient`

## 3. 核心组件与数据流

```text
[投研人员浏览器: Pages/Documents/Edit.cshtml]
       │  (1) Ctrl+V 粘贴截图
       ▼
[POST /api/media/upload]
       │  (2) 写入 wwwroot/uploads/{guid}.png
       │  (3) SQLite 插入 MediaAssets (Status = Pending)
       │  (4) 入队 VlmExtractionQueue
       ▼
[VlmBackgroundWorker (BackgroundService)]
       │  (5) 异步出队，更新 Status = Processing
       │  (6) 调用 OpenAiCompatibleVlmClient (Base64 Image -> Markdown Table)
       │  (7) 回写 RagStructuredText 与 ImageHint，Status = Completed
       ▼
[侧边栏自动轮询 /api/media/batch] ◄── 投研人员可随时人工修正并 PUT /api/media/{guid}
       │
       ▼
[GET /api/documents/{id}/rag-payload]
       └── 正则匹配正文 /uploads/{guid}.*，将 RagStructuredText 无缝注入用于 Embedding/RAG

```

## 4. 演进路径

1. **队列持久化**：将内存 `Channel` 替换为 Hangfire / SQLite 任务表或 Redis Stream，避免进程重启丢失未完成任务。
2. **对象存储**：将 `wwwroot/uploads` 替换为 S3 / OSS / Azure Blob，并在 `MediaAsset` 中保存 CDN URL。
3. **RAG 切片引擎**：在 `rag-payload` 基础上接入向量数据库（如 Qdrant / pgvector），按 Markdown 标题层级切片。
"""

files["doc/design.md"] = """# 详细设计文档 (Design Specification)

## 1. 数据模型设计 (SQLite)

### 1.1 `PolicyDocuments`（投研文档表）

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `Id` | `INTEGER (PK)` | 自增主键 |
| `StockTicker` | `TEXT` | 股票代码，如 `AAPL` |
| `Title` | `TEXT` | 文档标题 |
| `SourceUrl` | `TEXT` | 原文链接备查 |
| `MarkdownContent` | `TEXT` | 标准 Markdown 正文（仅含 `![alt](/uploads/{guid}.png)`） |
| `UpdatedAt` | `DATETIME` | 最后更新时间 (UTC) |

### 1.2 `MediaAssets`（图床资产与 RAG 隐藏元数据表）

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `AssetGuid` | `TEXT (PK)` | GUID 主键 |
| `FilePath` | `TEXT` | 对外访问路径，如 `/uploads/{guid}.png` |
| `ImageHint` | `TEXT` | 图表摘要（供人工与检索理解） |
| `RagStructuredText` | `TEXT` | VLM 提取或人工修正的 Markdown 表格文本 |
| `ExtractionStatus` | `TEXT` | `Pending` / `Processing` / `Completed` / `Failed` |
| `LastError` | `TEXT?` | 失败原因记录 |
| `CreatedAt` | `DATETIME` | 创建时间 (UTC) |
| `UpdatedAt` | `DATETIME?` | 更新时间 (UTC) |

## 2. API 接口契约

* **`POST /api/media/upload`**：接收 `multipart/form-data` (`file`)，保存图片、写入 `MediaAssets`、入队 VLM 任务，返回 `{ guid, url, status }`。
* **`GET /api/media/{guid}`**：查询单张图片资产详情与提取状态。
* **`POST /api/media/batch`**：接收 `Guid[]`，批量返回当前文档引用的所有图片元数据，供编辑页侧边栏渲染与轮询。
* **`PUT /api/media/{guid}`**：接收 `{ imageHint, ragStructuredText }`，人工覆盖保存元数据。
* **`GET /api/documents/{id}/rag-payload`**：通过正则将正文中的图片引用替换为 `[图表数据: alt | 摘要: ImageHint]\n{RagStructuredText}`，输出给下游 RAG 向量化链路。

## 3. 前端编辑页联动设计 (`Pages/Documents/Edit.cshtml`)

1. **剪贴板拦截**：监听 EasyMDE 内部 CodeMirror 的 `paste` 事件，识别 `image/*` 类型后阻止默认粘贴，先插入占位符，上传完成后替换为真实 `/uploads/{guid}.png`。
2. **正则扫描与双向绑定**：每次粘贴或正文变更（600ms 防抖）后扫描 `/uploads/{guid}.*`，调用 `/api/media/batch` 同步右侧资产卡片。
3. **防覆盖轮询**：当存在 `Pending` 或 `Processing` 资产时，每 2.5 秒轮询一次；一旦用户修改某张卡片的 `<textarea>`，将其加入 `dirtyGuids` 集合，防止轮询覆盖用户输入，直到点击「保存元数据」。

## 4. VLM 后台任务设计

* 默认 `Vlm:Enabled = false`，开箱即用返回 Mock 表格数据以便本地联调。
* 将 `appsettings.json` 中的 `Vlm:Enabled` 设为 `true` 并填入 `Endpoint` / `ApiKey` / `Model`，即可无缝切换至 GPT-4o、Qwen-VL 或任意兼容 OpenAI 协议的多模态模型。
"""

# Write all files

for rel_path, content in files.items():
full_path = os.path.join(base_dir, rel_path)
os.makedirs(os.path.dirname(full_path), exist_ok=True)
with open(full_path, "w", encoding="utf-8") as f:
f.write(content)

# Create zip

zip_name = "ResearchMvp_AspNetCore8.zip"
with zipfile.ZipFile(zip_name, "w", zipfile.ZIP_DEFLATED) as zf:
for root, _, filenames in os.walk(base_dir):
for fname in filenames:
fpath = os.path.join(root, fname)
arcname = os.path.relpath(fpath, start=".")
zf.write(fpath, arcname)

print(f"Created {zip_name} successfully. Size: {os.path.getsize(zip_name)} bytes")

```

```text?code_stdout&code_event_index=2
Created ResearchMvp_AspNetCore8.zip successfully. Size: 18937 bytes


```

Your ZIP archive is ready


已将完整的 ASP.NET Core 8 Razor Pages + SQLite MVP 工程打包为 `ResearchMvp_AspNetCore8.zip`，包含以下核心文件：

* **前端编辑页**：`ResearchMvp/Pages/Documents/Edit.cshtml` 与 `Edit.cshtml.cs`
* 集成 EasyMDE（CDN 零构建引入）并拦截剪贴板 `paste` 事件自动上传截图至 `/api/media/upload`。
* 正则扫描正文中的 `/uploads/{guid}.*`，在右侧资产抽屉联动展示缩略图、VLM 解析状态、`ImageHint` 与 `RagStructuredText`。
* 内置 `dirtyGuids` 防覆盖轮询机制（每 2.5 秒拉取 `/api/media/batch`），避免后台结果覆盖人工编辑中的内容。


* **VLM 后台任务管道**：`ResearchMvp/Services/`
* `VlmExtractionQueue.cs`：基于 `System.Threading.Channels` 的轻量内存队列（零外部依赖）。
* `VlmBackgroundWorker.cs`：`BackgroundService` 后台消费者，更新 `Pending → Processing → Completed / Failed` 并回写 SQLite。
* `VlmClient.cs`：兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板（默认 `Vlm:Enabled=false` 走 Mock 模式，修改 `appsettings.json` 填入真实 `Endpoint` / `ApiKey` / `Model` 即可切换）。


* **数据模型与 API**：`Program.cs`、`Data/AppDbContext.cs`、`Models/PolicyDocument.cs`、`Models/MediaAsset.cs`，包含 `/api/media/upload`、`/api/media/batch`、`/api/media/{guid}` 与 `/api/documents/{id}/rag-payload`。
* **文档**：`ResearchMvp/doc/system-architect.md` 与 `ResearchMvp/doc/design.md`。

**本地启动方式**：
解压后在 `ResearchMvp` 目录执行 `dotnet run`，浏览器访问 `/Documents/Edit` 即可测试 Ctrl+V 粘贴截图与后台 VLM 联动效果。



Conversation with Gemini
需要直接动手写代码，please help me生成：

Pages/Documents/Edit.cshtml 的完整前端代码（包含 EasyMDE 初始化、剪贴板截图自动上传与侧边栏修改 RagStructuredText 的联动）接入多模态大模型（VLM）的后台任务模板（上传图片后自动在后台提取表格转为 Markdown 填入 SQLite）

then package as zip for me.

we also need system architect.md and design.md in doc folder.







用 ASP.NET Core 8 Razor Pages + SQLite 搭建这个 MVP 是非常高效且务实的选择——单工程部署、零前端编译链，半天就能跑通“Markdown 知识入库 + 截图自动生成 GUID + 旁路 RAG 文本存储”的完整闭环。 [1] (http://asp.net)

以下是可直接落地的 MVP 架构与核心实现方案：



MVP 极简技术栈选型


后端与存储：ASP.NET Core 8 Razor Pages + EF Core + SQLite（本地图片直接存在 wwwroot/uploads/{guid}.png）。
前端编辑器：在 Razor 页面直接通过 CDN 引入 EasyMDE（或 ByteMD 静态资源）。它自带工具栏、实时预览，且支持监听浏览器 paste 事件截获剪贴板图片。
Markdown 渲染（阅读页）：后端使用 Markdig（支持 UseMathematics() 渲染公式和表格），前端配合 KaTeX CDN 渲染金融/数学公式。 [1] (http://asp.net)


2. SQLite 核心表结构（仅需 2 张表）



csharp

// 1. 投研文档/Policy 缓存表

public class PolicyDocument

{

public int Id { get; set; }

public string StockTicker { get; set; } = string.Empty; // 如 "AAPL"

public string Title { get; set; } = string.Empty;

public string SourceUrl { get; set; } = string.Empty; // 原文链接备查

public string MarkdownContent { get; set; } = string.Empty; // 只存标准 Markdown 和 ![alt](/uploads/{guid}.png)

public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

}



// 2. 图床资产与 RAG 隐藏元数据表（以 GUID 为主键）

public class MediaAsset

{

[Key]

public Guid AssetGuid { get; set; }

public string FilePath { get; set; } = string.Empty; // 如 "/uploads/550e8400....png"

public string ImageHint { get; set; } = string.Empty; // 人类/检索简述

public string RagStructuredText { get; set; } = string.Empty; // 复杂表格提取的 Markdown/JSON 隐藏文本

public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

}

Use code with caution.



3. 核心业务闭环（3 个关键步骤）





第一步：粘贴截图自动上传并生成 GUID（Minimal API）



在 Program.cs 中挂载一个轻量上传接口。投研人员在编辑器里 Ctrl+V 粘贴复杂表格截图时，前端拦截并调用此接口：

csharp

app.MapPost("/api/media/upload", async (IFormFile file, AppDbContext db, IWebHostEnvironment env) =>

{

var guid = Guid.NewGuid();

var ext = Path.GetExtension(file.FileName);

if (string.IsNullOrEmpty(ext)) ext = ".png";



var uploadDir = Path.Combine(env.WebRootPath, "uploads");

Directory.CreateDirectory(uploadDir);

var fileName = $"{guid}{ext}";

var fullPath = Path.Combine(uploadDir, fileName);



using (var stream = new FileStream(fullPath, FileMode.Create))

{

await file.CopyToAsync(stream);

}



var publicUrl = $"/uploads/{fileName}";

db.MediaAssets.Add(new MediaAsset

{

AssetGuid = guid,

FilePath = publicUrl,

ImageHint = "待补充图表摘要",

RagStructuredText = "" // MVP 阶段可先手动填入，后续接 VLM 异步解析

});

await db.SaveChangesAsync();



return Results.Ok(new { guid, url = publicUrl });

});

Use code with caution.



第二步：Razor 编辑页拦截粘贴并维护 RagStructuredText



在 Pages/Documents/Edit.cshtml 中：

编辑器拦截粘贴：监听 EasyMDE 的 paste 事件，发现剪贴板有图片时，上传到 /api/media/upload，拿到 url 后自动向编辑器光标处插入 ![表格描述]({url})。
右侧/下方资产抽屉（关键 MVP 体验）：保存或扫描当前 Markdown 里的 /uploads/([0-9a-fA-F-]+)\. 正则，在页面侧边列出本文引用的所有图片缩略图，旁边直接放两个 <textarea> 让投研人员（或异步后台任务）填写/修正 ImageHint 和 RagStructuredText。


第三步：RAG 导出/切片接口（验证隐藏文本融合）



在 Program.cs 增加一个 /api/documents/{id}/rag-payload 接口，用来验证最终喂给向量库（Embedding）的文本效果：

csharp

app.MapGet("/api/documents/{id}/rag-payload", async (int id, AppDbContext db) =>

{

var doc = await db.PolicyDocuments.FindAsync(id);

if (doc is null) return Results.NotFound();



// 正则匹配正文中的图片 GUID，将旁路表里的结构化表格文本无缝注入上下文

var enrichedText = Regex.Replace(doc.MarkdownContent, @"!\[(.*?)\]\(/uploads/([0-9a-fA-F-]+)\.[a-zA-Z]+\)", match =>

{

var alt = match.Groups[1].Value;

if (Guid.TryParse(match.Groups[2].Value, out var guid))

{

var asset = db.MediaAssets.Find(guid);

if (asset != null)

{

return $"\n[图表数据: {alt} | 摘要: {asset.ImageHint}]\n{asset.RagStructuredText}\n";

}

}

return match.Value;

});



return Results.Ok(new { doc.StockTicker, doc.Title, EnrichedForRag = enrichedText });

});

Use code with caution.



4. MVP 工程目录结构建议



Show Code

Download diagram SVG

Python
import os
import zipfile

base_dir = "ResearchMvp"
os.makedirs(base_dir, exist_ok=True)

files = {}

files["ResearchMvp.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Markdig" Version="0.37.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="8.0.10" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.10">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>

</Project>
"""

files["appsettings.json"] = """{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=research_mvp.db"
  },
  "Vlm": {
    "Enabled": false,
    "Endpoint": "https://api.openai.com/v1/chat/completions",
    "ApiKey": "YOUR_API_KEY_HERE",
    "Model": "gpt-4o-mini",
    "SystemPrompt": "你是一个严谨的金融投研表格提取助手。请将图片中的所有表格、关键指标和财务数据准确转换为标准 Markdown 表格。如果图片中包含多个表格，请逐一提取并附上简短标题。同时在第一行用 [SUMMARY: 一句话摘要] 格式输出图表核心结论。不要输出多余的寒暄。"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
"""

files["Models/PolicyDocument.cs"] = """namespace ResearchMvp.Models;

/// <summary>
/// 投研文档 / Policy 缓存表
/// </summary>
public class PolicyDocument
{
    public int Id { get; set; }
    public string StockTicker { get; set; } = string.Empty; // 如 "AAPL"
    public string Title { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;   // 原文链接备查
    public string MarkdownContent { get; set; } = string.Empty; // 只存标准 Markdown 和 ![alt](/uploads/{guid}.png)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
"""

files["Models/MediaAsset.cs"] = """using System.ComponentModel.DataAnnotations;

namespace ResearchMvp.Models;

/// <summary>
/// 图床资产与 RAG 隐藏元数据表（以 GUID 为主键）
/// </summary>
public class MediaAsset
{
    [Key]
    public Guid AssetGuid { get; set; }
    public string FilePath { get; set; } = string.Empty;          // 如 "/uploads/550e8400....png"
    public string ImageHint { get; set; } = string.Empty;         // 人类/检索简述
    public string RagStructuredText { get; set; } = string.Empty; // 复杂表格提取的 Markdown/JSON 隐藏文本
    public string ExtractionStatus { get; set; } = "Pending";     // Pending | Processing | Completed | Failed
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
"""

files["Data/AppDbContext.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Models;

namespace ResearchMvp.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
}
"""

files["Services/VlmOptions.cs"] = """namespace ResearchMvp.Services;

public class VlmOptions
{
    public const string SectionName = "Vlm";

    /// <summary>
    /// 是否启用真实 VLM API 调用；为 false 时使用内置 Mock 模式方便本地 MVP 联调。
    /// </summary>
    public bool Enabled { get; set; } = false;
    public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string SystemPrompt { get; set; } =
        "你是一个严谨的金融投研表格提取助手。请将图片中的表格转换为标准 Markdown 表格。";
}
"""

files["Services/VlmExtractionQueue.cs"] = """using System.Threading.Channels;

namespace ResearchMvp.Services;

public record VlmExtractionJob(Guid AssetGuid, string FullFilePath);

public interface IVlmExtractionQueue
{
    ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default);
    ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 基于 System.Threading.Channels 的轻量内存任务队列，零外部依赖（MVP 阶段无需 Redis/RabbitMQ）。
/// </summary>
public sealed class VlmExtractionQueue : IVlmExtractionQueue
{
    private readonly Channel<VlmExtractionJob> _channel;

    public VlmExtractionQueue(int capacity = 200)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        };
        _channel = Channel.CreateBounded<VlmExtractionJob>(options);
    }

    public ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
"""

files["Services/VlmClient.cs"] = """using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ResearchMvp.Services;

public record VlmExtractionResult(string SummaryHint, string MarkdownTable);

public interface IVlmClient
{
    Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default);
}

/// <summary>
/// 兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板。
/// 可直接对接 GPT-4o / Qwen-VL-Max / Gemini OpenAI-compatible 网关等。
/// </summary>
public sealed class OpenAiCompatibleVlmClient : IVlmClient
{
    private readonly HttpClient _httpClient;
    private readonly VlmOptions _options;
    private readonly ILogger<OpenAiCompatibleVlmClient> _logger;

    public OpenAiCompatibleVlmClient(
        HttpClient httpClient,
        IOptions<VlmOptions> options,
        ILogger<OpenAiCompatibleVlmClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("VLM 未开启真实调用（Vlm:Enabled=false），返回 Mock 提取结果：{Path}", fullFilePath);
            await Task.Delay(1200, cancellationToken); // 模拟异步推理耗时
            return new VlmExtractionResult(
                SummaryHint: "Mock：财务指标同比对比表（请在 appsettings.json 配置 Vlm:Enabled=true）",
                MarkdownTable: """
| 指标 | FY24 | FY25 | YoY |
| :--- | ---: | ---: | ---: |
| 营业收入 (\$B) | 383.2 | 391.0 | +2.0% |
| 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
| 净利润 (\$B) | 97.0 | 101.2 | +4.3% |
""".Trim()
            );
        }

        if (!File.Exists(fullFilePath))
            throw new FileNotFoundException("未找到待解析的截图文件", fullFilePath);

        var imageBytes = await File.ReadAllBytesAsync(fullFilePath, cancellationToken);
        var base64 = Convert.ToBase64String(imageBytes);
        var mimeType = Path.GetExtension(fullFilePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/png"
        };

        var payload = new
        {
            model = _options.Model,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = _options.SystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "请提取该投研截图中的所有表格并转换为 Markdown，同时给出 [SUMMARY: ...] 摘要。" },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64}" } }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"VLM API 调用失败 ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var rawText = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        var summary = "VLM 自动提取图表";
        var markdown = rawText.Trim();

        // 解析首行可选的 [SUMMARY: ...]
        var lines = markdown.Split('\n');
        if (lines.Length > 0 && lines[0].Trim().StartsWith("[SUMMARY:", StringComparison.OrdinalIgnoreCase))
        {
            var first = lines[0].Trim();
            summary = first.Replace("[SUMMARY:", "", StringComparison.OrdinalIgnoreCase).TrimEnd(']').Trim();
            markdown = string.Join('\n', lines.Skip(1)).Trim();
        }

        return new VlmExtractionResult(summary, markdown);
    }
}
"""

files["Services/VlmBackgroundWorker.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;

namespace ResearchMvp.Services;

/// <summary>
/// 后台消费者服务：监听 VlmExtractionQueue，调用 VLM 提取 Markdown 表格并回写 SQLite。
/// </summary>
public sealed class VlmBackgroundWorker : BackgroundService
{
    private readonly IVlmExtractionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VlmBackgroundWorker> _logger;

    public VlmBackgroundWorker(
        IVlmExtractionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<VlmBackgroundWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("VlmBackgroundWorker 已启动，等待截图解析任务...");

        while (!stoppingToken.IsCancellationRequested)
        {
            VlmExtractionJob job;
            try
            {
                job = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await ProcessJobAsync(job, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理 VLM 解析任务失败: AssetGuid={Guid}", job.AssetGuid);
            }
        }
    }

    private async Task ProcessJobAsync(VlmExtractionJob job, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vlmClient = scope.ServiceProvider.GetRequiredService<IVlmClient>();

        var asset = await db.MediaAssets.FirstOrDefaultAsync(a => a.AssetGuid == job.AssetGuid, ct);
        if (asset is null)
        {
            _logger.LogWarning("未找到对应 MediaAsset 记录，跳过: {Guid}", job.AssetGuid);
            return;
        }

        asset.ExtractionStatus = "Processing";
        asset.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await vlmClient.ExtractTableMarkdownAsync(job.FullFilePath, ct);

            // 避免覆盖用户已经手动填写的内容：仅在为空或仍为默认占位文本时更新 ImageHint
            if (string.IsNullOrWhiteSpace(asset.ImageHint) || asset.ImageHint == "待补充图表摘要")
            {
                asset.ImageHint = result.SummaryHint;
            }

            asset.RagStructuredText = result.MarkdownTable;
            asset.ExtractionStatus = "Completed";
            asset.LastError = null;
            asset.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            _logger.LogInformation("VLM 解析完成并写入 SQLite: AssetGuid={Guid}", job.AssetGuid);
        }
        catch (Exception ex)
        {
            asset.ExtractionStatus = "Failed";
            asset.LastError = ex.Message;
            asset.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
"""

files["Program.cs"] = """using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;
using ResearchMvp.Models;
using ResearchMvp.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Razor Pages & EF Core SQLite
builder.Services.AddRazorPages();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=research_mvp.db"));

// 2. VLM 后台任务队列与 Worker 注册
builder.Services.Configure<VlmOptions>(builder.Configuration.GetSection(VlmOptions.SectionName));
builder.Services.AddSingleton<IVlmExtractionQueue, VlmExtractionQueue>();
builder.Services.AddHttpClient<IVlmClient, OpenAiCompatibleVlmClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddHostedService<VlmBackgroundWorker>();

var app = builder.Build();

// 自动建表（MVP 阶段省去手动迁移命令）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();

// ==================== Minimal APIs ====================

// A. 上传剪贴板截图，生成 GUID 并触发 VLM 后台解析
app.MapPost("/api/media/upload", async (
    IFormFile file,
    AppDbContext db,
    IWebHostEnvironment env,
    IVlmExtractionQueue queue,
    CancellationToken ct) =>
{
    if (file == null || file.Length == 0)
        return Results.BadRequest(new { error = "未接收到有效图片文件" });

    var guid = Guid.NewGuid();
    var ext = Path.GetExtension(file.FileName);
    if (string.IsNullOrEmpty(ext)) ext = ".png";

    var uploadDir = Path.Combine(env.WebRootPath, "uploads");
    Directory.CreateDirectory(uploadDir);
    var fileName = $"{guid}{ext}";
    var fullPath = Path.Combine(uploadDir, fileName);

    await using (var stream = new FileStream(fullPath, FileMode.Create))
    {
        await file.CopyToAsync(stream, ct);
    }

    var publicUrl = $"/uploads/{fileName}";
    var asset = new MediaAsset
    {
        AssetGuid = guid,
        FilePath = publicUrl,
        ImageHint = "待补充图表摘要",
        RagStructuredText = "",
        ExtractionStatus = "Pending",
        CreatedAt = DateTime.UtcNow
    };

    db.MediaAssets.Add(asset);
    await db.SaveChangesAsync(ct);

    // 推入后台队列异步调用 VLM
    await queue.EnqueueAsync(new VlmExtractionJob(guid, fullPath), ct);

    return Results.Ok(new
    {
        guid,
        url = publicUrl,
        status = asset.ExtractionStatus
    });
});

// B. 查询单个或批量 MediaAsset 元数据（供编辑页侧边栏轮询 VLM 状态）
app.MapGet("/api/media/{guid:guid}", async (Guid guid, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    return asset is null ? Results.NotFound() : Results.Ok(asset);
});

app.MapPost("/api/media/batch", async (Guid[] guids, AppDbContext db) =>
{
    if (guids == null || guids.Length == 0)
        return Results.Ok(Array.Empty<MediaAsset>());

    var assets = await db.MediaAssets
        .Where(a => guids.Contains(a.AssetGuid))
        .ToListAsync();

    return Results.Ok(assets);
});

// C. 人工修正/保存 ImageHint 与 RagStructuredText
app.MapPut("/api/media/{guid:guid}", async (Guid guid, UpdateMediaAssetDto dto, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    if (asset is null) return Results.NotFound();

    asset.ImageHint = dto.ImageHint ?? string.Empty;
    asset.RagStructuredText = dto.RagStructuredText ?? string.Empty;
    asset.UpdatedAt = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(asset);
});

// D. RAG 导出/切片验证接口（将正文图片链接替换为旁路结构化 Markdown）
app.MapGet("/api/documents/{id:int}/rag-payload", async (int id, AppDbContext db) =>
{
    var doc = await db.PolicyDocuments.FindAsync(id);
    if (doc is null) return Results.NotFound();

    var enrichedText = Regex.Replace(
        doc.MarkdownContent,
        @"!\[(.*?)\]\(/uploads/([0-9a-fA-F-]+)\.[a-zA-Z]+\)",
        match =>
        {
            var alt = match.Groups[1].Value;
            if (Guid.TryParse(match.Groups[2].Value, out var guid))
            {
                var asset = db.MediaAssets.Find(guid);
                if (asset != null)
                {
                    return $"\n[图表数据: {alt} | 摘要: {asset.ImageHint}]\n{asset.RagStructuredText}\n";
                }
            }
            return match.Value;
        });

    return Results.Ok(new { doc.StockTicker, doc.Title, EnrichedForRag = enrichedText });
});

app.Run();

public record UpdateMediaAssetDto(string? ImageHint, string? RagStructuredText);
"""

files["Pages/Documents/Edit.cshtml.cs"] = """using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ResearchMvp.Data;
using ResearchMvp.Models;

namespace ResearchMvp.Pages.Documents;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;

    public EditModel(AppDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public PolicyDocument Document { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var existing = await _db.PolicyDocuments.FindAsync(id.Value);
            if (existing is null) return NotFound();
            Document = existing;
        }
        else
        {
            Document = new PolicyDocument
            {
                StockTicker = "AAPL",
                Title = "新投研文档",
                MarkdownContent = "# 投研笔记\n\n在此处直接 Ctrl+V 粘贴表格截图，系统会自动上传并调用后台 VLM 提取 Markdown 表格。\n"
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        Document.UpdatedAt = DateTime.UtcNow;

        if (Document.Id == 0)
        {
            _db.PolicyDocuments.Add(Document);
        }
        else
        {
            var existing = await _db.PolicyDocuments.FindAsync(Document.Id);
            if (existing is null) return NotFound();

            existing.StockTicker = Document.StockTicker;
            existing.Title = Document.Title;
            existing.SourceUrl = Document.SourceUrl;
            existing.MarkdownContent = Document.MarkdownContent;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        StatusMessage = "文档已保存至 SQLite。";
        return RedirectToPage(new { id = Document.Id });
    }
}
"""

files["Pages/Documents/Edit.cshtml"] = """@page "{id:int?}"
@model ResearchMvp.Pages.Documents.EditModel
@{
    ViewData["Title"] = Model.Document.Id == 0 ? "新建投研文档" : $"编辑: {Model.Document.Title}";
}

<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.css">
<style>
    .editor-shell {
        display: grid;
        grid-template-columns: 1fr 380px;
        gap: 1.25rem;
        align-items: start;
    }
    @@media (max-width: 1024px) {
        .editor-shell {
            grid-template-columns: 1fr;
        }
    }
    .asset-sidebar {
        background: #f8fafc;
        border: 1px solid #e2e8f0;
        border-radius: 10px;
        padding: 1rem;
        position: sticky;
        top: 1rem;
        max-height: calc(100vh - 2rem);
        overflow-y: auto;
    }
    .asset-card {
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        padding: 0.75rem;
        margin-bottom: 0.85rem;
        transition: border-color 0.2s;
    }
    .asset-card:hover {
        border-color: #3b82f6;
    }
    .asset-thumb {
        width: 100%;
        max-height: 150px;
        object-fit: contain;
        background: #f1f5f9;
        border-radius: 6px;
        margin-bottom: 0.5rem;
        cursor: zoom-in;
    }
    .badge-status {
        font-size: 0.75rem;
        padding: 0.15rem 0.45rem;
        border-radius: 999px;
        font-weight: 600;
    }
    .badge-pending { background: #fef3c7; color: #92400e; }
    .badge-processing { background: #dbeafe; color: #1e40af; }
    .badge-completed { background: #dcfce7; color: #166534; }
    .badge-failed { background: #fee2e2; color: #991b1b; }
    .EasyMDEContainer .CodeMirror {
        min-height: 520px;
    }
</style>

<div class="container-fluid py-3">
    <div class="d-flex justify-content-between align-items-center mb-3">
        <h4 class="mb-0">@ViewData["Title"]</h4>
        <div class="d-flex gap-2">
            @if (Model.Document.Id > 0)
            {
                <a class="btn btn-outline-secondary btn-sm" href="/api/documents/@Model.Document.Id/rag-payload" target="_blank">
                    预览 RAG Payload
                </a>
            }
            <button type="button" class="btn btn-outline-primary btn-sm" id="btnRefreshAssets">
                刷新侧边栏图表
            </button>
        </div>
    </div>

    @if (!string.IsNullOrEmpty(Model.StatusMessage))
    {
        <div class="alert alert-success py-2">@Model.StatusMessage</div>
    }

    <form method="post" id="docForm">
        <input type="hidden" asp-for="Document.Id" />

        <div class="row g-2 mb-3">
            <div class="col-md-2">
                <label class="form-label small text-muted mb-1">股票代码 (Ticker)</label>
                <input asp-for="Document.StockTicker" class="form-control form-control-sm" placeholder="AAPL" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">文档标题</label>
                <input asp-for="Document.Title" class="form-control form-control-sm" placeholder="Q4 财报电话会纪要" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">原文链接 (Source URL)</label>
                <input asp-for="Document.SourceUrl" class="form-control form-control-sm" placeholder="https://..." />
            </div>
        </div>

        <div class="editor-shell">
            <!-- 左侧：EasyMDE 编辑器 -->
            <div>
                <textarea id="markdownEditor" asp-for="Document.MarkdownContent"></textarea>
                <div class="mt-2 d-flex justify-content-between align-items-center">
                    <span class="small text-muted" id="uploadStatus">提示：直接在编辑器中 Ctrl+V 粘贴截图，自动上传并触发后台 VLM 提取表格。</span>
                    <button type="submit" class="btn btn-primary px-4">保存文档</button>
                </div>
            </div>

            <!-- 右侧：资产抽屉（联动 RagStructuredText） -->
            <aside class="asset-sidebar">
                <div class="d-flex justify-content-between align-items-center mb-2">
                    <h6 class="mb-0">本文引用图表资产 (<span id="assetCount">0</span>)</h6>
                </div>
                <p class="small text-muted mb-3">
                    自动扫描正文中的 <code>/uploads/{guid}.*</code>，后台 VLM 解析完成后自动填充 Markdown 表格，可在此人工修正并保存。
                </p>
                <div id="assetList">
                    <div class="text-muted small">正文中尚未检测到上传截图。</div>
                </div>
            </aside>
        </div>
    </form>
</div>

<script src="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.js"></script>
<script>
    (function () {
        const statusEl = document.getElementById('uploadStatus');
        const assetListEl = document.getElementById('assetList');
        const assetCountEl = document.getElementById('assetCount');
        const btnRefresh = document.getElementById('btnRefreshAssets');

        // 1. 初始化 EasyMDE
        const easyMDE = new EasyMDE({
            element: document.getElementById('markdownEditor'),
            spellChecker: false,
            autosave: { enabled: false },
            placeholder: "输入 Markdown 内容，或直接 Ctrl+V 粘贴剪贴板截图...",
            toolbar: [
                "bold", "italic", "heading", "|",
                "quote", "unordered-list", "ordered-list", "table", "|",
                "link", "image", "code", "|",
                "preview", "side-by-side", "fullscreen"
            ]
        });

        // 2. 拦截剪贴板粘贴事件：上传截图 -> 插入 Markdown -> 触发侧边栏联动
        easyMDE.codemirror.on('paste', async (cm, event) => {
            const items = (event.clipboardData || window.clipboardData)?.items;
            if (!items) return;

            for (const item of items) {
                if (item.type.indexOf('image') === 0) {
                    event.preventDefault();
                    const blob = item.getAsFile();
                    if (!blob) continue;

                    const placeholder = `![正在上传截图...](uploading-${Date.now()})`;
                    const cursor = cm.getCursor();
                    cm.replaceRange(placeholder, cursor);
                    statusEl.textContent = "正在上传截图至 /api/media/upload ...";

                    try {
                        const formData = new FormData();
                        formData.append('file', blob, `paste-${Date.now()}.png`);

                        const resp = await fetch('/api/media/upload', {
                            method: 'POST',
                            body: formData
                        });

                        if (!resp.ok) throw new Error(`上传失败: HTTP ${resp.status}`);
                        const data = await resp.json();

                        // 将占位符替换为正式图床 URL
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![图表待补充](${data.url})`));
                        statusEl.textContent = `上传成功 (${data.guid})，已提交后台 VLM 提取任务...`;

                        // 立即扫描并启动轮询
                        await syncAssetsFromMarkdown();
                        startPollingIfNeeded();
                    } catch (err) {
                        console.error(err);
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![上传失败]()`));
                        statusEl.textContent = `上传失败：${err.message}`;
                    }
                    break;
                }
            }
        });

        // 3. 正则扫描正文中的所有 /uploads/{guid}.*
        function extractGuidsFromMarkdown(markdown) {
            const regex = /\/uploads\/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.[a-zA-Z0-9]+/g;
            const set = new Set();
            let match;
            while ((match = regex.exec(markdown)) !== null) {
                set.add(match[1].toLowerCase());
            }
            return Array.from(set);
        }

        function getBadgeClass(status) {
            switch ((status || '').toLowerCase()) {
                case 'completed': return 'badge-completed';
                case 'processing': return 'badge-processing';
                case 'failed': return 'badge-failed';
                default: return 'badge-pending';
            }
        }

        // 记录正在编辑中的 textarea，避免轮询刷新覆盖用户输入
        const dirtyGuids = new Set();
        let pollTimer = null;

        async function syncAssetsFromMarkdown() {
            const guids = extractGuidsFromMarkdown(easyMDE.value());
            assetCountEl.textContent = guids.length;

            if (guids.length === 0) {
                assetListEl.innerHTML = '<div class="text-muted small">正文中尚未检测到上传截图。</div>';
                return false;
            }

            const resp = await fetch('/api/media/batch', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(guids)
            });
            if (!resp.ok) return false;

            const assets = await resp.json();
            const hasPending = assets.some(a => a.extractionStatus === 'Pending' || a.extractionStatus === 'Processing');

            assets.forEach(asset => {
                const guid = asset.assetGuid.toLowerCase();
                let card = document.getElementById(`asset-card-${guid}`);
                if (!card) {
                    card = document.createElement('div');
                    card.className = 'asset-card';
                    card.id = `asset-card-${guid}`;
                    card.innerHTML = `
                        <div class="d-flex justify-content-between align-items-center mb-1">
                            <span class="small text-muted text-truncate" title="${guid}">${guid.slice(0, 8)}...</span>
                            <span class="badge-status ${getBadgeClass(asset.extractionStatus)}" id="badge-${guid}">${asset.extractionStatus}</span>
                        </div>
                        <a href="${asset.filePath}" target="_blank">
                            <img src="${asset.filePath}" class="asset-thumb" alt="thumb" />
                        </a>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">摘要 (ImageHint)</label>
                            <textarea class="form-control form-control-sm" rows="2" id="hint-${guid}"></textarea>
                        </div>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">结构化表格 (RagStructuredText)</label>
                            <textarea class="form-control form-control-sm font-monospace" rows="5" id="rag-${guid}" placeholder="等待 VLM 自动提取，或手动输入 Markdown 表格..."></textarea>
                        </div>
                        <div class="d-flex justify-content-between align-items-center">
                            <span class="small text-danger" id="err-${guid}"></span>
                            <button type="button" class="btn btn-sm btn-success" data-save-guid="${guid}">保存元数据</button>
                        </div>
                    `;
                    assetListEl.innerHTML === '<div class="text-muted small">正文中尚未检测到上传截图。</div>' && (assetListEl.innerHTML = '');
                    assetListEl.appendChild(card);

                    const hintInput = card.querySelector(`#hint-${guid}`);
                    const ragInput = card.querySelector(`#rag-${guid}`);
                    const saveBtn = card.querySelector(`[data-save-guid="${guid}"]`);

                    hintInput.addEventListener('input', () => dirtyGuids.add(guid));
                    ragInput.addEventListener('input', () => dirtyGuids.add(guid));

                    saveBtn.addEventListener('click', async () => {
                        saveBtn.disabled = true;
                        saveBtn.textContent = '保存中...';
                        try {
                            const putResp = await fetch(`/api/media/${guid}`, {
                                method: 'PUT',
                                headers: { 'Content-Type': 'application/json' },
                                body: JSON.stringify({
                                    imageHint: hintInput.value,
                                    ragStructuredText: ragInput.value
                                })
                            });
                            if (!putResp.ok) throw new Error(`HTTP ${putResp.status}`);
                            dirtyGuids.delete(guid);
                            saveBtn.textContent = '已保存';
                            setTimeout(() => { saveBtn.textContent = '保存元数据'; saveBtn.disabled = false; }, 1200);
                        } catch (e) {
                            alert(`保存失败: ${e.message}`);
                            saveBtn.textContent = '保存元数据';
                            saveBtn.disabled = false;
                        }
                    });
                }

                // 更新状态徽章
                const badge = document.getElementById(`badge-${guid}`);
                if (badge) {
                    badge.className = `badge-status ${getBadgeClass(asset.extractionStatus)}`;
                    badge.textContent = asset.extractionStatus;
                }

                const errEl = document.getElementById(`err-${guid}`);
                if (errEl) {
                    errEl.textContent = asset.lastError ? `错误: ${asset.lastError}` : '';
                }

                // 仅在用户未手动修改该卡片时刷新 textarea
                if (!dirtyGuids.has(guid)) {
                    const hintEl = document.getElementById(`hint-${guid}`);
                    const ragEl = document.getElementById(`rag-${guid}`);
                    if (hintEl && hintEl.value !== (asset.imageHint || '')) hintEl.value = asset.imageHint || '';
                    if (ragEl && ragEl.value !== (asset.ragStructuredText || '')) ragEl.value = asset.ragStructuredText || '';
                }
            });

            // 移除正文中已删除的图片卡片
            Array.from(assetListEl.querySelectorAll('.asset-card')).forEach(card => {
                const id = card.id.replace('asset-card-', '');
                if (!guids.includes(id)) card.remove();
            });

            return hasPending;
        }

        function startPollingIfNeeded() {
            if (pollTimer) return;
            pollTimer = setInterval(async () => {
                const stillPending = await syncAssetsFromMarkdown();
                if (!stillPending) {
                    clearInterval(pollTimer);
                    pollTimer = null;
                    statusEl.textContent = "所有截图的后台 VLM 提取任务已处理完毕。";
                }
            }, 2500);
        }

        // 正文变化防抖扫描
        let debounceTimer = null;
        easyMDE.codemirror.on('change', () => {
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => {
                syncAssetsFromMarkdown();
            }, 600);
        });

        btnRefresh.addEventListener('click', () => {
            syncAssetsFromMarkdown().then(pending => {
                if (pending) startPollingIfNeeded();
            });
        });

        // 首次加载时同步侧边栏
        syncAssetsFromMarkdown().then(pending => {
            if (pending) startPollingIfNeeded();
        });
    })();
</script>
"""

files["doc/system-architect.md"] = """# 系统架构文档 (System Architecture)

## 1. 架构目标
本 MVP 旨在用最少的依赖与零前端构建链，跑通 **投研 Markdown 知识入库 → 剪贴板截图自动落盘并生成 GUID → 后台多模态大模型（VLM）异步提取表格 → RAG 旁路文本注入** 的完整闭环。

## 2. 技术栈
- **Web 框架**：ASP.NET Core 8 Razor Pages + Minimal APIs
- **数据存储**：EF Core 8 + SQLite（单文件 `research_mvp.db`）
- **文件存储**：本地静态目录 `wwwroot/uploads/{guid}.png`
- **前端编辑器**：EasyMDE (CDN 引入，零 npm/webpack 编译)
- **异步任务**：`System.Threading.Channels` 内存队列 + `BackgroundService` (`VlmBackgroundWorker`)
- **VLM 接入**：兼容 OpenAI Chat Completions 多模态协议的 `OpenAiCompatibleVlmClient`

## 3. 核心组件与数据流

```text
[投研人员浏览器: Pages/Documents/Edit.cshtml]
       │  (1) Ctrl+V 粘贴截图
       ▼
[POST /api/media/upload]
       │  (2) 写入 wwwroot/uploads/{guid}.png
       │  (3) SQLite 插入 MediaAssets (Status = Pending)
       │  (4) 入队 VlmExtractionQueue
       ▼
[VlmBackgroundWorker (BackgroundService)]
       │  (5) 异步出队，更新 Status = Processing
       │  (6) 调用 OpenAiCompatibleVlmClient (Base64 Image -> Markdown Table)
       │  (7) 回写 RagStructuredText 与 ImageHint，Status = Completed
       ▼
[侧边栏自动轮询 /api/media/batch] ◄── 投研人员可随时人工修正并 PUT /api/media/{guid}
       │
       ▼
[GET /api/documents/{id}/rag-payload]
       └── 正则匹配正文 /uploads/{guid}.*，将 RagStructuredText 无缝注入用于 Embedding/RAG
4. 演进路径
队列持久化：将内存 Channel 替换为 Hangfire / SQLite 任务表或 Redis Stream，避免进程重启丢失未完成任务。

对象存储：将 wwwroot/uploads 替换为 S3 / OSS / Azure Blob，并在 MediaAsset 中保存 CDN URL。

RAG 切片引擎：在 rag-payload 基础上接入向量数据库（如 Qdrant / pgvector），按 Markdown 标题层级切片。
"""

files["doc/design.md"] = """# 详细设计文档 (Design Specification)

1. 数据模型设计 (SQLite)
1.1 PolicyDocuments（投研文档表）
字段	类型	说明
Id	INTEGER (PK)	自增主键
StockTicker	TEXT	股票代码，如 AAPL
Title	TEXT	文档标题
SourceUrl	TEXT	原文链接备查
MarkdownContent	TEXT	标准 Markdown 正文（仅含 ![alt](/uploads/{guid}.png)）
UpdatedAt	DATETIME	最后更新时间 (UTC)
1.2 MediaAssets（图床资产与 RAG 隐藏元数据表）
字段	类型	说明
AssetGuid	TEXT (PK)	GUID 主键
FilePath	TEXT	对外访问路径，如 /uploads/{guid}.png
ImageHint	TEXT	图表摘要（供人工与检索理解）
RagStructuredText	TEXT	VLM 提取或人工修正的 Markdown 表格文本
ExtractionStatus	TEXT	Pending / Processing / Completed / Failed
LastError	TEXT?	失败原因记录
CreatedAt	DATETIME	创建时间 (UTC)
UpdatedAt	DATETIME?	更新时间 (UTC)
2. API 接口契约
POST /api/media/upload：接收 multipart/form-data (file)，保存图片、写入 MediaAssets、入队 VLM 任务，返回 { guid, url, status }。

GET /api/media/{guid}：查询单张图片资产详情与提取状态。

POST /api/media/batch：接收 Guid[]，批量返回当前文档引用的所有图片元数据，供编辑页侧边栏渲染与轮询。

PUT /api/media/{guid}：接收 { imageHint, ragStructuredText }，人工覆盖保存元数据。

GET /api/documents/{id}/rag-payload：通过正则将正文中的图片引用替换为 [图表数据: alt | 摘要: ImageHint]\n{RagStructuredText}，输出给下游 RAG 向量化链路。

3. 前端编辑页联动设计 (Pages/Documents/Edit.cshtml)
剪贴板拦截：监听 EasyMDE 内部 CodeMirror 的 paste 事件，识别 image/* 类型后阻止默认粘贴，先插入占位符，上传完成后替换为真实 /uploads/{guid}.png。

正则扫描与双向绑定：每次粘贴或正文变更（600ms 防抖）后扫描 /uploads/{guid}.*，调用 /api/media/batch 同步右侧资产卡片。

防覆盖轮询：当存在 Pending 或 Processing 资产时，每 2.5 秒轮询一次；一旦用户修改某张卡片的 <textarea>，将其加入 dirtyGuids 集合，防止轮询覆盖用户输入，直到点击「保存元数据」。

4. VLM 后台任务设计
默认 Vlm:Enabled = false，开箱即用返回 Mock 表格数据以便本地联调。

将 appsettings.json 中的 Vlm:Enabled 设为 true 并填入 Endpoint / ApiKey / Model，即可无缝切换至 GPT-4o、Qwen-VL 或任意兼容 OpenAI 协议的多模态模型。
"""

Write all files
for rel_path, content in files.items():
full_path = os.path.join(base_dir, rel_path)
os.makedirs(os.path.dirname(full_path), exist_ok=True)
with open(full_path, "w", encoding="utf-8") as f:
f.write(content)

Create zip
zip_name = "ResearchMvp_AspNetCore8.zip"
with zipfile.ZipFile(zip_name, "w", zipfile.ZIP_DEFLATED) as zf:
for root, _, filenames in os.walk(base_dir):
for fname in filenames:
fpath = os.path.join(root, fname)
arcname = os.path.relpath(fpath, start=".")
zf.write(fpath, arcname)

print(f"Created {zip_name} successfully. Size: {os.path.getsize(zip_name)} bytes")


```text?code_stdout&code_event_index=1
Traceback (most recent call last):
  File "<xbox-string>", line 203
    | 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
                                   ^
SyntaxError: invalid decimal literal

Python
import os
import zipfile

base_dir = "ResearchMvp"
os.makedirs(base_dir, exist_ok=True)

files = {}

files["ResearchMvp.csproj"] = """<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Markdig" Version="0.37.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="8.0.10" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.10">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>

</Project>
"""

files["appsettings.json"] = """{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=research_mvp.db"
  },
  "Vlm": {
    "Enabled": false,
    "Endpoint": "https://api.openai.com/v1/chat/completions",
    "ApiKey": "YOUR_API_KEY_HERE",
    "Model": "gpt-4o-mini",
    "SystemPrompt": "你是一个严谨的金融投研表格提取助手。请将图片中的所有表格、关键指标和财务数据准确转换为标准 Markdown 表格。如果图片中包含多个表格，请逐一提取并附上简短标题。同时在第一行用 [SUMMARY: 一句话摘要] 格式输出图表核心结论。不要输出多余的寒暄。"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
"""

files["Models/PolicyDocument.cs"] = """namespace ResearchMvp.Models;

/// <summary>
/// 投研文档 / Policy 缓存表
/// </summary>
public class PolicyDocument
{
    public int Id { get; set; }
    public string StockTicker { get; set; } = string.Empty; // 如 "AAPL"
    public string Title { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;   // 原文链接备查
    public string MarkdownContent { get; set; } = string.Empty; // 只存标准 Markdown 和 ![alt](/uploads/{guid}.png)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
"""

files["Models/MediaAsset.cs"] = """using System.ComponentModel.DataAnnotations;

namespace ResearchMvp.Models;

/// <summary>
/// 图床资产与 RAG 隐藏元数据表（以 GUID 为主键）
/// </summary>
public class MediaAsset
{
    [Key]
    public Guid AssetGuid { get; set; }
    public string FilePath { get; set; } = string.Empty;          // 如 "/uploads/550e8400....png"
    public string ImageHint { get; set; } = string.Empty;         // 人类/检索简述
    public string RagStructuredText { get; set; } = string.Empty; // 复杂表格提取的 Markdown/JSON 隐藏文本
    public string ExtractionStatus { get; set; } = "Pending";     // Pending | Processing | Completed | Failed
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
"""

files["Data/AppDbContext.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Models;

namespace ResearchMvp.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
}
"""

files["Services/VlmOptions.cs"] = """namespace ResearchMvp.Services;

public class VlmOptions
{
    public const string SectionName = "Vlm";

    /// <summary>
    /// 是否启用真实 VLM API 调用；为 false 时使用内置 Mock 模式方便本地 MVP 联调。
    /// </summary>
    public bool Enabled { get; set; } = false;
    public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string SystemPrompt { get; set; } =
        "你是一个严谨的金融投研表格提取助手。请将图片中的表格转换为标准 Markdown 表格。";
}
"""

files["Services/VlmExtractionQueue.cs"] = """using System.Threading.Channels;

namespace ResearchMvp.Services;

public record VlmExtractionJob(Guid AssetGuid, string FullFilePath);

public interface IVlmExtractionQueue
{
    ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default);
    ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 基于 System.Threading.Channels 的轻量内存任务队列，零外部依赖（MVP 阶段无需 Redis/RabbitMQ）。
/// </summary>
public sealed class VlmExtractionQueue : IVlmExtractionQueue
{
    private readonly Channel<VlmExtractionJob> _channel;

    public VlmExtractionQueue(int capacity = 200)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        };
        _channel = Channel.CreateBounded<VlmExtractionJob>(options);
    }

    public ValueTask EnqueueAsync(VlmExtractionJob job, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<VlmExtractionJob> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
"""

files["Services/VlmClient.cs"] = '''using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ResearchMvp.Services;

public record VlmExtractionResult(string SummaryHint, string MarkdownTable);

public interface IVlmClient
{
    Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default);
}

/// <summary>
/// 兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板。
/// 可直接对接 GPT-4o / Qwen-VL-Max / Gemini OpenAI-compatible 网关等。
/// </summary>
public sealed class OpenAiCompatibleVlmClient : IVlmClient
{
    private readonly HttpClient _httpClient;
    private readonly VlmOptions _options;
    private readonly ILogger<OpenAiCompatibleVlmClient> _logger;

    public OpenAiCompatibleVlmClient(
        HttpClient httpClient,
        IOptions<VlmOptions> options,
        ILogger<OpenAiCompatibleVlmClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<VlmExtractionResult> ExtractTableMarkdownAsync(string fullFilePath, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("VLM 未开启真实调用（Vlm:Enabled=false），返回 Mock 提取结果：{Path}", fullFilePath);
            await Task.Delay(1200, cancellationToken); // 模拟异步推理耗时
            return new VlmExtractionResult(
                SummaryHint: "Mock：财务指标同比对比表（请在 appsettings.json 配置 Vlm:Enabled=true）",
                MarkdownTable: """
| 指标 | FY24 | FY25 | YoY |
| :--- | ---: | ---: | ---: |
| 营业收入 (\$B) | 383.2 | 391.0 | +2.0% |
| 毛利率 (%) | 44.1% | 46.2% | +2.1pct |
| 净利润 (\$B) | 97.0 | 101.2 | +4.3% |
""".Trim()
            );
        }

        if (!File.Exists(fullFilePath))
            throw new FileNotFoundException("未找到待解析的截图文件", fullFilePath);

        var imageBytes = await File.ReadAllBytesAsync(fullFilePath, cancellationToken);
        var base64 = Convert.ToBase64String(imageBytes);
        var mimeType = Path.GetExtension(fullFilePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/png"
        };

        var payload = new
        {
            model = _options.Model,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = _options.SystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "请提取该投研截图中的所有表格并转换为 Markdown，同时给出 [SUMMARY: ...] 摘要。" },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64}" } }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _httpClient.SendAsync(req, cancellationToken);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"VLM API 调用失败 ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var rawText = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        var summary = "VLM 自动提取图表";
        var markdown = rawText.Trim();

        // 解析首行可选的 [SUMMARY: ...]
        var lines = markdown.Split('\n');
        if (lines.Length > 0 && lines[0].Trim().StartsWith("[SUMMARY:", StringComparison.OrdinalIgnoreCase))
        {
            var first = lines[0].Trim();
            summary = first.Replace("[SUMMARY:", "", StringComparison.OrdinalIgnoreCase).TrimEnd(']').Trim();
            markdown = string.Join('\n', lines.Skip(1)).Trim();
        }

        return new VlmExtractionResult(summary, markdown);
    }
}
'''

files["Services/VlmBackgroundWorker.cs"] = """using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;

namespace ResearchMvp.Services;

/// <summary>
/// 后台消费者服务：监听 VlmExtractionQueue，调用 VLM 提取 Markdown 表格并回写 SQLite。
/// </summary>
public sealed class VlmBackgroundWorker : BackgroundService
{
    private readonly IVlmExtractionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VlmBackgroundWorker> _logger;

    public VlmBackgroundWorker(
        IVlmExtractionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<VlmBackgroundWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("VlmBackgroundWorker 已启动，等待截图解析任务...");

        while (!stoppingToken.IsCancellationRequested)
        {
            VlmExtractionJob job;
            try
            {
                job = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await ProcessJobAsync(job, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理 VLM 解析任务失败: AssetGuid={Guid}", job.AssetGuid);
            }
        }
    }

    private async Task ProcessJobAsync(VlmExtractionJob job, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vlmClient = scope.ServiceProvider.GetRequiredService<IVlmClient>();

        var asset = await db.MediaAssets.FirstOrDefaultAsync(a => a.AssetGuid == job.AssetGuid, ct);
        if (asset is null)
        {
            _logger.LogWarning("未找到对应 MediaAsset 记录，跳过: {Guid}", job.AssetGuid);
            return;
        }

        asset.ExtractionStatus = "Processing";
        asset.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await vlmClient.ExtractTableMarkdownAsync(job.FullFilePath, ct);

            // 避免覆盖用户已经手动填写的内容：仅在为空或仍为默认占位文本时更新 ImageHint
            if (string.IsNullOrWhiteSpace(asset.ImageHint) || asset.ImageHint == "待补充图表摘要")
            {
                asset.ImageHint = result.SummaryHint;
            }

            asset.RagStructuredText = result.MarkdownTable;
            asset.ExtractionStatus = "Completed";
            asset.LastError = null;
            asset.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            _logger.LogInformation("VLM 解析完成并写入 SQLite: AssetGuid={Guid}", job.AssetGuid);
        }
        catch (Exception ex)
        {
            asset.ExtractionStatus = "Failed";
            asset.LastError = ex.Message;
            asset.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            throw;
        }
    }
}
"""

files["Program.cs"] = """using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResearchMvp.Data;
using ResearchMvp.Models;
using ResearchMvp.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Razor Pages & EF Core SQLite
builder.Services.AddRazorPages();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=research_mvp.db"));

// 2. VLM 后台任务队列与 Worker 注册
builder.Services.Configure<VlmOptions>(builder.Configuration.GetSection(VlmOptions.SectionName));
builder.Services.AddSingleton<IVlmExtractionQueue, VlmExtractionQueue>();
builder.Services.AddHttpClient<IVlmClient, OpenAiCompatibleVlmClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddHostedService<VlmBackgroundWorker>();

var app = builder.Build();

// 自动建表（MVP 阶段省去手动迁移命令）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();

// ==================== Minimal APIs ====================

// A. 上传剪贴板截图，生成 GUID 并触发 VLM 后台解析
app.MapPost("/api/media/upload", async (
    IFormFile file,
    AppDbContext db,
    IWebHostEnvironment env,
    IVlmExtractionQueue queue,
    CancellationToken ct) =>
{
    if (file == null || file.Length == 0)
        return Results.BadRequest(new { error = "未接收到有效图片文件" });

    var guid = Guid.NewGuid();
    var ext = Path.GetExtension(file.FileName);
    if (string.IsNullOrEmpty(ext)) ext = ".png";

    var uploadDir = Path.Combine(env.WebRootPath, "uploads");
    Directory.CreateDirectory(uploadDir);
    var fileName = $"{guid}{ext}";
    var fullPath = Path.Combine(uploadDir, fileName);

    await using (var stream = new FileStream(fullPath, FileMode.Create))
    {
        await file.CopyToAsync(stream, ct);
    }

    var publicUrl = $"/uploads/{fileName}";
    var asset = new MediaAsset
    {
        AssetGuid = guid,
        FilePath = publicUrl,
        ImageHint = "待补充图表摘要",
        RagStructuredText = "",
        ExtractionStatus = "Pending",
        CreatedAt = DateTime.UtcNow
    };

    db.MediaAssets.Add(asset);
    await db.SaveChangesAsync(ct);

    // 推入后台队列异步调用 VLM
    await queue.EnqueueAsync(new VlmExtractionJob(guid, fullPath), ct);

    return Results.Ok(new
    {
        guid,
        url = publicUrl,
        status = asset.ExtractionStatus
    });
});

// B. 查询单个或批量 MediaAsset 元数据（供编辑页侧边栏轮询 VLM 状态）
app.MapGet("/api/media/{guid:guid}", async (Guid guid, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    return asset is null ? Results.NotFound() : Results.Ok(asset);
});

app.MapPost("/api/media/batch", async (Guid[] guids, AppDbContext db) =>
{
    if (guids == null || guids.Length == 0)
        return Results.Ok(Array.Empty<MediaAsset>());

    var assets = await db.MediaAssets
        .Where(a => guids.Contains(a.AssetGuid))
        .ToListAsync();

    return Results.Ok(assets);
});

// C. 人工修正/保存 ImageHint 与 RagStructuredText
app.MapPut("/api/media/{guid:guid}", async (Guid guid, UpdateMediaAssetDto dto, AppDbContext db) =>
{
    var asset = await db.MediaAssets.FindAsync(guid);
    if (asset is null) return Results.NotFound();

    asset.ImageHint = dto.ImageHint ?? string.Empty;
    asset.RagStructuredText = dto.RagStructuredText ?? string.Empty;
    asset.UpdatedAt = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(asset);
});

// D. RAG 导出/切片验证接口（将正文图片链接替换为旁路结构化 Markdown）
app.MapGet("/api/documents/{id:int}/rag-payload", async (int id, AppDbContext db) =>
{
    var doc = await db.PolicyDocuments.FindAsync(id);
    if (doc is null) return Results.NotFound();

    var enrichedText = Regex.Replace(
        doc.MarkdownContent,
        @"!\[(.*?)\]\(/uploads/([0-9a-fA-F-]+)\.[a-zA-Z]+\)",
        match =>
        {
            var alt = match.Groups[1].Value;
            if (Guid.TryParse(match.Groups[2].Value, out var guid))
            {
                var asset = db.MediaAssets.Find(guid);
                if (asset != null)
                {
                    return $"\n[图表数据: {alt} | 摘要: {asset.ImageHint}]\n{asset.RagStructuredText}\n";
                }
            }
            return match.Value;
        });

    return Results.Ok(new { doc.StockTicker, doc.Title, EnrichedForRag = enrichedText });
});

app.Run();

public record UpdateMediaAssetDto(string? ImageHint, string? RagStructuredText);
"""

files["Pages/Documents/Edit.cshtml.cs"] = """using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ResearchMvp.Data;
using ResearchMvp.Models;

namespace ResearchMvp.Pages.Documents;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;

    public EditModel(AppDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public PolicyDocument Document { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var existing = await _db.PolicyDocuments.FindAsync(id.Value);
            if (existing is null) return NotFound();
            Document = existing;
        }
        else
        {
            Document = new PolicyDocument
            {
                StockTicker = "AAPL",
                Title = "新投研文档",
                MarkdownContent = "# 投研笔记\n\n在此处直接 Ctrl+V 粘贴表格截图，系统会自动上传并调用后台 VLM 提取 Markdown 表格。\n"
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        Document.UpdatedAt = DateTime.UtcNow;

        if (Document.Id == 0)
        {
            _db.PolicyDocuments.Add(Document);
        }
        else
        {
            var existing = await _db.PolicyDocuments.FindAsync(Document.Id);
            if (existing is null) return NotFound();

            existing.StockTicker = Document.StockTicker;
            existing.Title = Document.Title;
            existing.SourceUrl = Document.SourceUrl;
            existing.MarkdownContent = Document.MarkdownContent;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        StatusMessage = "文档已保存至 SQLite。";
        return RedirectToPage(new { id = Document.Id });
    }
}
"""

files["Pages/Documents/Edit.cshtml"] = """@page "{id:int?}"
@model ResearchMvp.Pages.Documents.EditModel
@{
    ViewData["Title"] = Model.Document.Id == 0 ? "新建投研文档" : $"编辑: {Model.Document.Title}";
}

<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.css">
<style>
    .editor-shell {
        display: grid;
        grid-template-columns: 1fr 380px;
        gap: 1.25rem;
        align-items: start;
    }
    @@media (max-width: 1024px) {
        .editor-shell {
            grid-template-columns: 1fr;
        }
    }
    .asset-sidebar {
        background: #f8fafc;
        border: 1px solid #e2e8f0;
        border-radius: 10px;
        padding: 1rem;
        position: sticky;
        top: 1rem;
        max-height: calc(100vh - 2rem);
        overflow-y: auto;
    }
    .asset-card {
        background: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        padding: 0.75rem;
        margin-bottom: 0.85rem;
        transition: border-color 0.2s;
    }
    .asset-card:hover {
        border-color: #3b82f6;
    }
    .asset-thumb {
        width: 100%;
        max-height: 150px;
        object-fit: contain;
        background: #f1f5f9;
        border-radius: 6px;
        margin-bottom: 0.5rem;
        cursor: zoom-in;
    }
    .badge-status {
        font-size: 0.75rem;
        padding: 0.15rem 0.45rem;
        border-radius: 999px;
        font-weight: 600;
    }
    .badge-pending { background: #fef3c7; color: #92400e; }
    .badge-processing { background: #dbeafe; color: #1e40af; }
    .badge-completed { background: #dcfce7; color: #166534; }
    .badge-failed { background: #fee2e2; color: #991b1b; }
    .EasyMDEContainer .CodeMirror {
        min-height: 520px;
    }
</style>

<div class="container-fluid py-3">
    <div class="d-flex justify-content-between align-items-center mb-3">
        <h4 class="mb-0">@ViewData["Title"]</h4>
        <div class="d-flex gap-2">
            @if (Model.Document.Id > 0)
            {
                <a class="btn btn-outline-secondary btn-sm" href="/api/documents/@Model.Document.Id/rag-payload" target="_blank">
                    预览 RAG Payload
                </a>
            }
            <button type="button" class="btn btn-outline-primary btn-sm" id="btnRefreshAssets">
                刷新侧边栏图表
            </button>
        </div>
    </div>

    @if (!string.IsNullOrEmpty(Model.StatusMessage))
    {
        <div class="alert alert-success py-2">@Model.StatusMessage</div>
    }

    <form method="post" id="docForm">
        <input type="hidden" asp-for="Document.Id" />

        <div class="row g-2 mb-3">
            <div class="col-md-2">
                <label class="form-label small text-muted mb-1">股票代码 (Ticker)</label>
                <input asp-for="Document.StockTicker" class="form-control form-control-sm" placeholder="AAPL" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">文档标题</label>
                <input asp-for="Document.Title" class="form-control form-control-sm" placeholder="Q4 财报电话会纪要" />
            </div>
            <div class="col-md-5">
                <label class="form-label small text-muted mb-1">原文链接 (Source URL)</label>
                <input asp-for="Document.SourceUrl" class="form-control form-control-sm" placeholder="https://..." />
            </div>
        </div>

        <div class="editor-shell">
            <!-- 左侧：EasyMDE 编辑器 -->
            <div>
                <textarea id="markdownEditor" asp-for="Document.MarkdownContent"></textarea>
                <div class="mt-2 d-flex justify-content-between align-items-center">
                    <span class="small text-muted" id="uploadStatus">提示：直接在编辑器中 Ctrl+V 粘贴截图，自动上传并触发后台 VLM 提取表格。</span>
                    <button type="submit" class="btn btn-primary px-4">保存文档</button>
                </div>
            </div>

            <!-- 右侧：资产抽屉（联动 RagStructuredText） -->
            <aside class="asset-sidebar">
                <div class="d-flex justify-content-between align-items-center mb-2">
                    <h6 class="mb-0">本文引用图表资产 (<span id="assetCount">0</span>)</h6>
                </div>
                <p class="small text-muted mb-3">
                    自动扫描正文中的 <code>/uploads/{guid}.*</code>，后台 VLM 解析完成后自动填充 Markdown 表格，可在此人工修正并保存。
                </p>
                <div id="assetList">
                    <div class="text-muted small">正文中尚未检测到上传截图。</div>
                </div>
            </aside>
        </div>
    </form>
</div>

<script src="https://cdn.jsdelivr.net/npm/easymde@2.18.0/dist/easymde.min.js"></script>
<script>
    (function () {
        const statusEl = document.getElementById('uploadStatus');
        const assetListEl = document.getElementById('assetList');
        const assetCountEl = document.getElementById('assetCount');
        const btnRefresh = document.getElementById('btnRefreshAssets');

        // 1. 初始化 EasyMDE
        const easyMDE = new EasyMDE({
            element: document.getElementById('markdownEditor'),
            spellChecker: false,
            autosave: { enabled: false },
            placeholder: "输入 Markdown 内容，或直接 Ctrl+V 粘贴剪贴板截图...",
            toolbar: [
                "bold", "italic", "heading", "|",
                "quote", "unordered-list", "ordered-list", "table", "|",
                "link", "image", "code", "|",
                "preview", "side-by-side", "fullscreen"
            ]
        });

        // 2. 拦截剪贴板粘贴事件：上传截图 -> 插入 Markdown -> 触发侧边栏联动
        easyMDE.codemirror.on('paste', async (cm, event) => {
            const items = (event.clipboardData || window.clipboardData)?.items;
            if (!items) return;

            for (const item of items) {
                if (item.type.indexOf('image') === 0) {
                    event.preventDefault();
                    const blob = item.getAsFile();
                    if (!blob) continue;

                    const placeholder = `![正在上传截图...](uploading-${Date.now()})`;
                    const cursor = cm.getCursor();
                    cm.replaceRange(placeholder, cursor);
                    statusEl.textContent = "正在上传截图至 /api/media/upload ...";

                    try {
                        const formData = new FormData();
                        formData.append('file', blob, `paste-${Date.now()}.png`);

                        const resp = await fetch('/api/media/upload', {
                            method: 'POST',
                            body: formData
                        });

                        if (!resp.ok) throw new Error(`上传失败: HTTP ${resp.status}`);
                        const data = await resp.json();

                        // 将占位符替换为正式图床 URL
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![图表待补充](${data.url})`));
                        statusEl.textContent = `上传成功 (${data.guid})，已提交后台 VLM 提取任务...`;

                        // 立即扫描并启动轮询
                        await syncAssetsFromMarkdown();
                        startPollingIfNeeded();
                    } catch (err) {
                        console.error(err);
                        const currentVal = cm.getValue();
                        cm.setValue(currentVal.replace(placeholder, `![上传失败]()`));
                        statusEl.textContent = `上传失败：${err.message}`;
                    }
                    break;
                }
            }
        });

        // 3. 正则扫描正文中的所有 /uploads/{guid}.*
        function extractGuidsFromMarkdown(markdown) {
            const regex = /\/uploads\/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.[a-zA-Z0-9]+/g;
            const set = new Set();
            let match;
            while ((match = regex.exec(markdown)) !== null) {
                set.add(match[1].toLowerCase());
            }
            return Array.from(set);
        }

        function getBadgeClass(status) {
            switch ((status || '').toLowerCase()) {
                case 'completed': return 'badge-completed';
                case 'processing': return 'badge-processing';
                case 'failed': return 'badge-failed';
                default: return 'badge-pending';
            }
        }

        // 记录正在编辑中的 textarea，避免轮询刷新覆盖用户输入
        const dirtyGuids = new Set();
        let pollTimer = null;

        async function syncAssetsFromMarkdown() {
            const guids = extractGuidsFromMarkdown(easyMDE.value());
            assetCountEl.textContent = guids.length;

            if (guids.length === 0) {
                assetListEl.innerHTML = '<div class="text-muted small">正文中尚未检测到上传截图。</div>';
                return false;
            }

            const resp = await fetch('/api/media/batch', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(guids)
            });
            if (!resp.ok) return false;

            const assets = await resp.json();
            const hasPending = assets.some(a => a.extractionStatus === 'Pending' || a.extractionStatus === 'Processing');

            assets.forEach(asset => {
                const guid = asset.assetGuid.toLowerCase();
                let card = document.getElementById(`asset-card-${guid}`);
                if (!card) {
                    card = document.createElement('div');
                    card.className = 'asset-card';
                    card.id = `asset-card-${guid}`;
                    card.innerHTML = `
                        <div class="d-flex justify-content-between align-items-center mb-1">
                            <span class="small text-muted text-truncate" title="${guid}">${guid.slice(0, 8)}...</span>
                            <span class="badge-status ${getBadgeClass(asset.extractionStatus)}" id="badge-${guid}">${asset.extractionStatus}</span>
                        </div>
                        <a href="${asset.filePath}" target="_blank">
                            <img src="${asset.filePath}" class="asset-thumb" alt="thumb" />
                        </a>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">摘要 (ImageHint)</label>
                            <textarea class="form-control form-control-sm" rows="2" id="hint-${guid}"></textarea>
                        </div>
                        <div class="mb-2">
                            <label class="form-label small fw-semibold mb-1">结构化表格 (RagStructuredText)</label>
                            <textarea class="form-control form-control-sm font-monospace" rows="5" id="rag-${guid}" placeholder="等待 VLM 自动提取，或手动输入 Markdown 表格..."></textarea>
                        </div>
                        <div class="d-flex justify-content-between align-items-center">
                            <span class="small text-danger" id="err-${guid}"></span>
                            <button type="button" class="btn btn-sm btn-success" data-save-guid="${guid}">保存元数据</button>
                        </div>
                    `;
                    assetListEl.innerHTML === '<div class="text-muted small">正文中尚未检测到上传截图。</div>' && (assetListEl.innerHTML = '');
                    assetListEl.appendChild(card);

                    const hintInput = card.querySelector(`#hint-${guid}`);
                    const ragInput = card.querySelector(`#rag-${guid}`);
                    const saveBtn = card.querySelector(`[data-save-guid="${guid}"]`);

                    hintInput.addEventListener('input', () => dirtyGuids.add(guid));
                    ragInput.addEventListener('input', () => dirtyGuids.add(guid));

                    saveBtn.addEventListener('click', async () => {
                        saveBtn.disabled = true;
                        saveBtn.textContent = '保存中...';
                        try {
                            const putResp = await fetch(`/api/media/${guid}`, {
                                method: 'PUT',
                                headers: { 'Content-Type': 'application/json' },
                                body: JSON.stringify({
                                    imageHint: hintInput.value,
                                    ragStructuredText: ragInput.value
                                })
                            });
                            if (!putResp.ok) throw new Error(`HTTP ${putResp.status}`);
                            dirtyGuids.delete(guid);
                            saveBtn.textContent = '已保存';
                            setTimeout(() => { saveBtn.textContent = '保存元数据'; saveBtn.disabled = false; }, 1200);
                        } catch (e) {
                            alert(`保存失败: ${e.message}`);
                            saveBtn.textContent = '保存元数据';
                            saveBtn.disabled = false;
                        }
                    });
                }

                // 更新状态徽章
                const badge = document.getElementById(`badge-${guid}`);
                if (badge) {
                    badge.className = `badge-status ${getBadgeClass(asset.extractionStatus)}`;
                    badge.textContent = asset.extractionStatus;
                }

                const errEl = document.getElementById(`err-${guid}`);
                if (errEl) {
                    errEl.textContent = asset.lastError ? `错误: ${asset.lastError}` : '';
                }

                // 仅在用户未手动修改该卡片时刷新 textarea
                if (!dirtyGuids.has(guid)) {
                    const hintEl = document.getElementById(`hint-${guid}`);
                    const ragEl = document.getElementById(`rag-${guid}`);
                    if (hintEl && hintEl.value !== (asset.imageHint || '')) hintEl.value = asset.imageHint || '';
                    if (ragEl && ragEl.value !== (asset.ragStructuredText || '')) ragEl.value = asset.ragStructuredText || '';
                }
            });

            // 移除正文中已删除的图片卡片
            Array.from(assetListEl.querySelectorAll('.asset-card')).forEach(card => {
                const id = card.id.replace('asset-card-', '');
                if (!guids.includes(id)) card.remove();
            });

            return hasPending;
        }

        function startPollingIfNeeded() {
            if (pollTimer) return;
            pollTimer = setInterval(async () => {
                const stillPending = await syncAssetsFromMarkdown();
                if (!stillPending) {
                    clearInterval(pollTimer);
                    pollTimer = null;
                    statusEl.textContent = "所有截图的后台 VLM 提取任务已处理完毕。";
                }
            }, 2500);
        }

        // 正文变化防抖扫描
        let debounceTimer = null;
        easyMDE.codemirror.on('change', () => {
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => {
                syncAssetsFromMarkdown();
            }, 600);
        });

        btnRefresh.addEventListener('click', () => {
            syncAssetsFromMarkdown().then(pending => {
                if (pending) startPollingIfNeeded();
            });
        });

        // 首次加载时同步侧边栏
        syncAssetsFromMarkdown().then(pending => {
            if (pending) startPollingIfNeeded();
        });
    })();
</script>
"""

files["doc/system-architect.md"] = """# 系统架构文档 (System Architecture)

## 1. 架构目标
本 MVP 旨在用最少的依赖与零前端构建链，跑通 **投研 Markdown 知识入库 → 剪贴板截图自动落盘并生成 GUID → 后台多模态大模型（VLM）异步提取表格 → RAG 旁路文本注入** 的完整闭环。

## 2. 技术栈
- **Web 框架**：ASP.NET Core 8 Razor Pages + Minimal APIs
- **数据存储**：EF Core 8 + SQLite（单文件 `research_mvp.db`）
- **文件存储**：本地静态目录 `wwwroot/uploads/{guid}.png`
- **前端编辑器**：EasyMDE (CDN 引入，零 npm/webpack 编译)
- **异步任务**：`System.Threading.Channels` 内存队列 + `BackgroundService` (`VlmBackgroundWorker`)
- **VLM 接入**：兼容 OpenAI Chat Completions 多模态协议的 `OpenAiCompatibleVlmClient`

## 3. 核心组件与数据流

```text
[投研人员浏览器: Pages/Documents/Edit.cshtml]
       │  (1) Ctrl+V 粘贴截图
       ▼
[POST /api/media/upload]
       │  (2) 写入 wwwroot/uploads/{guid}.png
       │  (3) SQLite 插入 MediaAssets (Status = Pending)
       │  (4) 入队 VlmExtractionQueue
       ▼
[VlmBackgroundWorker (BackgroundService)]
       │  (5) 异步出队，更新 Status = Processing
       │  (6) 调用 OpenAiCompatibleVlmClient (Base64 Image -> Markdown Table)
       │  (7) 回写 RagStructuredText 与 ImageHint，Status = Completed
       ▼
[侧边栏自动轮询 /api/media/batch] ◄── 投研人员可随时人工修正并 PUT /api/media/{guid}
       │
       ▼
[GET /api/documents/{id}/rag-payload]
       └── 正则匹配正文 /uploads/{guid}.*，将 RagStructuredText 无缝注入用于 Embedding/RAG
4. 演进路径
队列持久化：将内存 Channel 替换为 Hangfire / SQLite 任务表或 Redis Stream，避免进程重启丢失未完成任务。

对象存储：将 wwwroot/uploads 替换为 S3 / OSS / Azure Blob，并在 MediaAsset 中保存 CDN URL。

RAG 切片引擎：在 rag-payload 基础上接入向量数据库（如 Qdrant / pgvector），按 Markdown 标题层级切片。
"""

files["doc/design.md"] = """# 详细设计文档 (Design Specification)

1. 数据模型设计 (SQLite)
1.1 PolicyDocuments（投研文档表）
字段	类型	说明
Id	INTEGER (PK)	自增主键
StockTicker	TEXT	股票代码，如 AAPL
Title	TEXT	文档标题
SourceUrl	TEXT	原文链接备查
MarkdownContent	TEXT	标准 Markdown 正文（仅含 ![alt](/uploads/{guid}.png)）
UpdatedAt	DATETIME	最后更新时间 (UTC)
1.2 MediaAssets（图床资产与 RAG 隐藏元数据表）
字段	类型	说明
AssetGuid	TEXT (PK)	GUID 主键
FilePath	TEXT	对外访问路径，如 /uploads/{guid}.png
ImageHint	TEXT	图表摘要（供人工与检索理解）
RagStructuredText	TEXT	VLM 提取或人工修正的 Markdown 表格文本
ExtractionStatus	TEXT	Pending / Processing / Completed / Failed
LastError	TEXT?	失败原因记录
CreatedAt	DATETIME	创建时间 (UTC)
UpdatedAt	DATETIME?	更新时间 (UTC)
2. API 接口契约
POST /api/media/upload：接收 multipart/form-data (file)，保存图片、写入 MediaAssets、入队 VLM 任务，返回 { guid, url, status }。

GET /api/media/{guid}：查询单张图片资产详情与提取状态。

POST /api/media/batch：接收 Guid[]，批量返回当前文档引用的所有图片元数据，供编辑页侧边栏渲染与轮询。

PUT /api/media/{guid}：接收 { imageHint, ragStructuredText }，人工覆盖保存元数据。

GET /api/documents/{id}/rag-payload：通过正则将正文中的图片引用替换为 [图表数据: alt | 摘要: ImageHint]\n{RagStructuredText}，输出给下游 RAG 向量化链路。

3. 前端编辑页联动设计 (Pages/Documents/Edit.cshtml)
剪贴板拦截：监听 EasyMDE 内部 CodeMirror 的 paste 事件，识别 image/* 类型后阻止默认粘贴，先插入占位符，上传完成后替换为真实 /uploads/{guid}.png。

正则扫描与双向绑定：每次粘贴或正文变更（600ms 防抖）后扫描 /uploads/{guid}.*，调用 /api/media/batch 同步右侧资产卡片。

防覆盖轮询：当存在 Pending 或 Processing 资产时，每 2.5 秒轮询一次；一旦用户修改某张卡片的 <textarea>，将其加入 dirtyGuids 集合，防止轮询覆盖用户输入，直到点击「保存元数据」。

4. VLM 后台任务设计
默认 Vlm:Enabled = false，开箱即用返回 Mock 表格数据以便本地联调。

将 appsettings.json 中的 Vlm:Enabled 设为 true 并填入 Endpoint / ApiKey / Model，即可无缝切换至 GPT-4o、Qwen-VL 或任意兼容 OpenAI 协议的多模态模型。
"""

Write all files
for rel_path, content in files.items():
full_path = os.path.join(base_dir, rel_path)
os.makedirs(os.path.dirname(full_path), exist_ok=True)
with open(full_path, "w", encoding="utf-8") as f:
f.write(content)

Create zip
zip_name = "ResearchMvp_AspNetCore8.zip"
with zipfile.ZipFile(zip_name, "w", zipfile.ZIP_DEFLATED) as zf:
for root, _, filenames in os.walk(base_dir):
for fname in filenames:
fpath = os.path.join(root, fname)
arcname = os.path.relpath(fpath, start=".")
zf.write(fpath, arcname)

print(f"Created {zip_name} successfully. Size: {os.path.getsize(zip_name)} bytes")


```text?code_stdout&code_event_index=2
Created ResearchMvp_AspNetCore8.zip successfully. Size: 18937 bytes

Your ZIP archive is ready

ZIP icon
ResearchMvp_AspNetCore8
 ZIP 
已将完整的 ASP.NET Core 8 Razor Pages + SQLite MVP 工程打包为 ResearchMvp_AspNetCore8.zip，包含以下核心文件：

前端编辑页：ResearchMvp/Pages/Documents/Edit.cshtml 与 Edit.cshtml.cs

集成 EasyMDE（CDN 零构建引入）并拦截剪贴板 paste 事件自动上传截图至 /api/media/upload。

正则扫描正文中的 /uploads/{guid}.*，在右侧资产抽屉联动展示缩略图、VLM 解析状态、ImageHint 与 RagStructuredText。

内置 dirtyGuids 防覆盖轮询机制（每 2.5 秒拉取 /api/media/batch），避免后台结果覆盖人工编辑中的内容。

VLM 后台任务管道：ResearchMvp/Services/

VlmExtractionQueue.cs：基于 System.Threading.Channels 的轻量内存队列（零外部依赖）。

VlmBackgroundWorker.cs：BackgroundService 后台消费者，更新 Pending → Processing → Completed / Failed 并回写 SQLite。

VlmClient.cs：兼容 OpenAI Chat Completions 多模态协议的 VLM 客户端模板（默认 Vlm:Enabled=false 走 Mock 模式，修改 appsettings.json 填入真实 Endpoint / ApiKey / Model 即可切换）。

数据模型与 API：Program.cs、Data/AppDbContext.cs、Models/PolicyDocument.cs、Models/MediaAsset.cs，包含 /api/media/upload、/api/media/batch、/api/media/{guid} 与 /api/documents/{id}/rag-payload。

文档：ResearchMvp/doc/system-architect.md 与 ResearchMvp/doc/design.md。

本地启动方式







Gemini is AI and can make mistakes.

Upgrade
Analyzing
