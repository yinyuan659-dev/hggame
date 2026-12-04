using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

public sealed class BanDto
{
    public long Id { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long UserUid { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long AccountUid { get; set; }

    public string PlayerName { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime StartAt { get; set; }

    /// <summary>null = 永久。</summary>
    public DateTime? EndAt { get; set; }

    /// <summary>Active 封禁中 / Expired 已到期 / Lifted 已解封。</summary>
    public string Status { get; set; } = "";

    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string? LiftedBy { get; set; }
    public DateTime? LiftedAt { get; set; }
    public string? LiftReason { get; set; }

    public static BanDto From(BanRecord record, DateTime utcNow) => new()
    {
        Id = record.Id,
        UserUid = record.UserUID,
        AccountUid = record.AccountUID,
        PlayerName = record.PlayerName,
        Reason = record.Reason,
        StartAt = record.StartAt,
        EndAt = record.EndAt,
        Status = record.IsLifted ? "Lifted" : record.EndAt is { } end && end <= utcNow ? "Expired" : "Active",
        CreatedBy = record.CreatedBy,
        CreatedAt = record.CreatedAt,
        LiftedBy = record.LiftedBy,
        LiftedAt = record.LiftedAt,
        LiftReason = record.LiftReason,
    };
}

public sealed class BanListQuery : PageQuery
{
    /// <summary>UserUID / AccountUID（精确）或昵称、原因（模糊）。</summary>
    public string? Keyword { get; set; }

    /// <summary>Active / Expired / Lifted，留空为全部。</summary>
    public string? Status { get; set; }
}

public sealed class CreateBanRequest
{
    [JsonConverter(typeof(LongIdConverter))]
    public long UserUid { get; set; }

    /// <summary>解封时间；null 表示永久封禁。</summary>
    public DateTimeOffset? EndAt { get; set; }

    [Required(ErrorMessage = "请填写封禁原因")]
    public string Reason { get; set; } = "";
}

public sealed class UnbanRequest
{
    [Required(ErrorMessage = "请填写解封原因")]
    public string Reason { get; set; } = "";
}

/// <summary>
/// 封号管理。封禁落在账号上：写一条 ban_record，并把游戏表 account.IsBlocked 置为 true；
/// 解封或到期（BanExpiryService）后，账号没有其它生效封禁时把 IsBlocked 复位。
/// </summary>
[Route("api/bans")]
public sealed class BanController : ApiControllerBase
{
    private readonly GmDbContext _db;
    private readonly OperationLogger _log;

    public BanController(GmDbContext db, OperationLogger log)
    {
        _db = db;
        _log = log;
    }

    [HttpGet]
    public async Task<PagedResult<BanDto>> List([FromQuery] BanListQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var q = _db.BanRecords.AsNoTracking();

        q = query.Status switch
        {
            null or "" => q,
            "Active" => q.Where(b => !b.IsLifted && (b.EndAt == null || b.EndAt > now)),
            "Expired" => q.Where(b => !b.IsLifted && b.EndAt != null && b.EndAt <= now),
            "Lifted" => q.Where(b => b.IsLifted),
            _ => throw ApiException.BadRequest($"无效的状态筛选：{query.Status}"),
        };

        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = long.TryParse(keyword, out var id)
                ? q.Where(b => b.UserUID == id || b.AccountUID == id || EF.Functions.ILike(b.PlayerName, pattern, "\\") || EF.Functions.ILike(b.Reason, pattern, "\\"))
                : q.Where(b => EF.Functions.ILike(b.PlayerName, pattern, "\\") || EF.Functions.ILike(b.Reason, pattern, "\\"));
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(b => b.Id).Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        return new PagedResult<BanDto>(rows.Select(b => BanDto.From(b, now)).ToList(), total);
    }

    /// <summary>某个玩家的全部封禁记录（按账号查：同账号下其它角色档的封禁也会列出）。</summary>
    [HttpGet("player/{userUid:long}")]
    public async Task<List<BanDto>> PlayerHistory(long userUid, CancellationToken ct)
    {
        var accountUid = await _db.Users.Where(u => u.UserUID == userUid).Select(u => (long?)u.AccountUID).FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound($"玩家 {userUid} 不存在");

        var now = DateTime.UtcNow;
        var rows = await _db.BanRecords.AsNoTracking()
            .Where(b => b.AccountUID == accountUid)
            .OrderByDescending(b => b.Id)
            .ToListAsync(ct);
        return rows.Select(b => BanDto.From(b, now)).ToList();
    }

    [HttpPost]
    [Authorize(Roles = Roles.Writers)]
    public async Task<BanDto> Ban(CreateBanRequest request, CancellationToken ct)
    {
        var reason = RequireText(request.Reason, "封禁原因");
        var now = DateTime.UtcNow;
        var endAt = request.EndAt?.UtcDateTime;
        if (endAt is { } end && end <= now)
        {
            throw ApiException.BadRequest("解封时间必须晚于当前时间");
        }

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.UserUID == request.UserUid)
            .Select(u => new { u.UserUID, u.AccountUID, u.Name })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound($"玩家 {request.UserUid} 不存在");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        if (await _db.BanRecords.AnyAsync(b => b.AccountUID == user.AccountUID && !b.IsLifted && (b.EndAt == null || b.EndAt > now), ct))
        {
            throw ApiException.Conflict("该玩家的账号已处于封禁中；如需调整时长，请先解封再重新封禁");
        }

        var blocked = await _db.Accounts.Where(a => a.AccountUID == user.AccountUID)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsBlocked, true), ct);
        if (blocked == 0)
        {
            throw ApiException.Conflict($"玩家 {user.UserUID} 对应的账号 {user.AccountUID} 不存在，无法封禁");
        }

        var record = new BanRecord
        {
            UserUID = user.UserUID,
            AccountUID = user.AccountUID,
            PlayerName = user.Name ?? "",
            Reason = reason,
            StartAt = now,
            EndAt = endAt,
            CreatedBy = GmUsername,
            CreatedAt = now,
        };
        _db.BanRecords.Add(record);
        _log.Log(LogModules.Ban, "Ban",
            $"封禁玩家 {record.PlayerName}（{record.UserUID}），{(endAt is null ? "永久" : $"至 {endAt:yyyy-MM-dd HH:mm:ss} UTC")}",
            "Player", record.UserUID.ToString(),
            new { AccountUID = record.AccountUID.ToString(), EndAt = endAt, Reason = reason });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return BanDto.From(record, now);
    }

    [HttpPost("{id:long}/unban")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<BanDto> Unban(long id, UnbanRequest request, CancellationToken ct)
    {
        var reason = RequireText(request.Reason, "解封原因");
        var now = DateTime.UtcNow;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var record = await _db.BanRecords.FirstOrDefaultAsync(b => b.Id == id, ct)
            ?? throw ApiException.NotFound("封禁记录不存在");
        if (record.IsLifted) throw ApiException.Conflict("该封禁已被解除");
        if (record.EndAt is { } end && end <= now) throw ApiException.Conflict("该封禁已到期，无需解封");

        record.IsLifted = true;
        record.LiftedBy = GmUsername;
        record.LiftedAt = now;
        record.LiftReason = reason;
        _log.Log(LogModules.Ban, "Unban", $"解封玩家 {record.PlayerName}（{record.UserUID}）",
            "Player", record.UserUID.ToString(), new { BanId = id, Reason = reason });
        await _db.SaveChangesAsync(ct);

        // 这条记录已标记解除并写入数据库，再看账号是否还有别的生效封禁
        await BanHelper.UnblockIfNoActiveBanAsync(_db, record.AccountUID, now, ct);
        await tx.CommitAsync(ct);

        return BanDto.From(record, now);
    }

    private static string RequireText(string? text, string label)
    {
        var value = text?.Trim() ?? "";
        if (value.Length == 0) throw ApiException.BadRequest($"请填写{label}");
        if (value.Length > 200) throw ApiException.BadRequest($"{label}最多 200 个字符");
        return value;
    }
}
