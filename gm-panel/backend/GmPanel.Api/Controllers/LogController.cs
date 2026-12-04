using System.Text.Json.Serialization;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

public sealed class OperationLogQuery : PageQuery
{
    public string? Module { get; set; }
    public string? GmUsername { get; set; }

    /// <summary>匹配操作内容或目标 ID。</summary>
    public string? Keyword { get; set; }

    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
}

public sealed class GameLogQuery : PageQuery
{
    public long? UserUid { get; set; }
    public string? LogType { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
}

public sealed class GachaLogQuery : PageQuery
{
    public long? UserUid { get; set; }
    public int? GachaTid { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
}

public sealed class GameLogDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long Id { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long UserUid { get; set; }

    public string? UserName { get; set; }
    public string LogType { get; set; } = "";
    public string? Detail { get; set; }
    public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed record LogMetaDto(IReadOnlyList<string> Modules, IReadOnlyList<string> GameLogTypes);

/// <summary>
/// 日志查询。
///  - GM 操作日志：gm_operation_log，后台自己写入。
///  - 游戏行为日志：game_log，由游戏服写入（登录 / 登出 / 交易等），后台只读。
///  - 抽卡记录：直接读游戏服的 gacha_history。
/// </summary>
[Route("api/logs")]
public sealed class LogController : ApiControllerBase
{
    private readonly GmDbContext _db;

    public LogController(GmDbContext db)
    {
        _db = db;
    }

    [HttpGet("meta")]
    public LogMetaDto Meta() => new(LogModules.All, GameLogTypes.All);

    [HttpGet("operations")]
    public async Task<PagedResult<OperationLogDto>> Operations([FromQuery] OperationLogQuery query, CancellationToken ct)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var q = _db.GmOperationLogs.AsNoTracking();

        if (!string.IsNullOrEmpty(query.Module)) q = q.Where(l => l.Module == query.Module);
        if (from is { } f) q = q.Where(l => l.CreatedAt >= f);
        if (to is { } t) q = q.Where(l => l.CreatedAt <= t);

        var username = query.GmUsername?.Trim();
        if (!string.IsNullOrEmpty(username))
        {
            var pattern = QueryHelpers.ContainsPattern(username);
            q = q.Where(l => EF.Functions.ILike(l.GmUsername, pattern, "\\"));
        }

        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = q.Where(l => EF.Functions.ILike(l.Summary, pattern, "\\") || l.TargetId == keyword);
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(l => l.Id).Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        return new PagedResult<OperationLogDto>(rows.Select(OperationLogDto.From).ToList(), total);
    }

    [HttpGet("game")]
    public async Task<PagedResult<GameLogDto>> Game([FromQuery] GameLogQuery query, CancellationToken ct)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var q = _db.GameLogs.AsNoTracking();

        if (query.UserUid is { } userUid) q = q.Where(l => l.UserUID == userUid);
        if (!string.IsNullOrEmpty(query.LogType)) q = q.Where(l => l.LogType == query.LogType);
        if (from is { } f) q = q.Where(l => l.CreateTime >= f);
        if (to is { } t) q = q.Where(l => l.CreateTime <= t);

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(l => l.CreateTime).ThenByDescending(l => l.Id)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);
        var names = await LoadUserNamesAsync(rows.Select(l => l.UserUID), ct);

        var items = rows.Select(l => new GameLogDto
        {
            Id = l.Id,
            UserUid = l.UserUID,
            UserName = names.GetValueOrDefault(l.UserUID),
            LogType = l.LogType,
            Detail = l.Detail,
            Ip = l.Ip,
            CreatedAt = l.CreateTime,
        }).ToList();
        return new PagedResult<GameLogDto>(items, total);
    }

    /// <summary>全服抽卡记录（游戏表 gacha_history）。</summary>
    [HttpGet("gacha")]
    public async Task<PagedResult<GachaHistoryDto>> Gacha([FromQuery] GachaLogQuery query, CancellationToken ct)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var q = _db.GachaHistories.AsNoTracking();

        if (query.UserUid is { } userUid) q = q.Where(g => g.UserUID == userUid);
        if (query.GachaTid is { } gachaTid) q = q.Where(g => g.GachaTID == gachaTid);
        if (from is { } f) q = q.Where(g => g.CreateTime >= f);
        if (to is { } t) q = q.Where(g => g.CreateTime <= t);

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(g => g.CreateTime).ThenByDescending(g => g.Id)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);
        var names = await LoadUserNamesAsync(rows.Select(g => g.UserUID), ct);

        var items = rows.Select(g => new GachaHistoryDto
        {
            Id = g.Id,
            UserUid = g.UserUID,
            UserName = names.GetValueOrDefault(g.UserUID),
            GachaTid = g.GachaTID,
            RewardTid = g.RewardTID,
            RewardQuality = g.RewardQuality,
            PityCount = g.PityCount,
            CreatedAt = g.CreateTime,
        }).ToList();
        return new PagedResult<GachaHistoryDto>(items, total);
    }

    private static (DateTime? From, DateTime? To) ResolveRange(DateTimeOffset? from, DateTimeOffset? to)
    {
        var fromUtc = from?.UtcDateTime;
        var toUtc = to?.UtcDateTime;
        if (fromUtc is { } f && toUtc is { } t && t < f)
        {
            throw ApiException.BadRequest("结束时间不能早于开始时间");
        }
        return (fromUtc, toUtc);
    }

    private async Task<Dictionary<long, string>> LoadUserNamesAsync(IEnumerable<long> userUids, CancellationToken ct)
    {
        var ids = userUids.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<long, string>();

        var users = await _db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.UserUID))
            .Select(u => new { u.UserUID, u.Name })
            .ToListAsync(ct);
        return users.ToDictionary(u => u.UserUID, u => u.Name ?? "");
    }
}
