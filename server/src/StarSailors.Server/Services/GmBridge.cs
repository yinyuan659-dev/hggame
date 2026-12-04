using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Npgsql;
using StarSailors.Database;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;
using SharedMaintenanceMessage = StarSailors.Shared.Packets.Res.MaintenanceMessage;

namespace StarSailors.Server.Services;

/// <summary>
/// 游戏服 ← GM 后台 的只读桥接：读取 GM 后台写入共享库的运营标记（封号/维护/公告/配置）。
///
/// 设计要点：
/// - GM 表（ban_record / gm_server_setting / announcement / gm_gacha_rate / gm_game_const / gm_shop_product）
///   归 GM 后台所有、由 GM 后台建表；游戏服只读。为避免把这些表纳入游戏服的 EF 迁移（否则会争夺建表职责），
///   这里一律用原始 SQL 读取，并对“表尚不存在”(GM 后台还没启动) 等异常做降级：返回安全默认值，不影响登录主流程。
/// - account.IsBlocked 属于游戏表，直接用 EF 读。
/// 作用域服务（与 GameDbContext 同生命周期）。
/// </summary>
public sealed class GmBridge
{
    private readonly GameDbContext _db;
    private readonly ILogger<GmBridge> _log;
    private readonly string _connStr;

    public GmBridge(GameDbContext db, ILogger<GmBridge> log)
    {
        _db = db;
        _log = log;
        _connStr = db.Database.GetConnectionString();
    }

    // ---------------- 封号 ----------------

    /// <summary>
    /// 账号是否处于封禁中。先看游戏表 account.IsBlocked；为真时再核对 ban_record 是否仍有生效中的封禁
    /// （未解封且未到期），从而即便 GM 后台的到期任务未运行，过期封禁也不会误拦。
    /// ban_record 不存在或读取失败时，以 account.IsBlocked 为准（安全起见按封禁处理）。
    /// </summary>
    public async Task<bool> IsAccountBannedAsync(long accountUid, CancellationToken ct = default)
    {
        var acc = await _db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.AccountUID == accountUid, ct);
        if (acc == null || !acc.IsBlocked) return false;

        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT COUNT(*) FROM ban_record " +
                "WHERE \"AccountUID\" = @acc AND \"IsLifted\" = false " +
                "AND (\"EndAt\" IS NULL OR \"EndAt\" > @now)";
            cmd.Parameters.AddWithValue("acc", accountUid);
            cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
            var n = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct) ?? 0L);
            return n > 0;
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取 ban_record 失败（表可能尚未建），按 account.IsBlocked={Blocked} 处理：{Msg}",
                acc.IsBlocked, ex.Message);
            return true; // IsBlocked 已为真
        }
    }

    // ---------------- 维护模式 ----------------

    /// <summary>读取 GM 维护配置（gm_server_setting，Key='maintenance'）。表不存在或无记录时返回“未维护”。</summary>
    public async Task<MaintenanceInfo> GetMaintenanceAsync(CancellationToken ct = default)
    {
        string value = null;
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT \"Value\" FROM gm_server_setting WHERE \"Key\" = 'maintenance' LIMIT 1";
            value = (await cmd.ExecuteScalarAsync(ct)) as string;
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取维护配置失败（gm_server_setting 可能尚未建），按未维护处理：{Msg}", ex.Message);
            return MaintenanceInfo.None;
        }

        if (string.IsNullOrWhiteSpace(value)) return MaintenanceInfo.None;

        MaintenanceConfigDto cfg;
        try
        {
            cfg = JsonConvert.DeserializeObject<MaintenanceConfigDto>(value) ?? new MaintenanceConfigDto();
        }
        catch (JsonException)
        {
            return MaintenanceInfo.None;
        }

        var now = DateTime.UtcNow;
        bool active = cfg.Enabled
            && (cfg.StartAt == null || cfg.StartAt.Value.ToUniversalTime() <= now)
            && (cfg.EndAt == null || cfg.EndAt.Value.ToUniversalTime() > now);

        return new MaintenanceInfo
        {
            IsActive = active,
            ActionType = cfg.ActionType,
            EndAt = cfg.EndAt,
            Message = ToSharedMessage(cfg.Message),
        };
    }

    // ---------------- 公告 ----------------

    /// <summary>
    /// 读取当前生效的公告（announcement 表：IsPublished 且当前时间落在 [StartAt, EndAt) 内），
    /// 按 Priority 倒序。表不存在时返回空列表。供需要下发公告的接口使用。
    /// </summary>
    public async Task<List<AnnouncementInfo>> GetActiveAnnouncementsAsync(CancellationToken ct = default)
    {
        var list = new List<AnnouncementInfo>();
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT \"Id\", \"Type\", \"TitleJson\", \"ContentJson\", \"StartAt\", \"EndAt\", \"Priority\" " +
                "FROM announcement " +
                "WHERE \"IsPublished\" = true AND \"StartAt\" <= @now AND (\"EndAt\" IS NULL OR \"EndAt\" > @now) " +
                "ORDER BY \"Priority\" DESC, \"StartAt\" DESC";
            cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new AnnouncementInfo
                {
                    Id = reader.GetInt64(0),
                    Type = reader.IsDBNull(1) ? "Notice" : reader.GetString(1),
                    Title = ToSharedMessage(SafeParseLocalized(reader.IsDBNull(2) ? null : reader.GetString(2))),
                    Content = ToSharedMessage(SafeParseLocalized(reader.IsDBNull(3) ? null : reader.GetString(3))),
                    StartAt = reader.GetDateTime(4),
                    EndAt = reader.IsDBNull(5) ? (DateTime?)null : reader.GetDateTime(5),
                    Priority = reader.GetInt32(6),
                });
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取公告失败（announcement 可能尚未建）：{Msg}", ex.Message);
        }
        return list;
    }

    // ---------------- 抽卡配置 ----------------

    /// <summary>
    /// 读取某卡池的概率配置（gm_gacha_rate）。返回 (单抽列表, 十连列表)，元素为客户端 GachaRate 模型。
    /// 表不存在或无该卡池配置时返回两个空列表（由调用方决定回退行为）。
    /// </summary>
    public async Task<(List<GachaRate> Once, List<GachaRate> Tenth)> GetGachaRatesAsync(uint gachaTid, CancellationToken ct = default)
    {
        var once = new List<GachaRate>();
        var tenth = new List<GachaRate>();
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT \"CountType\", \"RewardType\", \"QualityValue\", \"Rate\" " +
                "FROM gm_gacha_rate WHERE \"GachaTID\" = @tid";
            cmd.Parameters.AddWithValue("tid", (int)gachaTid);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var countType = reader.IsDBNull(0) ? "ONCE" : reader.GetString(0);
                var rewardTypeStr = reader.IsDBNull(1) ? "CHARACTER" : reader.GetString(1);
                var quality = (uint)reader.GetInt32(2);
                var rate = reader.GetInt32(3); // 万分比

                var item = new GachaRate
                {
                    TID = gachaTid,
                    GachaRewardType = ParseRewardType(rewardTypeStr),
                    QualityValue = quality,
                    Rate = rate / 10000.0,
                };
                if (string.Equals(countType, "TENTH", StringComparison.OrdinalIgnoreCase)) tenth.Add(item);
                else once.Add(item);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取抽卡概率失败（gm_gacha_rate 可能尚未建）：{Msg}", ex.Message);
        }
        return (once, tenth);
    }

    // ---------------- 游戏常量 ----------------

    /// <summary>读取 GM 维护的游戏常量（gm_game_const）。返回 Key → (Value1,Value2,Value3)。表不存在时返回空字典。</summary>
    public async Task<Dictionary<string, (long V1, long V2, long V3)>> GetGameConstsAsync(CancellationToken ct = default)
    {
        var map = new Dictionary<string, (long, long, long)>(StringComparer.Ordinal);
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT \"Key\", \"Value1\", \"Value2\", \"Value3\" FROM gm_game_const";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                map[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取游戏常量失败（gm_game_const 可能尚未建）：{Msg}", ex.Message);
        }
        return map;
    }

    // ---------------- helpers ----------------

    private static TGachaRewardType ParseRewardType(string s)
        => Enum.TryParse<TGachaRewardType>(s, true, out var v) ? v : TGachaRewardType.CHARACTER;

    private static LocalizedTextDto SafeParseLocalized(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new LocalizedTextDto();
        try { return JsonConvert.DeserializeObject<LocalizedTextDto>(json) ?? new LocalizedTextDto(); }
        catch (JsonException) { return new LocalizedTextDto(); }
    }

    private static SharedMaintenanceMessage ToSharedMessage(LocalizedTextDto t)
    {
        t ??= new LocalizedTextDto();
        return new SharedMaintenanceMessage
        {
            KoKR = t.KoKR, EnUS = t.EnUS, JaJP = t.JaJP, ZhCN = t.ZhCN,
            ZhTW = t.ZhTW, IdID = t.IdID, ViVN = t.ViVN, ThTH = t.ThTH,
        };
    }

    // GM 后台写入的 JSON 结构（PascalCase，与 MaintenanceService.MaintenanceConfig 对应）。
    private sealed class MaintenanceConfigDto
    {
        public bool Enabled { get; set; }
        public DateTime? StartAt { get; set; }
        public DateTime? EndAt { get; set; }
        public LocalizedTextDto Message { get; set; } = new();
        public int ActionType { get; set; } = 1;
    }

    private sealed class LocalizedTextDto
    {
        public string KoKR { get; set; } = "";
        public string EnUS { get; set; } = "";
        public string JaJP { get; set; } = "";
        public string ZhCN { get; set; } = "";
        public string ZhTW { get; set; } = "";
        public string IdID { get; set; } = "";
        public string ViVN { get; set; } = "";
        public string ThTH { get; set; } = "";
    }
}

/// <summary>维护状态（从 GM 配置解析而来）。</summary>
public sealed class MaintenanceInfo
{
    public bool IsActive { get; set; }
    public int ActionType { get; set; }
    public DateTime? EndAt { get; set; }
    public SharedMaintenanceMessage Message { get; set; } = new();

    public static readonly MaintenanceInfo None = new() { IsActive = false, ActionType = 0 };
}

/// <summary>公告（从 announcement 表解析而来）。</summary>
public sealed class AnnouncementInfo
{
    public long Id { get; set; }
    public string Type { get; set; } = "Notice";
    public SharedMaintenanceMessage Title { get; set; } = new();
    public SharedMaintenanceMessage Content { get; set; } = new();
    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int Priority { get; set; }
}
