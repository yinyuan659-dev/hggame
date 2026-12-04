using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Services;

/// <summary>8 种语言的文本，字段与客户端 MaintenanceMessage 一致。</summary>
public sealed class LocalizedText
{
    public string KoKR { get; set; } = "";
    public string EnUS { get; set; } = "";
    public string JaJP { get; set; } = "";
    public string ZhCN { get; set; } = "";
    public string ZhTW { get; set; } = "";
    public string IdID { get; set; } = "";
    public string ViVN { get; set; } = "";
    public string ThTH { get; set; } = "";

    private IEnumerable<string?> Values()
    {
        yield return KoKR;
        yield return EnUS;
        yield return JaJP;
        yield return ZhCN;
        yield return ZhTW;
        yield return IdID;
        yield return ViVN;
        yield return ThTH;
    }

    public int FilledCount() => Values().Count(v => !string.IsNullOrWhiteSpace(v));

    public int MaxLength() => Values().Max(v => v?.Length ?? 0);

    /// <summary>去掉首尾空白，并把 null（请求里传了 null）规整成空串。</summary>
    public LocalizedText Normalized() => new()
    {
        KoKR = (KoKR ?? "").Trim(),
        EnUS = (EnUS ?? "").Trim(),
        JaJP = (JaJP ?? "").Trim(),
        ZhCN = (ZhCN ?? "").Trim(),
        ZhTW = (ZhTW ?? "").Trim(),
        IdID = (IdID ?? "").Trim(),
        ViVN = (ViVN ?? "").Trim(),
        ThTH = (ThTH ?? "").Trim(),
    };

    /// <summary>列表里展示用：优先简中，其次英文，再取任意已填语言。</summary>
    public string Pick()
    {
        if (!string.IsNullOrWhiteSpace(ZhCN)) return ZhCN;
        if (!string.IsNullOrWhiteSpace(EnUS)) return EnUS;
        return Values().FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
    }
}

/// <summary>
/// 维护模式配置，以 JSON 存在 gm_server_setting（Key = "maintenance"）的 Value 里，游戏服读取：
/// Enabled 且当前时间在 [StartAt, EndAt) 内（两端为 null 表示不限）时，对玩家返回 PROGRESS_MAINTENANCE。
/// </summary>
public sealed class MaintenanceConfig
{
    public bool Enabled { get; set; }
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public LocalizedText Message { get; set; } = new();

    /// <summary>EMaintenanceActionType：0 NONE / 1 TITLE_INTRO / 2 LOBBY / 3 GAME_EXIT。</summary>
    public int ActionType { get; set; } = 1;

    public bool IsActiveAt(DateTime utcNow)
        => Enabled && (StartAt is null || StartAt <= utcNow) && (EndAt is null || EndAt > utcNow);
}

public sealed class MaintenanceService
{
    public const string SettingKey = "maintenance";

    private readonly GmDbContext _db;

    public MaintenanceService(GmDbContext db)
    {
        _db = db;
    }

    public async Task<(MaintenanceConfig Config, ServerSetting? Row)> GetAsync(CancellationToken ct)
    {
        var row = await _db.ServerSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        var config = JsonText.Deserialize(row?.Value, new MaintenanceConfig());
        config.Message ??= new LocalizedText();
        return (config, row);
    }

    public async Task<bool> IsActiveAsync(CancellationToken ct)
    {
        var (config, _) = await GetAsync(ct);
        return config.IsActiveAt(DateTime.UtcNow);
    }

    /// <summary>写入配置（不提交，由调用方 SaveChanges）。</summary>
    public async Task<ServerSetting> SetAsync(MaintenanceConfig config, string updatedBy, CancellationToken ct)
    {
        var row = await _db.ServerSettings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (row is null)
        {
            row = new ServerSetting { Key = SettingKey };
            _db.ServerSettings.Add(row);
        }
        row.Value = JsonText.Serialize(config);
        row.UpdatedBy = updatedBy;
        row.UpdatedAt = DateTime.UtcNow;
        return row;
    }
}
