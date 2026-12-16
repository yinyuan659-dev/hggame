using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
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
/// - GM 表（ban_record / gm_server_setting / announcement / gm_gacha_banner / gm_gacha_rate / gm_game_const / gm_shop_product）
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

    /// <summary>
    /// 读取卡池的运营配置（gm_gacha_banner）。<paramref name="gachaTid"/> 为 null 时取全部卡池。
    /// 表不存在或读取失败时返回空列表（调用方按“卡池不存在”处理）。
    /// </summary>
    public async Task<List<GachaBannerConfig>> GetGachaBannersAsync(int? gachaTid = null, CancellationToken ct = default)
    {
        var list = new List<GachaBannerConfig>();
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT \"GachaTID\", \"UseCurrencyType\", \"UseItemTID\", \"UseItemCount\", \"UseDiamondCount\", " +
                "\"PityGachaPoint\", \"MaxGachaCount\", \"StartAt\", \"EndAt\", \"IsEnabled\" " +
                "FROM gm_gacha_banner" + (gachaTid.HasValue ? " WHERE \"GachaTID\" = @tid" : "") +
                " ORDER BY \"SortOrder\", \"GachaTID\"";
            if (gachaTid.HasValue) cmd.Parameters.AddWithValue("tid", gachaTid.Value);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new GachaBannerConfig
                {
                    GachaTID = reader.GetInt32(0),
                    UseCurrencyType = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    UseItemTID = reader.GetInt32(2),
                    UseItemCount = reader.GetInt32(3),
                    UseDiamondCount = reader.GetInt32(4),
                    PityGachaPoint = reader.GetInt32(5),
                    MaxGachaCount = reader.GetInt32(6),
                    StartAt = reader.IsDBNull(7) ? (DateTime?)null : reader.GetDateTime(7).ToUniversalTime(),
                    EndAt = reader.IsDBNull(8) ? (DateTime?)null : reader.GetDateTime(8).ToUniversalTime(),
                    IsEnabled = reader.GetBoolean(9),
                });
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取卡池配置失败（gm_gacha_banner 可能尚未建）：{Msg}", ex.Message);
        }
        return list;
    }

    /// <summary>
    /// 读取某卡池的概率行（gm_gacha_rate），带 UP 概率，供抽卡掷骰用。
    /// 表不存在或读取失败时返回空列表。
    /// </summary>
    public async Task<List<GachaRateConfig>> GetGachaRateRowsAsync(int gachaTid, CancellationToken ct = default)
    {
        var list = new List<GachaRateConfig>();
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT \"CountType\", \"RewardType\", \"QualityValue\", \"Rate\", \"PickUpRate\" " +
                "FROM gm_gacha_rate WHERE \"GachaTID\" = @tid ORDER BY \"Id\"";
            cmd.Parameters.AddWithValue("tid", gachaTid);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new GachaRateConfig
                {
                    CountType = reader.IsDBNull(0) ? "ONCE" : reader.GetString(0),
                    RewardType = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    QualityValue = reader.GetInt32(2),
                    Rate = reader.GetInt32(3),
                    PickUpRate = reader.GetInt32(4),
                });
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取抽卡概率失败（gm_gacha_rate 可能尚未建）：{Msg}", ex.Message);
        }
        return list;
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

    // ---------------- 商店配置 ----------------

    /// <summary>
    /// 读取指定商品的配置（gm_shop_product，只含游戏内货币购买的商品）。返回 ProductID → 配置；
    /// 表不存在、读取失败或商品不在表里时，结果里就没有该 ID（调用方按“商品不存在”处理）。
    /// </summary>
    public async Task<Dictionary<int, ShopProductConfig>> GetShopProductsAsync(
        IReadOnlyCollection<int> productIds, CancellationToken ct = default)
    {
        var map = new Dictionary<int, ShopProductConfig>();
        if (productIds == null || productIds.Count == 0) return map;
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT \"ProductID\", \"ShopID\", \"ProductType\", \"RewardID\", \"RewardCount\", \"PriceItemID\", " +
                "\"PriceItemCount\", \"ProductCount\", \"IsSoldOut\", \"StartDate\", \"EndDate\", \"EnablePurchase\" " +
                "FROM gm_shop_product WHERE \"ProductID\" = ANY(@ids)";
            cmd.Parameters.AddWithValue("ids", productIds.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var p = new ShopProductConfig
                {
                    ProductID = reader.GetInt32(0),
                    ShopID = reader.GetInt32(1),
                    ProductType = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    RewardID = reader.GetInt32(3),
                    RewardCount = reader.GetInt32(4),
                    PriceItemID = reader.GetInt32(5),
                    PriceItemCount = reader.GetInt32(6),
                    ProductCount = reader.GetInt32(7),
                    IsSoldOut = reader.GetBoolean(8),
                    StartDate = reader.IsDBNull(9) ? (DateTime?)null : reader.GetDateTime(9).ToUniversalTime(),
                    EndDate = reader.IsDBNull(10) ? (DateTime?)null : reader.GetDateTime(10).ToUniversalTime(),
                    EnablePurchase = reader.GetBoolean(11),
                };
                map[p.ProductID] = p;
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取商店商品失败（gm_shop_product 可能尚未建）：{Msg}", ex.Message);
        }
        return map;
    }

    // ---------------- 客户端数值表（gm_table_row） ----------------

    /// <summary>
    /// 按某个数值字段取客户端数值表的行（gm_table_row，由 tools/import_tabledata.py 导入的整行 JSON）。
    /// 例：<c>GetTableRowsAsync("TItem", "ID", ids)</c>、<c>GetTableRowsAsync("TReward", "GroupID", groupIds)</c>。
    /// 表不存在或读取失败时返回空列表。
    /// </summary>
    public async Task<List<JObject>> GetTableRowsAsync(
        string tableName, string keyField, IReadOnlyCollection<long> keys, CancellationToken ct = default)
    {
        var rows = new List<JObject>();
        if (keys == null || keys.Count == 0) return rows;
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT data_json::text FROM gm_table_row " +
                "WHERE table_name = @table AND (data_json->>@key)::bigint = ANY(@keys) ORDER BY row_index";
            cmd.Parameters.AddWithValue("table", tableName);
            cmd.Parameters.AddWithValue("key", keyField);
            cmd.Parameters.AddWithValue("keys", keys.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(JObject.Parse(reader.GetString(0)));
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取数值表 {Table} 失败（gm_table_row 可能尚未导入）：{Msg}", tableName, ex.Message);
        }
        return rows;
    }

    /// <summary>取客户端数值表的全部行（只用于行数很少的表）。表不存在或读取失败时返回空列表。</summary>
    public async Task<List<JObject>> GetAllTableRowsAsync(string tableName, CancellationToken ct = default)
    {
        var rows = new List<JObject>();
        try
        {
            await using var conn = new NpgsqlConnection(_connStr);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT data_json::text FROM gm_table_row WHERE table_name = @table ORDER BY row_index";
            cmd.Parameters.AddWithValue("table", tableName);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(JObject.Parse(reader.GetString(0)));
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("读取数值表 {Table} 失败（gm_table_row 可能尚未导入）：{Msg}", tableName, ex.Message);
        }
        return rows;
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

/// <summary>商店商品配置（gm_shop_product 的一行）。</summary>
public sealed class ShopProductConfig
{
    public int ProductID { get; set; }
    public int ShopID { get; set; }

    /// <summary>TProductType 名：ITEM / REWARD / CHARACTERCOSTUME。</summary>
    public string ProductType { get; set; } = "";

    /// <summary>ITEM 时是 TItem.ID，REWARD 时是 TReward.GroupID。</summary>
    public int RewardID { get; set; }
    public int RewardCount { get; set; }

    /// <summary>价格货币的道具 TID；免费商品为 0。</summary>
    public int PriceItemID { get; set; }

    /// <summary>实付单价（已是折后价，折扣率只用于客户端显示原价）。</summary>
    public int PriceItemCount { get; set; }

    /// <summary>每个重置周期的限购次数，0 = 不限。</summary>
    public int ProductCount { get; set; }

    public bool IsSoldOut { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool EnablePurchase { get; set; }
}

/// <summary>卡池的运营配置（gm_gacha_banner 的一行）：开关、档期、单抽价格、次数上限。</summary>
public sealed class GachaBannerConfig
{
    public int GachaTID { get; set; }

    /// <summary>ITEM = 只能用道具抽；ALL = 道具或钻石都可以。</summary>
    public string UseCurrencyType { get; set; } = "";

    /// <summary>抽卡道具的 TID 和单抽消耗的个数。</summary>
    public int UseItemTID { get; set; }
    public int UseItemCount { get; set; }

    /// <summary>单抽消耗的钻石数。</summary>
    public int UseDiamondCount { get; set; }

    /// <summary>兑换保底奖励需要的点数；0 = 这个卡池不累计点数。</summary>
    public int PityGachaPoint { get; set; }

    /// <summary>累计可抽的次数上限，0 = 不限。</summary>
    public int MaxGachaCount { get; set; }

    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public bool IsEnabled { get; set; }
}

/// <summary>卡池概率（gm_gacha_rate 的一行）。同一卡池同一 CountType 的 Rate 合计应为 10000。</summary>
public sealed class GachaRateConfig
{
    /// <summary>ONCE = 普通抽；TENTH = 十连里的保底位。</summary>
    public string CountType { get; set; } = "ONCE";

    /// <summary>CHARACTER / MEMORYPIECE。</summary>
    public string RewardType { get; set; } = "";
    public int QualityValue { get; set; }

    /// <summary>抽到这个品质的概率（万分比）。</summary>
    public int Rate { get; set; }

    /// <summary>抽到这个品质后，是 UP 奖品的概率（万分比）；0 = 该品质没有 UP。</summary>
    public int PickUpRate { get; set; }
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
