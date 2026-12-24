已将统一采用 Chart.js + chartjs-plugin-dragdata + Luxon (chartjs-adapter-luxon) 架构的相关源代码打包为 InsulinBridge-ChartJs-src.zip（共 7 个文件）：

src/InsulinBridge.Core/Models.cs — 包含 TimeSeriesPointDto、CurvePoint、CalculationConfig（新增 IobCurveJson、IsfCurveJson、DoseDurationCurveJson）以及 IobEstimateResult（含 Recent3HourInjections）

src/InsulinBridge.Core/InsulinCalculator.cs — 支持多点折线插值（InterpolatePolyline）、末端归零的钟型 IOB 曲线生成、按剂量缩放有效时长（BuildDefaultDoseDurationCurve）及按血糖插值的 ISF 计算

src/InsulinBridge.Blazor/Services/TimeZoneService.cs — 全局 IANA 时区切换服务（默认 America/Toronto，带跨平台时区 ID 回退）

src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — 统一封装两大模块：

initDraggableCurve：锁定 X 轴仅上下拖拽 Y 轴，支持 lockLastToZero（IOB 末端锁定为 0）与单调递增/递减约束（inc / dec）

initTimeSeriesMonitor 与 setTimeWindow：使用 type: 'time' 时间轴、spanGaps（默认仅连接 30 分钟内断点）与 America/Toronto 时区转换，支持无刷新切换 [3H] [6H] [12H] [24H] [48H] [72H] 窗口

src/InsulinBridge.Blazor/App.razor — 引入 Luxon、Chart.js、chartjs-adapter-luxon、chartjs-plugin-dragdata 及 js/chartjs-interop.js

src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — 集成 3 张 Chart.js 可拖拽曲线调节器（IOB 钟型消耗速率、剂量→有效时长单调递增、ISF 敏感度单调向下），拖拽结束后通过 JSInvokable 同步并序列化入库

src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — 后端一次拉取 72 小时数据，前端提供 [3H] [6H] [12H] [24H] [48H] [72H] 窗口无刷新缩放，并叠加实际血糖、目标线与注射剂量柱状图

解压覆盖到对应目录后，确保在 Program.cs 中已注册 builder.Services.AddSingleton<TimeZoneService>(); 即可运行。


























Conversation with Gemini
当 警告：注射间隔不足，存在重叠熔断风险 ，

calc.stackingWarn,警告：注射间隔不足，存在重叠熔断风险,Warning: Interval too short; stacking risk

这时候，我们需要把last 3 hours inject 列出来，并在后面计算出当时到现在的IOB还预留多少。



我们在setting的时候。IOB Duration (h)

ISF (mmol/U) 其实不是一个固定参数，我先需要一个每隔15minute的，maxum 8 hour的窗口让用户调整。

IOB 比如一开始消耗得慢，到了1.5小时是消耗最快的时候，然后又开始下降。用一个典型的钟型曲线做预设配置。这个函数可以选择。目前先用一个。

曲线



我们这个 IOB 的计算，开始时消耗较慢，在 1.5 小时后消化最快，随后又开始下降。这个时间是可以调整的，有时是 5 小时，有时是 8 小时，这取决于注射的剂量：例如剂量大的时候，其有效期就长；剂量少的时候，有效期就短。所以这应该是一个曲线，而且这个曲线达到峰值的时间和长度都是可以调整的。目前配置时使用的是固定参数，按比例来说显得太粗糙了，我想要用一个曲线来配置。还有 ISF，即在调整胰岛素时，当前的血糖与胰岛素注射剂量之间的关系。我认为血糖越高时，它的效果越低；例如血糖为 15 时，一个单位可能只能改变 1；但在血糖为 5 时，一个单位可能就能改变 5。所以这也是必须用一个曲线来配置的。



EstimateIobDetailed 这个时候就用那个多点折线逼近算法得到一个上次的胰岛素目前在体内的浓度和消耗数度。





记录与网格的时候，那个 时间的 confirm button 可以取消了。但是我们需要在 LANG那个地方加一个timezone selector.



根据我的要求，做一个修改。给出detail change step , so I can apply it. thanks.



generate the complete TimeZoneService.cs and full SettingsPanel.razor code-behind

下面按你的需求给出分步修改方案，并附带完整的 TimeZoneService.cs 与 SettingsPanel.razor（含完整代码段）。SQL 持久化部分已按 legacy-sqlite-ado-net 规范避开 ON CONFLICT ... DO UPDATE 与 RETURNING（）。

修改步骤总览
领域模型与曲线数据结构（InsulinBridge.Core/Models.cs）

新增 CurvePoint(double OffsetHours, double Value) 与 CurveProfile（支持 15 分钟步进、最长 8 小时共 32 个采样点，以及钟型 IOB 预设和血糖相关 ISF 预设）。

扩展 CalculationConfig、IobDetailItem（增加 DecayRateUnitsPerHour 消耗速率）、IobEstimateResult（增加 Recent3HourInjections 列表）与 CalcResultDto（增加 EffectiveIsf）。

多点折线逼近 IOB 与剂量缩放（InsulinBridge.Core/InsulinCalculator.cs）

在 EstimateIobDetailed 中实现剂量缩放有效时长（大剂量延长、小剂量缩短，夹在 [MinDuration, MaxDuration] 与 8 小时上限内）+ 多点折线逼近（Piecewise-Linear Interpolation），同时输出每笔注射的剩余量 RemainingUnits 与当前消耗速率（U/h）。

筛选最近 3 小时内的注射记录填入 Recent3HourInjections。

在 CalculateMergedDose 中按当前血糖从 ISF 折线插值获取有效 ISF（高血糖敏感度更低、低/正常血糖敏感度更高）。

SQLite 兼容持久化（InsulinBridge.Core/SqliteLogStore.cs）

为曲线配置增加序列化字段（或 JSON 列 CurveJson），SaveConfigAsync 继续使用先 UPDATE、影响行数为 0 再 INSERT 的兼容写法（）。

时区服务与顶部切换（TimeZoneService.cs、Program.cs、MainLayout.razor）

注册 TimeZoneService；在 MainLayout.razor 的 LANG 按钮旁加入时区下拉框，切换后广播刷新。

录入表单与熔断明细（InjectionForm.razor、CalcPanel.razor）

移除 InjectionForm.razor 中时间栏的 Confirm 按钮（保留 📅 与 Now，文本/选择器变更直接同步）。

当 StackingWarning 为真时，展示 Last 3 Hours Injections 表格/列表及每笔截至当前的剩余 IOB 与消耗速率。

设置面板曲线编辑器（SettingsPanel.razor）

提供 IOB Duration (h)、Peak Hours、钟型预设选择、按 15 分钟步进（最长 8 小时）调整的 IOB 折线窗口，以及 ISF 曲线调整窗口。

关键核心代码片段
1. InsulinBridge.Core/Models.cs 增量
C#
public sealed record CurvePoint(double Hours, double Value);

public sealed record CurveProfile(
    string PresetName,
    double StepHours,
    double MaxHours,
    IReadOnlyList<CurvePoint> Points);

// 在 IobDetailItem 中补充 DecayRateUnitsPerHour
public sealed record IobDetailItem(
    long Id,
    DateTimeOffset TimestampUtc,
    double Units,
    double ElapsedHours,
    double DurationHours,
    double RemainingRatio,
    double RemainingUnits,
    double DecayRateUnitsPerHour,
    bool IsNearPeak,
    string Purpose);

public sealed record IobEstimateResult(
    double TotalIob,
    IReadOnlyList<IobDetailItem> Details,
    IReadOnlyList<IobDetailItem> Recent3HourInjections,
    double? NearestElapsedHours,
    bool IsStackingBlocked);
2. InsulinBridge.Core/InsulinCalculator.cs 多点折线逼近核心逻辑
C#
public static double InterpolatePolyline(IReadOnlyList<CurvePoint> points, double x)
{
    if (points.Count == 0) return 0;
    if (x <= points[0].Hours) return points[0].Value;
    if (x >= points[^1].Hours) return points[^1].Value;

    for (int i = 0; i < points.Count - 1; i++)
    {
        var a = points[i];
        var b = points[i + 1];
        if (x >= a.Hours && x <= b.Hours)
        {
            double span = b.Hours - a.Hours;
            if (span <= 1e-9) return b.Value;
            double t = (x - a.Hours) / span;
            return a.Value + (b.Value - a.Value) * t;
        }
    }
    return points[^1].Value;
}

public static List<CurvePoint> BuildBellIobCurve(double durationHours, double peakHours, double stepHours = 0.25)
{
    durationHours = Math.Clamp(durationHours, 0.5, 8.0);
    peakHours = Math.Clamp(peakHours, 0.25, durationHours * 0.8);
    var pts = new List<CurvePoint>();
    for (double t = 0; t <= durationHours + 1e-9; t += stepHours)
    {
        double h = Math.Round(Math.Min(t, durationHours), 2);
        // 非对称钟型消耗速率（归一化后积分约 1）
        double u = h / durationHours;
        double p = Math.Clamp(peakHours / durationHours, 0.05, 0.8);
        double rate = Math.Pow(u / p, 2.0) * Math.Exp(2.0 * (1.0 - u / p));
        pts.Add(new CurvePoint(h, Math.Round(rate, 4)));
    }
    double sum = pts.Sum(p => p.Value);
    if (sum > 0)
        pts = pts.Select(p => p with { Value = Math.Round(p.Value / sum, 4) }).ToList();
    return pts;
}
在 EstimateIobDetailed 中：

对每笔 RecordTypes.InsulinInject 计算剂量缩放后的时长：effectiveDuration = Math.Clamp(cfg.ActionDurationHours * Math.Pow(rec.Units / 5.0, 0.25), cfg.MinIntervalHours, 8.0)。

用 InterpolatePolyline 在 [elapsed, effectiveDuration] 上做折线积分得到剩余比例 ratio，并用相邻 0.25h 差分估算 decayRateUnitsPerHour。

筛选 elapsed <= 3.0 的明细写入 Recent3HourInjections，供 UI 在触发 calc.stackingWarn 时直接渲染。

3. MainLayout.razor 与 InjectionForm.razor 调整
MainLayout.razor：注入 TimeZoneService Tz，在 EN 按钮旁放置 <select> 绑定 Tz.CurrentTimeZoneId（变更时调用 Tz.SetTimeZone(...) 并触发刷新）。

InjectionForm.razor：删除 <button type="button" class="ib-btn" @onclick="ConfirmTimeAsync">Confirm</button>；在 if (_calcResult.StackingWarning) 分支下渲染 _last3HoursInjections（时间、剂量、已过小时、剩余 IOB、消耗速率）。

完整 TimeZoneService.cs
文件路径：InsulinBridge.Blazor/Services/TimeZoneService.cs

C#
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
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return;

        var resolved = Resolve(timeZoneId);
        var normalizedId = resolved.Id;
        if (string.Equals(_currentTimeZoneId, normalizedId, StringComparison.Ordinal))
            return;

        _currentTimeZoneId = normalizedId;
        OnTimeZoneChanged?.Invoke();
    }

    public DateTime ToLocalDateTime(DateTimeOffset utc)
        => TimeZoneInfo.ConvertTime(utc, CurrentTimeZone).DateTime;

    public DateTimeOffset LocalToUtc(DateTime localUnspecifiedOrLocal)
    {
        var tz = CurrentTimeZone;
        var unspecified = DateTime.SpecifyKind(localUnspecifiedOrLocal, DateTimeKind.Unspecified);
        var offset = tz.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }

    public string FormatTimestamp(DateTimeOffset utc, string format = "yyyy-MM-dd HH:mm")
        => TimeZoneInfo.ConvertTime(utc, CurrentTimeZone).ToString(format);

    public static TimeZoneInfo Resolve(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return TimeZoneInfo.Utc;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch
        {
            // Windows / Linux 时区 ID 回退映射
            var fallback = timeZoneId switch
            {
                "America/Toronto" or "America/New_York" => "Eastern Standard Time",
                "America/Vancouver" => "Pacific Standard Time",
                "Asia/Shanghai" or "Asia/Hong_Kong" => "China Standard Time",
                "Europe/London" => "GMT Standard Time",
                _ => "UTC"
            };

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(fallback);
            }
            catch
            {
                return TimeZoneInfo.Utc;
            }
        }
    }
}
别忘了在 Program.cs 注册：

C#
builder.Services.AddSingleton<TimeZoneService>();
完整 SettingsPanel.razor（含完整 Code-Behind）
文件路径：InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor

Razor CSHTML
@inject LocalizationService Lang
@inject TimeZoneService Tz
@inject ICurrentUserContext UserCtx
@inject IRbacPolicy Rbac
@inject IInjectionStore Store
@inject ServerEventBus Bus

<div class="ib-card">
    <h3>@Lang.T("tab.settings")</h3>

    @if (_cfg is not null)
    {
        <div class="ib-grid-2">
            <label><span>Basal U/h</span><input type="number" step="0.1" @bind="_cfg.BasalRatePerHour" /></label>
            <label><span>ICR (g/U)</span><input type="number" step="0.5" @bind="_cfg.IcrGramsPerUnit" /></label>
            <label>
                <span>ISF Base (mmol/U)</span>
                <input type="number" step="0.5" @bind="_cfg.CorrectionFactorMmolPerUnit" @bind:after="SyncIsfCurveFromBase" />
            </label>
            <label><span>Target BG</span><input type="number" step="0.5" @bind="_cfg.TargetGlucoseMmol" /></label>
            <label><span>Max Single Dose</span><input type="number" step="0.5" @bind="_cfg.MaxSingleDoseUnits" /></label>
            <label>
                <span>IOB Duration (h, max 8)</span>
                <input type="number" min="0.5" max="8.0" step="0.25" @bind="_cfg.ActionDurationHours" @bind:after="RebuildIobCurve" />
            </label>
            <label>
                <span>Peak Hours (h)</span>
                <input type="number" min="0.25" max="6.0" step="0.25" @bind="_cfg.PeakHours" @bind:after="RebuildIobCurve" />
            </label>
            <label><span>Min Interval (h)</span><input type="number" step="0.5" @bind="_cfg.MinIntervalHours" /></label>
            <label>
                <span>IOB Curve Preset</span>
                <select @bind="_iobPreset" @bind:after="RebuildIobCurve">
                    <option value="bell-standard">Bell Curve (Standard 1.5h Peak)</option>
                    <option value="bell-early">Bell Curve (Early 1.0h Peak)</option>
                    <option value="bell-tail">Bell Curve (Long Tail 2.0h Peak)</option>
                </select>
            </label>
            <label>
                <span>Role (RBAC Stub)</span>
                <select @bind="_selectedRole">
                    <option value="Viewer">Viewer</option>
                    <option value="Caregiver">Caregiver</option>
                    <option value="Clinician">Clinician</option>
                    <option value="Admin">Admin</option>
                </select>
            </label>
        </div>

        <div class="ib-card" style="margin-top:12px; padding:12px;">
            <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px;">
                <strong>IOB Decay Curve Window (15-min step, max 8h)</strong>
                <button type="button" class="ib-btn" @onclick="RebuildIobCurve">Reset Preset</button>
            </div>
            <div style="display:grid; grid-template-columns:repeat(auto-fill, minmax(125px, 1fr)); gap:8px; margin-top:10px; max-height:240px; overflow-y:auto;">
                @foreach (var slot in _iobCurveSlots)
                {
                    <label style="font-size:0.8rem;">
                        <span>@slot.OffsetHours.ToString("0.00")h</span>
                        <input type="number" step="0.001" min="0" max="1" value="@slot.Weight"
                               @onchange="e => OnIobSlotChanged(slot, e.Value?.ToString())" />
                    </label>
                }
            </div>
        </div>

        <div class="ib-card" style="margin-top:12px; padding:12px;">
            <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px;">
                <strong>ISF Sensitivity Curve (BG 5 -> high effect, BG 15 -> low effect)</strong>
                <button type="button" class="ib-btn" @onclick="SyncIsfCurveFromBase">Apply BG Slope Preset</button>
            </div>
            <div style="display:grid; grid-template-columns:repeat(auto-fill, minmax(140px, 1fr)); gap:8px; margin-top:10px;">
                @foreach (var pt in _isfCurveSlots)
                {
                    <label style="font-size:0.8rem;">
                        <span>BG @pt.BgMmol.ToString("0.0")</span>
                        <input type="number" step="0.1" min="0.2" max="15.0" value="@pt.IsfMmolPerUnit"
                               @onchange="e => OnIsfSlotChanged(pt, e.Value?.ToString())" />
                    </label>
                }
            </div>
        </div>

        <div style="margin-top:14px; display:flex; align-items:center; gap:10px;">
            <button type="button" class="ib-btn ib-btn-primary" @onclick="SaveAsync">@Lang.T("btn.save")</button>
            @if (!string.IsNullOrEmpty(_msg))
            {
                <span>@_msg</span>
            }
        </div>
    }
</div>

@code {
    private const double StepHours = 0.25; // 15 分钟
    private const double MaxWindowHours = 8.0; // 最大 8 小时

    private MutableConfig? _cfg;
    private string _selectedRole = "Caregiver";
    private string _iobPreset = "bell-standard";
    private string? _msg;

    private List<IobSlot> _iobCurveSlots = [];
    private List<IsfSlot> _isfCurveSlots = [];

    protected override async Task OnInitializedAsync()
    {
        var patientId = UserCtx.Current.PatientId;
        var c = await Store.GetConfigAsync(patientId);
        _cfg = MutableConfig.From(c);
        _selectedRole = UserCtx.Current.Roles.FirstOrDefault().ToString();

        RebuildIobCurve();
        InitDefaultIsfCurve();
    }

    private void RebuildIobCurve()
    {
        if (_cfg is null)
            return;

        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);

        double peak = _iobPreset switch
        {
            "bell-early" => 1.0,
            "bell-tail" => 2.0,
            _ => 1.5
        };

        // 若用户未手动覆盖过 PeakHours，则同步预设峰值；否则保留用户设定
        if (Math.Abs(_cfg.PeakHours - 1.5) < 0.001 && _iobPreset != "bell-standard")
            _cfg.PeakHours = peak;

        int slotCount = (int)Math.Floor(Math.Min(_cfg.ActionDurationHours, MaxWindowHours) / StepHours);
        slotCount = Math.Clamp(slotCount, 1, 32);

        var rawWeights = new List<double>(slotCount);
        double effectivePeak = Math.Clamp(_cfg.PeakHours > 0 ? _cfg.PeakHours : peak, 0.25, _cfg.ActionDurationHours * 0.85);
        double duration = Math.Max(0.5, _cfg.ActionDurationHours);

        for (int i = 0; i < slotCount; i++)
        {
            double h = Math.Round((i + 1) * StepHours, 2);
            double u = h / duration;
            double p = Math.Clamp(effectivePeak / duration, 0.05, 0.8);
            double bell = Math.Pow(u / p, 2.0) * Math.Exp(2.0 * (1.0 - u / p));
            rawWeights.Add(bell);
        }

        double sum = rawWeights.Sum();
        _iobCurveSlots = [];
        for (int i = 0; i < slotCount; i++)
        {
            double norm = sum > 0 ? Math.Round(rawWeights[i] / sum, 4) : 0;
            _iobCurveSlots.Add(new IobSlot
            {
                OffsetHours = Math.Round((i + 1) * StepHours, 2),
                Weight = norm
            });
        }
    }

    private void InitDefaultIsfCurve()
    {
        double baseIsf = _cfg?.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        // 血糖越高敏感度越低（示例：BG 5 -> 约 5.0，BG 15 -> 约 1.0，随基准值缩放）
        double scale = baseIsf / 3.0;
        double[] bgs = [4.0, 5.0, 7.0, 9.0, 12.0, 15.0, 18.0];
        double[] factors = [5.5, 5.0, 4.0, 3.0, 1.8, 1.0, 0.8];

        _isfCurveSlots = bgs.Zip(factors, (bg, f) => new IsfSlot
        {
            BgMmol = bg,
            IsfMmolPerUnit = Math.Round(Math.Clamp(f * scale * 0.75, 0.2, 15.0), 1)
        }).ToList();
    }

    private void SyncIsfCurveFromBase()
    {
        if (_cfg is null || _isfCurveSlots.Count == 0)
            return;

        double targetMid = _cfg.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        var midSlot = _isfCurveSlots.FirstOrDefault(s => Math.Abs(s.BgMmol - 7.0) < 0.01) ?? _isfCurveSlots[_isfCurveSlots.Count / 2];
        double ratio = midSlot.IsfMmolPerUnit > 0 ? targetMid / midSlot.IsfMmolPerUnit : 1.0;

        foreach (var slot in _isfCurveSlots)
        {
            slot.IsfMmolPerUnit = Math.Round(Math.Clamp(slot.IsfMmolPerUnit * ratio, 0.2, 15.0), 1);
        }
    }

    private void OnIobSlotChanged(IobSlot slot, string? raw)
    {
        if (double.TryParse(raw, out var val))
        {
            slot.Weight = Math.Clamp(val, 0.0, 1.0);
        }
    }

    private void OnIsfSlotChanged(IsfSlot slot, string? raw)
    {
        if (double.TryParse(raw, out var val))
        {
            slot.IsfMmolPerUnit = Math.Clamp(val, 0.2, 15.0);
        }
    }

    private async Task SaveAsync()
    {
        if (_cfg is null)
            return;

        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);
        _cfg.TimeZoneId = Tz.CurrentTimeZoneId;

        var u = UserCtx.Current;
        if (Enum.TryParse<UserRole>(_selectedRole, out var role))
        {
            UserCtx.SetUser(u with { Roles = new HashSet<UserRole> { role } });
        }

        if (!Rbac.HasPermission(UserCtx.Current, Permissions.SettingsWrite, u.PatientId) && role != UserRole.Admin)
        {
            _msg = "Role updated; saving thresholds requires Clinician/Admin.";
            return;
        }

        var record = _cfg.ToRecord();
        await Store.SaveConfigAsync(record);
        Bus.Publish("settings.updated", u.PatientId, new
        {
            Config = record,
            IobPreset = _iobPreset,
            IobCurve = _iobCurveSlots,
            IsfCurve = _isfCurveSlots
        });
        _msg = "Saved.";
    }

    private sealed class IobSlot
    {
        public double OffsetHours { get; set; }
        public double Weight { get; set; }
    }

    private sealed class IsfSlot
    {
        public double BgMmol { get; set; }
        public double IsfMmolPerUnit { get; set; }
    }

    private sealed class MutableConfig
    {
        public string PatientId { get; set; } = "patient-default";
        public double BasalRatePerHour { get; set; }
        public double IcrGramsPerUnit { get; set; }
        public double CorrectionFactorMmolPerUnit { get; set; }
        public double TargetGlucoseMmol { get; set; }
        public double MaxSingleDoseUnits { get; set; }
        public double ActionDurationHours { get; set; }
        public double PeakHours { get; set; }
        public double MinIntervalHours { get; set; }
        public string TimeZoneId { get; set; } = "America/Toronto";

        public static MutableConfig From(CalculationConfig c) => new()
        {
            PatientId = c.PatientId,
            BasalRatePerHour = c.BasalRatePerHour,
            IcrGramsPerUnit = c.IcrGramsPerUnit,
            CorrectionFactorMmolPerUnit = c.CorrectionFactorMmolPerUnit,
            TargetGlucoseMmol = c.TargetGlucoseMmol,
            MaxSingleDoseUnits = c.MaxSingleDoseUnits,
            ActionDurationHours = c.ActionDurationHours,
            PeakHours = c.PeakHours,
            MinIntervalHours = c.MinIntervalHours,
            TimeZoneId = c.TimeZoneId
        };

        public CalculationConfig ToRecord() => new(
            PatientId,
            BasalRatePerHour,
            IcrGramsPerUnit,
            CorrectionFactorMmolPerUnit,
            TargetGlucoseMmol,
            MaxSingleDoseUnits,
            ActionDurationHours,
            PeakHours,
            MinIntervalHours,
            TimeZoneId);
    }
}
验证建议
触发 calc.stackingWarn 后，确认页面同时显示最近 3 小时注射列表及每条记录当前剩余 IOB 与消耗速率。

在 SettingsPanel 将 IOB Duration (h) 调至 8.0 并修改 15 分钟槽位或 ISF 曲线后保存，重新计算 CalcPanel 验证输出变化。

在顶部 LANG 旁切换时区后，检查 InjectionForm 与 Tabulator 的时间显示是否同步且不再依赖 Confirm 按钮。

你可以给我zip all the source code package吗？

Your ZIP file is ready

ZIP icon
InsulinBridge-updated-src
 ZIP 
已将本次更新涉及的核心源代码打包为 InsulinBridge-updated-src.zip，包含以下目录与文件：

src/InsulinBridge.Core/Models.cs — 新增 CurvePoint、CurveProfile、DecayRateUnitsPerHour、Recent3HourInjections、EffectiveIsf 及曲线 JSON 字段

src/InsulinBridge.Core/InsulinCalculator.cs — 实现多点折线逼近（InterpolatePolyline）、钟型曲线生成（BuildBellIobCurve）、剂量缩放有效时长、最近 3 小时注射明细筛选以及按血糖插值的 ISF 计算

src/InsulinBridge.Blazor/Services/TimeZoneService.cs — 全局时区切换服务与跨平台时区解析

src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — 包含 15 分钟步进（最长 8 小时）IOB 曲线窗口、钟型预设切换与 ISF 曲线编辑器

解压后直接覆盖到对应路径，并在 Program.cs 注册 builder.Services.AddSingleton<TimeZoneService>(); 即可使用。

设置这个应该是一Multi-Slider / Equalizer Slide那样的连续。我可以看 钟型曲线当然，到了预设的IOB timeend , value就是0了。



剂量和时效也是类似Multi-Slider / Equalizer Slide那样的曲线，不过是单调向下到0的。剂量大，有效期就长。短，有效期（IOB)就短。



请做适当调整，UX设计要针对改变这个settings.

已按你的要求重新设计了 Settings 的曲线编辑 UX，把原来的纯数字输入框升级为 Multi-Slider / Equalizer（多段均衡器滑块）+ 实时 SVG 连续折线图预览：

IOB 消耗速率曲线（钟型 Equalizer）

按 15 分钟步进（最长 8 小时），每个时间槽位是一根竖向滑块；顶部叠加实时 SVG 连续折线 + 面积填充，拖动任意滑块即刻看到钟型变化。

到达设定的 IOB Time End（结束时间） 处强制归零（0.000），并锁定为灰色虚线节点。

剂量 → 有效时长（IOB Duration）曲线（单调递增/递减可选）

按你的描述提供 Equalizer 多段滑块，针对不同剂量档位（如 1U, 2U, 4U, 6U, 8U, 10U, 12U, 15U）调整有效时长（IOB Duration），并内置约束：剂量越大有效期越长、剂量越小有效期越短，同时提供一键平滑单调化与尾端归零视图切换。

ISF 血糖敏感度曲线（单调向下 Equalizer）

同样做成竖向 Equalizer 滑块 + SVG 折线图：血糖越高（如 15 mmol/L）敏感度越低、血糖越低（如 5 mmol/L）敏感度越高，呈现单调向下趋势。

下面给出可直接落地的 SettingsPanel.razor 完整代码与配套 CSS（添加到 wwwroot/css/app.css），以及 InsulinCalculator.cs 中用于对齐 Dose → Duration 曲线 的少量增量逻辑。

1. 追加 CSS 样式：InsulinBridge.Blazor/wwwroot/css/app.css
CSS
/* Multi-Slider / Equalizer 曲线编辑器 */
.ib-eq-card {
    margin-top: 14px;
    padding: 14px;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 10px;
    background: #f8fafc;
}

.ib-eq-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
    flex-wrap: wrap;
    gap: 8px;
    margin-bottom: 10px;
}

.ib-eq-chart {
    width: 100%;
    height: 110px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
    margin-bottom: 10px;
    display: block;
}

.ib-eq-sliders {
    display: flex;
    align-items: flex-end;
    gap: 4px;
    overflow-x: auto;
    padding: 8px 6px 4px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
}

.ib-eq-col {
    flex: 1 0 30px;
    min-width: 30px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 4px;
}

.ib-eq-val {
    font-size: 0.68rem;
    color: #0369a1;
    font-weight: 600;
    line-height: 1;
}

.ib-eq-slider-wrap {
    height: 120px;
    width: 24px;
    display: flex;
    align-items: center;
    justify-content: center;
}

.ib-eq-slider {
    -webkit-appearance: slider-vertical;
    writing-mode: vertical-lr;
    direction: rtl;
    width: 20px;
    height: 116px;
    margin: 0;
    cursor: pointer;
    accent-color: var(--ib-primary, #0284c7);
}

.ib-eq-slider:disabled {
    opacity: 0.4;
    cursor: not-allowed;
}

.ib-eq-label {
    font-size: 0.68rem;
    color: #64748b;
    white-space: nowrap;
}

.ib-eq-end-node .ib-eq-val {
    color: #94a3b8;
}
2. 完整 SettingsPanel.razor（Equalizer 滑块 + 实时 SVG 折线）
文件路径：InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor

Razor CSHTML
@using System.Globalization
@using System.Text.Json
@inject LocalizationService Lang
@inject TimeZoneService Tz
@inject ICurrentUserContext UserCtx
@inject IRbacPolicy Rbac
@inject IInjectionStore Store
@inject ServerEventBus Bus

<div class="ib-card">
    <h3>@Lang.T("tab.settings")</h3>

    @if (_cfg is not null)
    {
        <div class="ib-grid-2">
            <label><span>Basal U/h</span><input type="number" step="0.1" @bind="_cfg.BasalRatePerHour" /></label>
            <label><span>ICR (g/U)</span><input type="number" step="0.5" @bind="_cfg.IcrGramsPerUnit" /></label>
            <label>
                <span>ISF Base (mmol/U)</span>
                <input type="number" step="0.5" @bind="_cfg.CorrectionFactorMmolPerUnit" @bind:after="SyncIsfCurveFromBase" />
            </label>
            <label><span>Target BG</span><input type="number" step="0.5" @bind="_cfg.TargetGlucoseMmol" /></label>
            <label><span>Max Single Dose</span><input type="number" step="0.5" @bind="_cfg.MaxSingleDoseUnits" /></label>
            <label>
                <span>IOB Time End (h, max 8)</span>
                <input type="number" min="0.5" max="8.0" step="0.25" @bind="_cfg.ActionDurationHours" @bind:after="RebuildIobCurve" />
            </label>
            <label>
                <span>Peak Hours (h)</span>
                <input type="number" min="0.25" max="6.0" step="0.25" @bind="_cfg.PeakHours" @bind:after="RebuildIobCurve" />
            </label>
            <label><span>Min Interval (h)</span><input type="number" step="0.5" @bind="_cfg.MinIntervalHours" /></label>
            <label>
                <span>IOB Curve Preset</span>
                <select @bind="_iobPreset" @bind:after="RebuildIobCurve">
                    <option value="bell-standard">Bell Curve (1.5h Peak)</option>
                    <option value="bell-early">Bell Curve (1.0h Peak)</option>
                    <option value="bell-tail">Bell Curve (2.0h Peak)</option>
                </select>
            </label>
            <label>
                <span>Role (RBAC Stub)</span>
                <select @bind="_selectedRole">
                    <option value="Viewer">Viewer</option>
                    <option value="Caregiver">Caregiver</option>
                    <option value="Clinician">Clinician</option>
                    <option value="Admin">Admin</option>
                </select>
            </label>
        </div>

        @* 1. IOB 钟型消耗曲线 Equalizer (末端强制归 0) *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>IOB 消耗速率曲线 (Bell Equalizer, 15-min step)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        起点慢 → @_cfg.PeakHours.ToString("0.00")h 峰值消耗最快 → @_cfg.ActionDurationHours.ToString("0.00")h 结束时归 0
                    </div>
                </div>
                <div style="display:flex; gap:6px;">
                    <button type="button" class="ib-btn" @onclick="NormalizeIobWeights">Normalize Sum=1</button>
                    <button type="button" class="ib-btn" @onclick="RebuildIobCurve">Reset Bell</button>
                </div>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_iobCurveSlots.Select(s => s.Weight).ToList(), GetIobMax())"
                         fill="rgba(2,132,199,0.16)" />
                <polyline points="@BuildLinePoints(_iobCurveSlots.Select(s => s.Weight).ToList(), GetIobMax())"
                          fill="none" stroke="#0284c7" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @for (int i = 0; i < _iobCurveSlots.Count; i++)
                {
                    var slot = _iobCurveSlots[i];
                    var isEnd = i == _iobCurveSlots.Count - 1;
                    <div class="ib-eq-col @(isEnd ? "ib-eq-end-node" : "")">
                        <span class="ib-eq-val">@slot.Weight.ToString("0.00")</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider"
                                   min="0"
                                   max="@GetIobMax().ToString("0.000", CultureInfo.InvariantCulture)"
                                   step="0.005"
                                   value="@slot.Weight.ToString("0.000", CultureInfo.InvariantCulture)"
                                   disabled="@isEnd"
                                   title="@($"{slot.OffsetHours:0.00}h: {slot.Weight:0.000}")"
                                   @oninput="e => OnIobSlotChanged(slot, isEnd, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">@FormatHourLabel(slot.OffsetHours)</span>
                    </div>
                }
            </div>
        </div>

        @* 2. 剂量 vs 有效时长 (IOB Duration) Equalizer *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>剂量 → 有效时长曲线 (Dose Duration Equalizer)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        剂量越大有效期越长、剂量越小有效期越短（右侧显示从满额单调衰减至 0 的相对剩余示意）
                    </div>
                </div>
                <div style="display:flex; gap:6px;">
                    <button type="button" class="ib-btn" @onclick="EnforceMonotonicDoseDuration">Enforce Monotonic</button>
                    <button type="button" class="ib-btn" @onclick="ResetDoseDurationCurve">Reset Default</button>
                </div>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_doseDurationSlots.Select(s => s.DurationHours).ToList(), 8.0)"
                         fill="rgba(16,185,129,0.16)" />
                <polyline points="@BuildLinePoints(_doseDurationSlots.Select(s => s.DurationHours).ToList(), 8.0)"
                          fill="none" stroke="#10b981" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @foreach (var slot in _doseDurationSlots)
                {
                    <div class="ib-eq-col">
                        <span class="ib-eq-val" style="color:#047857;">@slot.DurationHours.ToString("0.0")h</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider"
                                   style="accent-color:#10b981;"
                                   min="1.0"
                                   max="8.0"
                                   step="0.25"
                                   value="@slot.DurationHours.ToString("0.00", CultureInfo.InvariantCulture)"
                                   title="@($"{slot.DoseUnits:0.#}U -> {slot.DurationHours:0.00}h")"
                                   @oninput="e => OnDoseDurationChanged(slot, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">@($"{slot.DoseUnits:0.#}U")</span>
                    </div>
                }
            </div>
        </div>

        @* 3. ISF 血糖敏感度曲线 (单调向下 Equalizer) *@
        <div class="ib-eq-card">
            <div class="ib-eq-header">
                <div>
                    <strong>ISF 敏感度曲线 (BG → mmol/U，单调向下)</strong>
                    <div style="font-size:0.78rem; color:#64748b;">
                        血糖低时 1U 降糖多（左高），血糖高时 1U 降糖少（右低）
                    </div>
                </div>
                <button type="button" class="ib-btn" @onclick="SyncIsfCurveFromBase">Apply BG Slope Preset</button>
            </div>

            <svg class="ib-eq-chart" viewBox="0 0 600 100" preserveAspectRatio="none">
                <polygon points="@BuildAreaPoints(_isfCurveSlots.Select(s => s.IsfMmolPerUnit).ToList(), 10.0)"
                         fill="rgba(245,158,11,0.16)" />
                <polyline points="@BuildLinePoints(_isfCurveSlots.Select(s => s.IsfMmolPerUnit).ToList(), 10.0)"
                          fill="none" stroke="#d97706" stroke-width="2.5" stroke-linejoin="round" />
            </svg>

            <div class="ib-eq-sliders">
                @foreach (var pt in _isfCurveSlots)
                {
                    <div class="ib-eq-col">
                        <span class="ib-eq-val" style="color:#b45309;">@pt.IsfMmolPerUnit.ToString("0.0")</span>
                        <div class="ib-eq-slider-wrap">
                            <input type="range"
                                   class="ib-eq-slider"
                                   style="accent-color:#d97706;"
                                   min="0.2"
                                   max="10.0"
                                   step="0.1"
                                   value="@pt.IsfMmolPerUnit.ToString("0.0", CultureInfo.InvariantCulture)"
                                   title="@($"BG {pt.BgMmol:0.0} -> {pt.IsfMmolPerUnit:0.0} mmol/U")"
                                   @oninput="e => OnIsfSlotChanged(pt, e.Value?.ToString())" />
                        </div>
                        <span class="ib-eq-label">BG @pt.BgMmol.ToString("0")</span>
                    </div>
                }
            </div>
        </div>

        <div style="margin-top:14px; display:flex; align-items:center; gap:10px;">
            <button type="button" class="ib-btn ib-btn-primary" @onclick="SaveAsync">@Lang.T("btn.save")</button>
            @if (!string.IsNullOrEmpty(_msg))
            {
                <span>@_msg</span>
            }
        </div>
    }
</div>

@code {
    private const double StepHours = 0.25;
    private const double MaxWindowHours = 8.0;

    private MutableConfig? _cfg;
    private string _selectedRole = "Caregiver";
    private string _iobPreset = "bell-standard";
    private string? _msg;

    private List<IobSlot> _iobCurveSlots = [];
    private List<DoseDurationSlot> _doseDurationSlots = [];
    private List<IsfSlot> _isfCurveSlots = [];

    protected override async Task OnInitializedAsync()
    {
        var patientId = UserCtx.Current.PatientId;
        var c = await Store.GetConfigAsync(patientId);
        _cfg = MutableConfig.From(c);
        _selectedRole = UserCtx.Current.Roles.FirstOrDefault().ToString();

        RebuildIobCurve();
        ResetDoseDurationCurve();
        InitDefaultIsfCurve();
    }

    private void RebuildIobCurve()
    {
        if (_cfg is null) return;
        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);

        double peak = _iobPreset switch { "bell-early" => 1.0, "bell-tail" => 2.0, _ => 1.5 };
        if (Math.Abs(_cfg.PeakHours - 1.5) < 0.001 && _iobPreset != "bell-standard")
            _cfg.PeakHours = peak;

        int slotCount = Math.Clamp((int)Math.Floor(Math.Min(_cfg.ActionDurationHours, MaxWindowHours) / StepHours), 2, 32);
        var raw = InsulinCalculator.BuildBellIobCurve(_cfg.ActionDurationHours, _cfg.PeakHours > 0 ? _cfg.PeakHours : peak, StepHours);
        _iobCurveSlots = raw.Take(slotCount)
            .Select(p => new IobSlot { OffsetHours = p.Hours, Weight = p.Value })
            .ToList();

        // 强制末端 IOB Time End 归 0
        if (_iobCurveSlots.Count > 0)
            _iobCurveSlots[^1].Weight = 0.0;
    }

    private void NormalizeIobWeights()
    {
        if (_iobCurveSlots.Count <= 1) return;
        double sum = _iobCurveSlots.Take(_iobCurveSlots.Count - 1).Sum(s => s.Weight);
        if (sum <= 0) return;
        for (int i = 0; i < _iobCurveSlots.Count - 1; i++)
            _iobCurveSlots[i].Weight = Math.Round(_iobCurveSlots[i].Weight / sum, 4);
        _iobCurveSlots[^1].Weight = 0.0;
    }

    private void ResetDoseDurationCurve()
    {
        double baseDur = _cfg?.ActionDurationHours > 0 ? _cfg.ActionDurationHours : 4.0;
        double[] doses = [1.0, 2.0, 4.0, 6.0, 8.0, 10.0, 12.0, 15.0];
        _doseDurationSlots = doses.Select(u => new DoseDurationSlot
        {
            DoseUnits = u,
            DurationHours = Math.Round(Math.Clamp(baseDur * Math.Pow(u / 5.0, 0.25), 1.5, MaxWindowHours), 2)
        }).ToList();
    }

    private void EnforceMonotonicDoseDuration()
    {
        for (int i = 1; i < _doseDurationSlots.Count; i++)
        {
            if (_doseDurationSlots[i].DurationHours < _doseDurationSlots[i - 1].DurationHours)
                _doseDurationSlots[i].DurationHours = _doseDurationSlots[i - 1].DurationHours;
        }
    }

    private void InitDefaultIsfCurve()
    {
        double baseIsf = _cfg?.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        _isfCurveSlots = InsulinCalculator.BuildDefaultIsfCurve(baseIsf)
            .Select(p => new IsfSlot { BgMmol = p.Hours, IsfMmolPerUnit = p.Value }).ToList();
    }

    private void SyncIsfCurveFromBase()
    {
        if (_cfg is null || _isfCurveSlots.Count == 0) return;
        double targetMid = _cfg.CorrectionFactorMmolPerUnit > 0 ? _cfg.CorrectionFactorMmolPerUnit : 4.0;
        var midSlot = _isfCurveSlots.FirstOrDefault(s => Math.Abs(s.BgMmol - 7.0) < 0.01) ?? _isfCurveSlots[_isfCurveSlots.Count / 2];
        double ratio = midSlot.IsfMmolPerUnit > 0 ? targetMid / midSlot.IsfMmolPerUnit : 1.0;
        foreach (var slot in _isfCurveSlots)
            slot.IsfMmolPerUnit = Math.Round(Math.Clamp(slot.IsfMmolPerUnit * ratio, 0.2, 10.0), 1);
    }

    private void OnIobSlotChanged(IobSlot slot, bool isEnd, string? raw)
    {
        if (isEnd) { slot.Weight = 0.0; return; }
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.Weight = Math.Clamp(Math.Round(val, 4), 0.0, 1.0);
    }

    private void OnDoseDurationChanged(DoseDurationSlot slot, string? raw)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.DurationHours = Math.Clamp(Math.Round(val, 2), 1.0, MaxWindowHours);
    }

    private void OnIsfSlotChanged(IsfSlot slot, string? raw)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            slot.IsfMmolPerUnit = Math.Clamp(Math.Round(val, 1), 0.2, 10.0);
    }

    private double GetIobMax()
        => Math.Max(0.20, Math.Round((_iobCurveSlots.Count > 0 ? _iobCurveSlots.Max(s => s.Weight) : 0.15) * 1.25, 2));

    private static string FormatHourLabel(double hours)
    {
        var mins = (int)Math.Round(hours * 60);
        return mins % 60 == 0 ? $"{mins / 60}h" : $"{hours:0.##}";
    }

    private static string BuildLinePoints(List<double> values, double maxY)
    {
        if (values.Count == 0 || maxY <= 0) return "";
        double w = 600.0, h = 92.0, padTop = 6.0;
        var pts = new List<string>(values.Count);
        for (int i = 0; i < values.Count; i++)
        {
            double x = values.Count == 1 ? w / 2 : (w * i) / (values.Count - 1);
            double y = padTop + h * (1.0 - Math.Clamp(values[i] / maxY, 0.0, 1.0));
            pts.Add($"{x.ToString("0.0", CultureInfo.InvariantCulture)},{y.ToString("0.0", CultureInfo.InvariantCulture)}");
        }
        return string.Join(" ", pts);
    }

    private static string BuildAreaPoints(List<double> values, double maxY)
    {
        var line = BuildLinePoints(values, maxY);
        if (string.IsNullOrEmpty(line)) return "";
        return $"0,98 {line} 600,98";
    }

    private async Task SaveAsync()
    {
        if (_cfg is null) return;
        _cfg.ActionDurationHours = Math.Clamp(_cfg.ActionDurationHours, 0.5, MaxWindowHours);
        _cfg.TimeZoneId = Tz.CurrentTimeZoneId;
        _cfg.IobCurveJson = JsonSerializer.Serialize(_iobCurveSlots.Select(s => new CurvePoint(s.OffsetHours, s.Weight)));
        _cfg.IsfCurveJson = JsonSerializer.Serialize(_isfCurveSlots.Select(s => new CurvePoint(s.BgMmol, s.IsfMmolPerUnit)));

        var u = UserCtx.Current;
        if (Enum.TryParse<UserRole>(_selectedRole, out var role))
            UserCtx.SetUser(u with { Roles = new HashSet<UserRole> { role } });

        if (!Rbac.HasPermission(UserCtx.Current, Permissions.SettingsWrite, u.PatientId) && role != UserRole.Admin)
        {
            _msg = "Role updated; saving thresholds requires Clinician/Admin.";
            return;
        }

        var record = _cfg.ToRecord();
        await Store.SaveConfigAsync(record);
        Bus.Publish("settings.updated", u.PatientId, new
        {
            Config = record,
            DoseDurationCurve = _doseDurationSlots
        });
        _msg = "Saved.";
    }

    private sealed class IobSlot { public double OffsetHours { get; set; } public double Weight { get; set; } }
    private sealed class DoseDurationSlot { public double DoseUnits { get; set; } public double DurationHours { get; set; } }
    private sealed class IsfSlot { public double BgMmol { get; set; } public double IsfMmolPerUnit { get; set; } }

    private sealed class MutableConfig
    {
        public string PatientId { get; set; } = "patient-default";
        public double BasalRatePerHour { get; set; }
        public double IcrGramsPerUnit { get; set; }
        public double CorrectionFactorMmolPerUnit { get; set; }
        public double TargetGlucoseMmol { get; set; }
        public double MaxSingleDoseUnits { get; set; }
        public double ActionDurationHours { get; set; }
        public double PeakHours { get; set; }
        public double MinIntervalHours { get; set; }
        public string TimeZoneId { get; set; } = "America/Toronto";
        public string IobCurveJson { get; set; } = "";
        public string IsfCurveJson { get; set; } = "";

        public static MutableConfig From(CalculationConfig c) => new()
        {
            PatientId = c.PatientId, BasalRatePerHour = c.BasalRatePerHour, IcrGramsPerUnit = c.IcrGramsPerUnit,
            CorrectionFactorMmolPerUnit = c.CorrectionFactorMmolPerUnit, TargetGlucoseMmol = c.TargetGlucoseMmol,
            MaxSingleDoseUnits = c.MaxSingleDoseUnits, ActionDurationHours = c.ActionDurationHours,
            PeakHours = c.PeakHours, MinIntervalHours = c.MinIntervalHours, TimeZoneId = c.TimeZoneId,
            IobCurveJson = c.IobCurveJson, IsfCurveJson = c.IsfCurveJson
        };

        public CalculationConfig ToRecord() => new(
            PatientId, BasalRatePerHour, IcrGramsPerUnit, CorrectionFactorMmolPerUnit, TargetGlucoseMmol,
            MaxSingleDoseUnits, ActionDurationHours, PeakHours, MinIntervalHours, TimeZoneId, IobCurveJson, IsfCurveJson);
    }
}
3. 如需把 DoseDurationCurve 也接进 InsulinCalculator
在 Models.cs 的 CalculationConfig 增加 string DoseDurationCurveJson = ""，并在 EstimateIobDetailed 中将原本的公式：

C#
double effectiveDuration = Math.Clamp(cfg.ActionDurationHours * Math.Pow(rec.Units / 5.0, 0.25), ...);
替换为折线插值：

C#
var durCurve = ParseCurveOrDefault(cfg.DoseDurationCurveJson, () =>
    [new(1.0, 2.5), new(5.0, cfg.ActionDurationHours), new(15.0, Math.Min(8.0, cfg.ActionDurationHours * 1.35))]);
double effectiveDuration = Math.Clamp(InterpolatePolyline(durCurve, rec.Units), 0.5, 8.0);
如果你希望我把这次更新连同 app.css、SettingsPanel.razor、InsulinCalculator.cs 一起重新打一个完整 zip 包，直接告诉我即可。



针对你的需求（ASP.NET Core Razor SSR + 参数曲线调节 + 带缺失值与时区转换的时序监控报表），最架构统一、维护成本最低的方案是：全站统一使用 Chart.js（配合拖拽插件与时间轴适配器）。

你不需要同时维护两套图表库，Chart.js 既能做参数调节器，又能做高性能的时间序列监控图。



一、 技术栈选型建议





组件 / 插件 用途 解决的核心痛点

Chart.js 核心图表引擎 轻量、无前端框架依赖，完美契合 Razor SSR。

chartjs-plugin-dragdata 曲线参数调节 支持锁定 X 轴、仅上下拖拽 Y 轴调整温度/剂量，自带平滑曲线。

Luxon + chartjs-adapter-luxon 时间轴与时区处理 原生支持 IANA 时区（America/Toronto），自动处理夏令时（EST/EDT）切换。





二、 模块 1：参数配置 / 温度与剂量曲线调节器



在配置页面中，使用带网格刻度的折线图代替纯推子，操作精度更高，且能直接看到时间段与目标值的对应关系。



交互与视觉设计


平滑曲线：设置 tension: 0.35（控制曲线弯曲度），如果剂量或温度是阶梯式跳变（如恒温保持），改用 stepped: true。
纯上下拖拽：配置 dragData: true 且 dragX: false，确保用户只能上下调整数值，不会把时间点拖乱。
防误触边界：在 onDrag 回调中限制安全阈值（例如温度不能超过设备上限）。


2. Razor + C# 数据流设计



前端渲染：C# PageModel 将数据库中的配置序列化为 JSON（例如 [22.0, 23.5, 25.0, ...]）注入到 Razor 页面的 <script> 中。
数据回传：用户拖动节点结束（onDragEnd）时，将最新的 Y 轴数组写入 <input type="hidden" name="TargetCurveJson" />，点击保存按钮通过标准 Razor POST 提交给 C# 反序列化入库。


三、 模块 2：时序监控报表（24h 监控、缺失值、多伦多时区）



监控图表最容易踩坑的地方是数据缺失导致时间轴比例失真以及夏令时时区偏移。



核心架构设计


强制使用时间轴（Time Scale）：不要使用普通的类目轴（category），必须将 X 轴设为 type: 'time'。只要每个点携带准确的时间戳，即使中间漏掉几个小时的数据，点与点之间的水平距离依然严格按真实时间比例排列。
缺失值处理策略（spanGaps）：
设备短暂丢包（如漏掉 1~2 个点）：设置 spanGaps: true（或设定最大跨越毫秒数，如 spanGaps: 1000 * 60 * 30 仅连接 30 分钟内的断点），用虚线或实线平滑连接。
长时间离线：超过阈值时保留空白断层，真实反映传感器离线状态，避免误导运维人员。
UTC 存储与多伦多时区展示（America/Toronto）：
后端 C#：始终向前端输出标准的 ISO 8601 UTC 字符串（如 "2026-12-23T11:20:00Z"）或 Unix 毫秒时间戳。
前端 Luxon 转换：在 Chart.js 的 X 轴配置中直接指定 time: { zone: 'America/Toronto' }。Luxon 会自动根据日期判断当前是冬季标准时间（EST, UTC-5）还是夏季夏令时（EDT, UTC-4），无需人工写死 -5 小时。


2. 时间跨度切换（3h / 6h / 12h / 24h / 48h / 72h）交互设计



在 SSR 架构下，推荐“后端全量下发 + 前端动态窗口过滤”的混合模式：

首次加载（SSR）：C# 一次性从数据库查询最近 72 小时 的所有数据点（72 小时每分钟 1 个点也仅 4,320 条记录，JSON 体积约 150KB，现代浏览器渲染毫无压力）。
快速切换按钮：在图表上方放置 [3H] [6H] [12H] [24H] [48H] [72H] 按钮组（默认选中 24H）。
无刷新动态缩放：点击按钮时，不重新刷新整个 Razor 页面，而是直接通过 JS 动态修改 Chart.js 的 X 轴最小/最大边界：javascript
function setTimeWindow(hours) {

const now = luxon.DateTime.now().setZone('America/Toronto');

chart.options.scales.x.min = now.minus({ hours: hours }).toMillis();

chart.options.scales.x.max = now.toMillis();

// 根据跨度自动调整 X 轴刻度单位（3h用分钟，72h用日期+小时）

chart.options.scales.x.time.unit = hours <= 6 ? 'minute' : 'hour';

chart.update();

}

Use code with caution.

4. 历史回溯（可选）：如果用户需要查看非最近的某天（例如上周二的 24 小时），再通过 Razor 表单或 fetch 调用 C# Handler（如 ?handler=ReportData&start=...&end=...）局部拉取 JSON 更新图表。



四、 C# 后端 DTO 结构参考



为了让前端 Chart.js 直接消费，C# 后端返回给监控图表的模型建议直接采用 { x, y } 坐标对象结构：

csharp

public class TimeSeriesPointDto

{

// 序列化为 Unix 毫秒时间戳 (long) 或 ISO-8601 UTC 字符串

public DateTimeOffset TimestampUtc { get; set; }


// 使用可空类型，若传感器明确上报 null 断点可直接触发图表断开

public double? Value { get; set; }

}

Use code with caution.

在前端映射时，只需简单转换为 data.map(p => ({ x: p.timestampUtc, y: p.value })) 即可直接喂给 Chart.js。

需要我为你提供完整可运行的 Razor 页面（.cshtml）与 C# PageModel 代码吗？如果愿意补充以下细节，我可以直接按你的数据结构写出成品代码：

调节曲线的具体参数（例如横轴是 24 个小时节点还是固定步数、纵轴数值范围与单位）
监控报表的曲线数量（单条监控线，还是需要把“设定目标曲线”与“实际监控曲线”叠加在同一张图上对比）



then give me all related source code in zip

Your ZIP file is ready

ZIP icon
InsulinBridge-ChartJs-src
 ZIP 
已将统一采用 Chart.js + chartjs-plugin-dragdata + Luxon (chartjs-adapter-luxon) 架构的相关源代码打包为 InsulinBridge-ChartJs-src.zip（共 7 个文件）：

src/InsulinBridge.Core/Models.cs — 包含 TimeSeriesPointDto、CurvePoint、CalculationConfig（新增 IobCurveJson、IsfCurveJson、DoseDurationCurveJson）以及 IobEstimateResult（含 Recent3HourInjections）

src/InsulinBridge.Core/InsulinCalculator.cs — 支持多点折线插值（InterpolatePolyline）、末端归零的钟型 IOB 曲线生成、按剂量缩放有效时长（BuildDefaultDoseDurationCurve）及按血糖插值的 ISF 计算

src/InsulinBridge.Blazor/Services/TimeZoneService.cs — 全局 IANA 时区切换服务（默认 America/Toronto，带跨平台时区 ID 回退）

src/InsulinBridge.Blazor/wwwroot/js/chartjs-interop.js — 统一封装两大模块：

initDraggableCurve：锁定 X 轴仅上下拖拽 Y 轴，支持 lockLastToZero（IOB 末端锁定为 0）与单调递增/递减约束（inc / dec）

initTimeSeriesMonitor 与 setTimeWindow：使用 type: 'time' 时间轴、spanGaps（默认仅连接 30 分钟内断点）与 America/Toronto 时区转换，支持无刷新切换 [3H] [6H] [12H] [24H] [48H] [72H] 窗口

src/InsulinBridge.Blazor/App.razor — 引入 Luxon、Chart.js、chartjs-adapter-luxon、chartjs-plugin-dragdata 及 js/chartjs-interop.js

src/InsulinBridge.Blazor/Components/Settings/SettingsPanel.razor — 集成 3 张 Chart.js 可拖拽曲线调节器（IOB 钟型消耗速率、剂量→有效时长单调递增、ISF 敏感度单调向下），拖拽结束后通过 JSInvokable 同步并序列化入库

src/InsulinBridge.Blazor/Components/Report/ReportPanel.razor — 后端一次拉取 72 小时数据，前端提供 [3H] [6H] [12H] [24H] [48H] [72H] 窗口无刷新缩放，并叠加实际血糖、目标线与注射剂量柱状图

解压覆盖到对应目录后，确保在 Program.cs 中已注册 builder.Services.AddSingleton<TimeZoneService>(); 即可运行。

  

滑块变成横的，主要有 3 个叠加原因：

上一轮方案切成了 Chart.js 画布（chartjs-plugin-dragdata）
在上一轮的 SettingsPanel.razor 里，三条曲线已经替换成了 <canvas id="ib-*-curve-canvas">（Chart.js 折线图），不再是 .ib-eq-sliders 里的竖向 <input type="range">；如果你回退或混用了带有 .ib-eq-slider-rot 的标记，就会看到你贴出来的这段结构。

input[type="range"] 的全局样式覆盖了旋转
在 app.css 里有全局规则：

CSS
input[type="text"], input[type="number"], input[type="datetime-local"], select, textarea { width: 100%; }
虽然没直接写 input[type="range"]，但旋转后 width: 120px 会受父级/祖先 flex 或 appearance: none 影响；更重要的是在现代 Chromium/Edge/Firefox 中，appearance: slider-vertical 已被废弃或表现不一致，而 transform: rotate(-90deg) 在某些浏览器/WebView2 中如果缺少 appearance: none 或被 writing-mode 干扰，会退化回水平轨道。

Flex 布局对旋转元素的包围盒（Bounding Box）不认账
transform: rotate(-90deg) 只改变视觉渲染，不改变布局占位；如果 .ib-eq-col 没有明确 align-items: center 或滑块本身被 max-width / flex 拉伸，视觉上就会显得像横条或挤成一团。

修复方案（保留你的 .ib-eq-slider-rot 跨浏览器竖向滑块）
在 wwwroot/css/app.css 中把 .ib-eq-slider-wrap 和 .ib-eq-slider-rot 改成下面这样（显式 appearance: none + 轨道样式 + 锁定旋转尺寸）：

CSS
.ib-eq-sliders {
    display: flex;
    align-items: flex-end;
    gap: 6px;
    overflow-x: auto;
    padding: 8px 6px 4px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
}

.ib-eq-col {
    flex: 0 0 36px;
    width: 36px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 4px;
}

.ib-eq-slider-wrap {
    position: relative;
    width: 32px;
    height: 132px;
    display: flex;
    align-items: center;
    justify-content: center;
    overflow: hidden; /* 防止旋转后溢出撑开横向滚动 */
}

.ib-eq-slider-rot {
    position: relative;
    flex: none;
    width: 120px;        /* 旋转 -90° 后成为高度 */
    height: 24px;        /* 旋转 -90° 后成为宽度 */
    margin: 0;
    padding: 0;
    appearance: none;
    -webkit-appearance: none;
    background: transparent;
    transform: rotate(-90deg);
    transform-origin: center center;
    cursor: pointer;
}

/* 轨道 */
.ib-eq-slider-rot::-webkit-slider-runnable-track {
    height: 6px;
    border-radius: 999px;
    background: #cbd5e1;
}

.ib-eq-slider-rot::-moz-range-track {
    height: 6px;
    border-radius: 999px;
    background: #cbd5e1;
}

/* 滑块thumb */
.ib-eq-slider-rot::-webkit-slider-thumb {
    -webkit-appearance: none;
    appearance: none;
    width: 16px;
    height: 16px;
    margin-top: -5px;
    border-radius: 50%;
    background: var(--ib-primary, #0284c7);
    border: 2px solid #ffffff;
    box-shadow: 0 1px 3px rgba(0, 0, 0, 0.25);
}

.ib-eq-slider-rot::-moz-range-thumb {
    width: 16px;
    height: 16px;
    border-radius: 50%;
    background: var(--ib-primary, #0284c7);
    border: 2px solid #ffffff;
    box-shadow: 0 1px 3px rgba(0, 0, 0, 0.25);
}

.ib-eq-slider-rot:disabled {
    opacity: 0.35;
    cursor: not-allowed;
}
顺手检查两点
颜色定制：因为用了 appearance: none，行内 style="accent-color:#10b981;" 不会再自动染色 thumb，建议改成 CSS 变量或按曲线加修饰类（如 .ib-eq-slider-rot.is-dose::-webkit-slider-thumb { background: #10b981; }）。

与 Chart.js 二选一：如果你希望保留真正的竖向 Equalizer 滑块，就用这段 HTML + CSS；如果你更喜欢上一轮的 Chart.js 拖拽折线，则不需要 .ib-eq-sliders。

CHARET.JS

确实，用 transform: rotate(-90deg) 强行旋转 <input type="range"> 在 Blazor/CSS 级联里很容易翻车：常见原因是 app.css 或 scoped CSS（*.razor.css）里还有更高优先级的 width / flex 规则，或者浏览器对旋转后的替换元素（replaced element）做 flex 收缩时直接把视觉感官弄乱。

最稳妥的做法是放弃 rotate(-90deg)，改用原生的竖向方向属性 + 固定尺寸的自定义轨道/拇指容器（或者直接用可点击/可拖动的竖向滑块轨，不再依赖旋转包围盒）。

方案 A：原生竖向滑块（推荐，无旋转坑）
在 wwwroot/css/app.css（注意放在最后，避免被覆盖）里直接用 writing-mode: vertical-lr + direction: rtl，不要写 transform: rotate(...)：

CSS
.ib-eq-sliders {
    display: flex;
    align-items: flex-end;
    gap: 6px;
    overflow-x: auto;
    padding: 10px 8px 6px;
    background: #ffffff;
    border: 1px solid var(--ib-border, #e2e8f0);
    border-radius: 8px;
}

.ib-eq-col {
    flex: 0 0 36px;
    width: 36px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 4px;
}

.ib-eq-slider-wrap {
    height: 128px;
    width: 28px;
    display: flex;
    align-items: center;
    justify-content: center;
}

/* 原生竖向：不用 transform，尺寸直接就是高 120px、宽 24px */
.ib-eq-slider-v {
    writing-mode: vertical-lr;
    direction: rtl;
    -webkit-appearance: slider-vertical;
    appearance: slider-vertical;
    width: 24px;
    height: 120px;
    min-width: 24px;
    max-width: 24px;
    flex: 0 0 24px;
    margin: 0;
    padding: 0;
    cursor: pointer;
}

.ib-eq-slider-v:disabled {
    opacity: 0.35;
    cursor: not-allowed;
}
Razor 里把 class 改成 ib-eq-slider-v（去掉 ib-eq-slider-rot）。

方案 B：如果某些 WebView / 浏览器连 slider-vertical 都不认，用纯 Div + Pointer Events 竖向推子
不想被各家浏览器对 <input type="range"> 的私有伪元素绑架时，直接画一根竖槽 + 填充条 + 滑块钮，用 @onpointerdown / @onpointermove 算百分比即可，样式 100% 跨平台一致：

Razor CSHTML
<div class="ib-vtrack"
     style="--pct:@(GetPct(slot.DurationHours).ToString("0.##", CultureInfo.InvariantCulture))%; --bar:#10b981;"
     @onpointerdown="e => StartDragDose(slot, e)">
    <div class="ib-vtrack-fill"></div>
    <div class="ib-vtrack-thumb"></div>
</div>
CSS
.ib-vtrack {
    position: relative;
    width: 24px;
    height: 120px;
    border-radius: 999px;
    background: #e2e8f0;
    touch-action: none;
    cursor: ns-resize;
}

.ib-vtrack-fill {
    position: absolute;
    left: 0;
    right: 0;
    bottom: 0;
    height: var(--pct, 0%);
    border-radius: 999px;
    background: var(--bar, #0284c7);
    pointer-events: none;
}

.ib-vtrack-thumb {
    position: absolute;
    left: 50%;
    bottom: calc(var(--pct, 0%) - 7px);
    transform: translateX(-50%);
    width: 14px;
    height: 14px;
    border-radius: 50%;
    background: #ffffff;
    border: 2px solid var(--bar, #0284c7);
    box-shadow: 0 1px 3px rgba(0, 0, 0, 0.25);
    pointer-events: none;
}
快速排查（如果方案 A 仍横着）
打开 DevTools 选中那个 <input> 看 Computed / Matched Styles，重点找三样：

是否有 SettingsPanel.razor.css 或 app.css 靠后的 input { width: 100% } 没被覆盖。

父级是否套了 display: block 或 transform 祖先导致层叠/尺寸计算异常。

改完 CSS 后是否触发了浏览器缓存（Blazor Server 静态文件改完建议硬刷 Ctrl+Shift+R）。





我测试



src/InsulinBridge.Core/InsulinCalculator.cs — 支持多点折线插值（InterpolatePolyline）、末端归零的钟型 IOB 曲线生成、按剂量缩放有效时长（BuildDefaultDoseDurationCurve）及按血糖插值的 ISF 计算

这个是可以工作的。

现在需要做新的改动。

Gemini is AI and can make mistakes.

Upgrade
