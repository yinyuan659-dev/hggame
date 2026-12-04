using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

// ------------------------------------------------------------------ DTO

public sealed record GameTableInfoDto(string Name, int ColumnCount, bool IsStringTable, int RowCount);

public sealed record GameTableSchemaDto(string Name, IReadOnlyList<string> Columns, int RowCount);

public sealed record GameTableRowDto(long Id, string RowKey, JsonElement Data);

public sealed class TableRowQuery : PageQuery
{
    public string? Keyword { get; set; }
}

public sealed record ImportResultDto(int Imported, int ConstantsUpdated);

public sealed record GameConstDto(string Key, long Value1, long Value2, long Value3, string Description, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static GameConstDto From(GameConstEntry e) => new(e.Key, e.Value1, e.Value2, e.Value3, e.Description, e.UpdatedBy, e.UpdatedAt);
}

public sealed class UpdateGameConstRequest
{
    // 客户端 TGameConst 的 Value1/2/3 是 uint
    [Range(0, uint.MaxValue, ErrorMessage = "Value1 必须在 0 到 4294967295 之间")]
    public long Value1 { get; set; }

    [Range(0, uint.MaxValue, ErrorMessage = "Value2 必须在 0 到 4294967295 之间")]
    public long Value2 { get; set; }

    [Range(0, uint.MaxValue, ErrorMessage = "Value3 必须在 0 到 4294967295 之间")]
    public long Value3 { get; set; }

    [StringLength(200, ErrorMessage = "说明最多 200 个字符")]
    public string? Description { get; set; }
}

public sealed class GachaRateDto
{
    /// <summary>ONCE / TENTH。</summary>
    public string CountType { get; set; } = "";

    /// <summary>CHARACTER / MEMORYPIECE。</summary>
    public string RewardType { get; set; } = "";

    public int QualityValue { get; set; }

    /// <summary>万分比。</summary>
    public int Rate { get; set; }

    /// <summary>万分比。</summary>
    public int PickUpRate { get; set; }
}

public sealed class GachaBannerRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "卡池 TID 必须是正整数")]
    public int GachaTid { get; set; }

    [Required(ErrorMessage = "请输入卡池名称")]
    [StringLength(60, ErrorMessage = "卡池名称最多 60 个字符")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "请选择卡池类型")]
    public string GachaType { get; set; } = "";

    [Required(ErrorMessage = "请选择消耗方式")]
    public string UseCurrencyType { get; set; } = "";

    [Range(0, int.MaxValue, ErrorMessage = "抽卡券道具 TID 不能为负数")]
    public int UseItemTid { get; set; }

    [Range(0, 9999, ErrorMessage = "单抽消耗券数必须在 0 到 9999 之间")]
    public int UseItemCount { get; set; }

    [Range(0, 999_999, ErrorMessage = "单抽消耗钻石必须在 0 到 999999 之间")]
    public int UseDiamondCount { get; set; }

    [Range(0, 9999, ErrorMessage = "保底抽数必须在 0 到 9999 之间")]
    public int PityGachaPoint { get; set; }

    [Range(0, 999_999, ErrorMessage = "最大抽取次数必须在 0 到 999999 之间")]
    public int MaxGachaCount { get; set; }

    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public bool IsEnabled { get; set; }

    [Range(0, 999_999, ErrorMessage = "排序必须在 0 到 999999 之间")]
    public int SortOrder { get; set; }

    public List<GachaRateDto> Rates { get; set; } = new();
}

public sealed record GachaBannerDto(
    int GachaTid,
    string Name,
    string GachaType,
    string UseCurrencyType,
    int UseItemTid,
    int UseItemCount,
    int UseDiamondCount,
    int PityGachaPoint,
    int MaxGachaCount,
    DateTime? StartAt,
    DateTime? EndAt,
    bool IsEnabled,
    int SortOrder,
    DateTime UpdatedAt,
    List<GachaRateDto> Rates);

// ----------------------------------------------------------- Controller

/// <summary>游戏配置：数值表查看/导入、游戏常量（TGameConst）、抽卡概率、角色目录。</summary>
[Route("api/game-config")]
public sealed class GameConfigController : ApiControllerBase
{
    public const int RateTotal = 10000;
    private const int ImportBatchSize = 1000;
    private const int MaxImportRows = 500_000;

    private static readonly string[] GachaTypes = { "NORMAL", "PICKUP", "STEP", "ALWAYS", "ROTATION" };
    private static readonly string[] GachaCurrencyTypes = { "ITEM", "ALL" };
    private static readonly string[] GachaRewardTypes = { "CHARACTER", "MEMORYPIECE" };
    private static readonly string[] GachaCountTypes = { "ONCE", "TENTH" };

    private readonly GmDbContext _db;
    private readonly GameCatalog _catalog;
    private readonly OperationLogger _log;

    public GameConfigController(GmDbContext db, GameCatalog catalog, OperationLogger log)
    {
        _db = db;
        _catalog = catalog;
        _log = log;
    }

    // ============================================================ 数值表

    [HttpGet("tables")]
    public async Task<List<GameTableInfoDto>> ListTables(CancellationToken ct)
    {
        var counts = await _db.GameTableRows
            .GroupBy(r => r.TableName)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Name, x => x.Count, ct);

        return _catalog.Tables
            .Select(t => new GameTableInfoDto(t.Name, t.Columns.Count, t.IsStringTable, counts.GetValueOrDefault(t.Name)))
            .ToList();
    }

    [HttpGet("tables/{name}")]
    public async Task<GameTableSchemaDto> GetTable(string name, CancellationToken ct)
    {
        var schema = RequireTable(name);
        var rowCount = await _db.GameTableRows.CountAsync(r => r.TableName == schema.Name, ct);
        return new GameTableSchemaDto(schema.Name, schema.Columns, rowCount);
    }

    [HttpGet("tables/{name}/rows")]
    public async Task<PagedResult<GameTableRowDto>> ListRows(string name, [FromQuery] TableRowQuery query, CancellationToken ct)
    {
        var schema = RequireTable(name);
        var q = _db.GameTableRows.AsNoTracking().Where(r => r.TableName == schema.Name);

        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = q.Where(r => EF.Functions.ILike(r.Data, pattern, "\\"));
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(r => r.Id).Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        var items = rows.Select(r => new GameTableRowDto(r.Id, r.RowKey, ParseRow(r.Data))).ToList();
        return new PagedResult<GameTableRowDto>(items, total);
    }

    /// <summary>
    /// 用 JSON 数组整表覆盖导入（每个元素是一行对象，键名对应列名）。
    /// 导入 TGameConst 时，会顺带把其中能识别的常量同步进 gm_game_const。
    /// </summary>
    [HttpPost("tables/{name}/import")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<ImportResultDto> ImportRows(string name, [FromBody] List<JsonElement> rows, CancellationToken ct)
    {
        var schema = RequireTable(name);
        if (rows.Count == 0) throw ApiException.BadRequest("没有可导入的行");
        if (rows.Count > MaxImportRows) throw ApiException.BadRequest($"单次最多导入 {MaxImportRows} 行");

        var badIndex = rows.FindIndex(r => r.ValueKind != JsonValueKind.Object);
        if (badIndex >= 0) throw ApiException.BadRequest($"第 {badIndex + 1} 个元素不是 JSON 对象");

        var keyColumn = schema.Columns.Count > 0 ? schema.Columns[0] : null;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        await _db.GameTableRows.Where(r => r.TableName == schema.Name).ExecuteDeleteAsync(ct);

        var index = 0;
        foreach (var batch in rows.Chunk(ImportBatchSize))
        {
            _db.GameTableRows.AddRange(batch.Select(row => new GameTableRow
            {
                TableName = schema.Name,
                RowKey = RowKeyOf(row, keyColumn, ++index),
                Data = row.GetRawText(),
            }));
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
        }

        var constantsUpdated = schema.Name == "TGameConst" ? await SyncGameConstsAsync(rows, ct) : 0;

        _log.Log(LogModules.GameConfig, "ImportTable", $"导入数值表 {schema.Name}，共 {rows.Count} 行（整表覆盖）",
            "GameTable", schema.Name, new { Rows = rows.Count, ConstantsUpdated = constantsUpdated });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ImportResultDto(rows.Count, constantsUpdated);
    }

    [HttpDelete("tables/{name}/rows")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> ClearRows(string name, CancellationToken ct)
    {
        var schema = RequireTable(name);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var deleted = await _db.GameTableRows.Where(r => r.TableName == schema.Name).ExecuteDeleteAsync(ct);
        _log.Log(LogModules.GameConfig, "ClearTable", $"清空数值表 {schema.Name} 的已导入数据（{deleted} 行）", "GameTable", schema.Name);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    // ============================================================ 游戏常量

    [HttpGet("constants")]
    public async Task<List<GameConstDto>> ListConstants(CancellationToken ct)
    {
        var entries = await _db.GameConsts.AsNoTracking().ToDictionaryAsync(c => c.Key, ct);
        // 按 TGameConstType 的枚举顺序返回
        return _catalog.GameConstKeys
            .Select(key => entries.TryGetValue(key, out var entry) ? GameConstDto.From(entry) : new GameConstDto(key, 0, 0, 0, "", null, null))
            .ToList();
    }

    [HttpPut("constants/{key}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<GameConstDto> UpdateConstant(string key, UpdateGameConstRequest request, CancellationToken ct)
    {
        var canonicalKey = _catalog.GameConstKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.NotFound($"未知的游戏常量：{key}");

        var entry = await _db.GameConsts.FirstOrDefaultAsync(c => c.Key == canonicalKey, ct);
        if (entry is null)
        {
            entry = new GameConstEntry { Key = canonicalKey };
            _db.GameConsts.Add(entry);
        }

        var before = new { entry.Value1, entry.Value2, entry.Value3 };
        entry.Value1 = request.Value1;
        entry.Value2 = request.Value2;
        entry.Value3 = request.Value3;
        entry.Description = request.Description?.Trim() ?? "";
        entry.UpdatedBy = GmUsername;
        entry.UpdatedAt = DateTime.UtcNow;

        _log.Log(LogModules.GameConfig, "UpdateGameConst",
            $"修改游戏常量 {canonicalKey}：({before.Value1}, {before.Value2}, {before.Value3}) → ({entry.Value1}, {entry.Value2}, {entry.Value3})",
            "GameConst", canonicalKey,
            new { Before = before, After = new { entry.Value1, entry.Value2, entry.Value3 } });
        await _db.SaveChangesAsync(ct);
        return GameConstDto.From(entry);
    }

    // ============================================================ 角色目录

    [HttpGet("characters")]
    public IReadOnlyList<CharacterCatalogEntry> Characters() => _catalog.Characters;

    // ============================================================ 抽卡

    [HttpGet("gacha")]
    public async Task<List<GachaBannerDto>> ListGacha(CancellationToken ct)
    {
        var banners = await _db.GachaBanners.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.GachaTID).ToListAsync(ct);
        var rates = await _db.GachaRates.AsNoTracking().OrderBy(r => r.Id).ToListAsync(ct);
        var ratesByBanner = rates.ToLookup(r => r.GachaTID);
        return banners.Select(b => ToDto(b, ratesByBanner[b.GachaTID])).ToList();
    }

    [HttpPost("gacha")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<GachaBannerDto> CreateGacha(GachaBannerRequest request, CancellationToken ct)
    {
        Validate(request);
        if (await _db.GachaBanners.AnyAsync(b => b.GachaTID == request.GachaTid, ct))
        {
            throw ApiException.Conflict($"卡池 TID {request.GachaTid} 已存在");
        }

        var banner = new GachaBanner { GachaTID = request.GachaTid };
        Apply(banner, request);
        var rates = BuildRates(request);

        _db.GachaBanners.Add(banner);
        _db.GachaRates.AddRange(rates);
        _log.Log(LogModules.Gacha, "CreateGacha", $"新增卡池 {banner.Name}（TID {banner.GachaTID}）", "Gacha", banner.GachaTID.ToString(), request);
        await _db.SaveChangesAsync(ct);
        return ToDto(banner, rates);
    }

    [HttpPut("gacha/{gachaTid:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<GachaBannerDto> UpdateGacha(int gachaTid, GachaBannerRequest request, CancellationToken ct)
    {
        if (request.GachaTid != gachaTid) throw ApiException.BadRequest("卡池 TID 不允许修改");
        Validate(request);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var banner = await _db.GachaBanners.FirstOrDefaultAsync(b => b.GachaTID == gachaTid, ct)
            ?? throw ApiException.NotFound($"卡池 {gachaTid} 不存在");
        var oldRates = await _db.GachaRates.AsNoTracking().Where(r => r.GachaTID == gachaTid).OrderBy(r => r.Id).ToListAsync(ct);
        var before = ToDto(banner, oldRates);

        Apply(banner, request);
        var rates = BuildRates(request);
        await _db.GachaRates.Where(r => r.GachaTID == gachaTid).ExecuteDeleteAsync(ct);
        _db.GachaRates.AddRange(rates);

        _log.Log(LogModules.Gacha, "UpdateGacha", $"修改卡池 {banner.Name}（TID {gachaTid}）的配置与概率", "Gacha", gachaTid.ToString(),
            new { Before = before, After = request });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(banner, rates);
    }

    [HttpDelete("gacha/{gachaTid:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> DeleteGacha(int gachaTid, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var banner = await _db.GachaBanners.FirstOrDefaultAsync(b => b.GachaTID == gachaTid, ct)
            ?? throw ApiException.NotFound($"卡池 {gachaTid} 不存在");
        var oldRates = await _db.GachaRates.AsNoTracking().Where(r => r.GachaTID == gachaTid).OrderBy(r => r.Id).ToListAsync(ct);

        await _db.GachaRates.Where(r => r.GachaTID == gachaTid).ExecuteDeleteAsync(ct);
        _db.GachaBanners.Remove(banner);
        _log.Log(LogModules.Gacha, "DeleteGacha", $"删除卡池 {banner.Name}（TID {gachaTid}）", "Gacha", gachaTid.ToString(),
            new { Deleted = ToDto(banner, oldRates) });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    // ------------------------------------------------------------ helpers

    private TableSchema RequireTable(string name)
        => _catalog.FindTable(name) ?? throw ApiException.NotFound($"未知的数值表：{name}");

    private static JsonElement ParseRow(string data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // 行内容不是合法 JSON（只可能是被人手工改过）：原样作为 _raw 返回，方便在界面上看到并重新导入
            return JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["_raw"] = data });
        }
    }

    private static string RowKeyOf(JsonElement row, string? keyColumn, int index)
    {
        if (keyColumn is not null && row.TryGetProperty(keyColumn, out var value))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (!string.IsNullOrEmpty(text)) return text.Length <= 128 ? text : text[..128];
        }
        return index.ToString();
    }

    /// <summary>
    /// 把 TGameConst 表的行同步到 gm_game_const。行的 GameConst 列可以是枚举名，也可以是枚举数值
    /// （TGameConstType：NONE=0，之后按元数据顺序从 1 递增）。识别不了的行跳过。
    /// </summary>
    private async Task<int> SyncGameConstsAsync(List<JsonElement> rows, CancellationToken ct)
    {
        var keys = _catalog.GameConstKeys;
        var entries = await _db.GameConsts.ToDictionaryAsync(c => c.Key, StringComparer.OrdinalIgnoreCase, ct);
        var now = DateTime.UtcNow;
        var updated = 0;

        foreach (var row in rows)
        {
            if (!row.TryGetProperty("GameConst", out var keyElement)) continue;

            string? key = keyElement.ValueKind switch
            {
                JsonValueKind.String => keys.FirstOrDefault(k => string.Equals(k, keyElement.GetString(), StringComparison.OrdinalIgnoreCase)),
                JsonValueKind.Number when keyElement.TryGetInt32(out var n) && n >= 1 && n <= keys.Count => keys[n - 1],
                _ => null,
            };
            if (key is null) continue;

            if (!entries.TryGetValue(key, out var entry))
            {
                entry = new GameConstEntry { Key = key };
                _db.GameConsts.Add(entry);
                entries[key] = entry;
            }
            entry.Value1 = ReadLong(row, "Value1");
            entry.Value2 = ReadLong(row, "Value2");
            entry.Value3 = ReadLong(row, "Value3");
            if (row.TryGetProperty("DiffComment", out var comment) && comment.ValueKind == JsonValueKind.String
                && string.IsNullOrEmpty(entry.Description))
            {
                var text = comment.GetString() ?? "";
                entry.Description = text.Length <= 200 ? text : text[..200];
            }
            entry.UpdatedBy = GmUsername;
            entry.UpdatedAt = now;
            updated++;
        }
        return updated;
    }

    private static long ReadLong(JsonElement row, string property)
    {
        if (!row.TryGetProperty(property, out var value)) return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => 0,
        };
    }

    private static void Validate(GachaBannerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw ApiException.BadRequest("请输入卡池名称");
        if (!GachaTypes.Contains(request.GachaType)) throw ApiException.BadRequest($"无效的卡池类型：{request.GachaType}");
        if (!GachaCurrencyTypes.Contains(request.UseCurrencyType)) throw ApiException.BadRequest($"无效的消耗方式：{request.UseCurrencyType}");
        if (request.UseCurrencyType == "ITEM" && request.UseItemTid <= 0)
        {
            throw ApiException.BadRequest("消耗方式为道具时必须填写抽卡券道具 TID");
        }
        if (request.StartAt is { } start && request.EndAt is { } end && end <= start)
        {
            throw ApiException.BadRequest("结束时间必须晚于开始时间");
        }

        foreach (var countType in GachaCountTypes)
        {
            var label = countType == "ONCE" ? "单抽" : "十连";
            var rates = request.Rates.Where(r => r.CountType == countType).ToList();
            if (rates.Count == 0) throw ApiException.BadRequest($"请配置{label}概率");

            foreach (var rate in rates)
            {
                if (!GachaRewardTypes.Contains(rate.RewardType)) throw ApiException.BadRequest($"{label}概率中存在无效的奖励类型：{rate.RewardType}");
                if (rate.QualityValue is < 1 or > 5) throw ApiException.BadRequest($"{label}概率中的品质必须在 1 到 5 之间");
                if (rate.Rate is < 0 or > RateTotal) throw ApiException.BadRequest($"{label}概率中的单项概率必须在 0% 到 100% 之间");
                if (rate.PickUpRate is < 0 or > RateTotal) throw ApiException.BadRequest($"{label}概率中的 UP 占比必须在 0% 到 100% 之间");
            }
            if (rates.GroupBy(r => (r.RewardType, r.QualityValue)).Any(g => g.Count() > 1))
            {
                throw ApiException.BadRequest($"{label}概率中存在重复的「类型 + 品质」项");
            }
            var sum = rates.Sum(r => r.Rate);
            if (sum != RateTotal)
            {
                throw ApiException.BadRequest($"{label}概率合计为 {sum / 100.0:0.##}%，必须等于 100%");
            }
        }

        if (request.Rates.Any(r => !GachaCountTypes.Contains(r.CountType)))
        {
            throw ApiException.BadRequest("概率项的抽取方式只能是 ONCE 或 TENTH");
        }
    }

    private static void Apply(GachaBanner banner, GachaBannerRequest request)
    {
        banner.Name = request.Name.Trim();
        banner.GachaType = request.GachaType;
        banner.UseCurrencyType = request.UseCurrencyType;
        banner.UseItemTID = request.UseItemTid;
        banner.UseItemCount = request.UseItemCount;
        banner.UseDiamondCount = request.UseCurrencyType == "ITEM" ? 0 : request.UseDiamondCount;
        banner.PityGachaPoint = request.PityGachaPoint;
        banner.MaxGachaCount = request.MaxGachaCount;
        banner.StartAt = request.StartAt?.UtcDateTime;
        banner.EndAt = request.EndAt?.UtcDateTime;
        banner.IsEnabled = request.IsEnabled;
        banner.SortOrder = request.SortOrder;
        banner.UpdatedAt = DateTime.UtcNow;
    }

    private static List<GachaRate> BuildRates(GachaBannerRequest request)
        => request.Rates
            .OrderBy(r => Array.IndexOf(GachaCountTypes, r.CountType))
            .ThenBy(r => Array.IndexOf(GachaRewardTypes, r.RewardType))
            .ThenByDescending(r => r.QualityValue)
            .Select(r => new GachaRate
            {
                GachaTID = request.GachaTid,
                CountType = r.CountType,
                RewardType = r.RewardType,
                QualityValue = r.QualityValue,
                Rate = r.Rate,
                PickUpRate = r.PickUpRate,
            })
            .ToList();

    private static GachaBannerDto ToDto(GachaBanner b, IEnumerable<GachaRate> rates) => new(
        b.GachaTID,
        b.Name,
        b.GachaType,
        b.UseCurrencyType,
        b.UseItemTID,
        b.UseItemCount,
        b.UseDiamondCount,
        b.PityGachaPoint,
        b.MaxGachaCount,
        b.StartAt,
        b.EndAt,
        b.IsEnabled,
        b.SortOrder,
        b.UpdatedAt,
        rates.Select(r => new GachaRateDto
        {
            CountType = r.CountType,
            RewardType = r.RewardType,
            QualityValue = r.QualityValue,
            Rate = r.Rate,
            PickUpRate = r.PickUpRate,
        }).ToList());
}
