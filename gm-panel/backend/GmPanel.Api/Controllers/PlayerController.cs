using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Game;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GmPanel.Api.Controllers;

// ------------------------------------------------------------------ DTO

public sealed class PlayerListQuery : PageQuery
{
    /// <summary>UserUID / SUID / AccountUID（精确）或昵称（模糊）。</summary>
    public string? Keyword { get; set; }

    /// <summary>online / banned，留空为全部。</summary>
    public string? Status { get; set; }

    /// <summary>userUid / level / gold / diamond / createdAt / lastLoginAt。</summary>
    public string? SortBy { get; set; }

    /// <summary>asc / desc。</summary>
    public string? SortOrder { get; set; }
}

public class PlayerListItemDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long UserUid { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long Suid { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long AccountUid { get; set; }

    public string Name { get; set; } = "";
    public int Level { get; set; }
    public long Gold { get; set; }
    public long Diamond { get; set; }
    public int CurStamina { get; set; }
    public int MaxStamina { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastLoginAt { get; set; }
    public bool IsOnline { get; set; }
    public bool IsBanned { get; set; }
}

public sealed class PlayerDetailDto : PlayerListItemDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long ServerUid { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long GuildUid { get; set; }

    public long Exp { get; set; }

    /// <summary>付费钻石，只读。</summary>
    public long Cash { get; set; }

    public int Lang { get; set; }
    public int Country { get; set; }
    public int Platform { get; set; }
    public string DeviceId { get; set; } = "";
    public DateTime AccountCreatedAt { get; set; }
    public BanDto? ActiveBan { get; set; }
    public int CharacterCount { get; set; }
    public int ItemCount { get; set; }
    public int StageCount { get; set; }
    public int GachaCount { get; set; }
    public int MailCount { get; set; }
}

public sealed class PlayerCharacterDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long CharacterUid { get; set; }

    public int Tid { get; set; }

    /// <summary>角色目录中对应的资源编号（PC####），目录里没有则为 null。</summary>
    public string? Code { get; set; }

    public int Level { get; set; }
    public long Exp { get; set; }
    public int QualityValue { get; set; }
    public long RelationshipExp { get; set; }
    public bool Favorite { get; set; }
    public int CostumeId { get; set; }
}

public sealed class PlayerItemDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long ItemUid { get; set; }

    public int Tid { get; set; }
    public string Kind { get; set; } = "";
    public long Amount { get; set; }
    public int Level { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long EquipCharUid { get; set; }

    public bool IsLock { get; set; }

    /// <summary>过期时间；null 表示永久。</summary>
    public DateTime? EndAt { get; set; }
}

public sealed class PlayerStageDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long Id { get; set; }

    public int StageTid { get; set; }

    /// <summary>TStageType 枚举值。</summary>
    public int StageType { get; set; }

    public int ClearRank { get; set; }
    public int PlayCnt { get; set; }
    public int ClearCnt { get; set; }
    public int BestTurn { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class GachaHistoryDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long Id { get; set; }

    [JsonConverter(typeof(LongIdConverter))]
    public long UserUid { get; set; }

    /// <summary>仅全服抽卡记录接口返回。</summary>
    public string? UserName { get; set; }

    public int GachaTid { get; set; }
    public int RewardTid { get; set; }
    public int RewardQuality { get; set; }
    public int PityCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed record MailRewardDto(int ItemTid, long Amount);

public sealed class PlayerMailDto
{
    [JsonConverter(typeof(LongIdConverter))]
    public long MailUid { get; set; }

    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public List<MailRewardDto> Rewards { get; set; } = new();
    public bool IsRead { get; set; }
    public bool IsDelete { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpireAt { get; set; }
}

public sealed class InventoryQuery : PageQuery
{
    /// <summary>ITEM / EQUIPMENT / MEMORYPIECE / ARTIFACT / PET。</summary>
    public string? Kind { get; set; }

    public int? Tid { get; set; }
}

public sealed class StageQuery : PageQuery
{
    public int? StageType { get; set; }
}

public sealed class ModifyCurrencyRequest
{
    /// <summary>Gold / Gem / Stamina。</summary>
    [Required(ErrorMessage = "请选择货币类型")]
    public string Type { get; set; } = "";

    /// <summary>变动量：正数增加，负数扣除。</summary>
    public long Amount { get; set; }

    [Required(ErrorMessage = "请填写操作原因")]
    public string Reason { get; set; } = "";
}

public sealed record CurrencyResultDto(string Type, long Before, long After);

public sealed class SetLevelRequest
{
    [Range(1, 999, ErrorMessage = "等级必须在 1 到 999 之间")]
    public int Level { get; set; }

    [Required(ErrorMessage = "请填写操作原因")]
    public string Reason { get; set; } = "";
}

public sealed class AddCharacterRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "角色 TID 必须是正整数")]
    public int Tid { get; set; }

    [Range(1, 999, ErrorMessage = "等级必须在 1 到 999 之间")]
    public int Level { get; set; } = 1;

    [Required(ErrorMessage = "请填写操作原因")]
    public string Reason { get; set; } = "";
}

public sealed class AddItemRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "道具 TID 必须是正整数")]
    public int Tid { get; set; }

    [Range(1, PlayerController.MaxItemAmount, ErrorMessage = "数量必须在 1 到 999999999 之间")]
    public long Amount { get; set; }

    [Required(ErrorMessage = "请填写操作原因")]
    public string Reason { get; set; } = "";
}

// ----------------------------------------------------------- Controller

/// <summary>玩家管理：列表、详情、修改玩家数据。玩家以游戏表 game_user 的主键 UserUID 标识。</summary>
[Route("api/players")]
public sealed class PlayerController : ApiControllerBase
{
    public const long MaxCurrency = 999_999_999_999;
    public const int MaxStaminaValue = 99_999;
    public const long MaxItemAmount = 999_999_999;
    private const int UidAllocationRetries = 5;

    private readonly GmDbContext _db;
    private readonly GameOptions _game;
    private readonly GameCatalog _catalog;
    private readonly OperationLogger _log;

    public PlayerController(GmDbContext db, IOptions<GameOptions> game, GameCatalog catalog, OperationLogger log)
    {
        _db = db;
        _game = game.Value;
        _catalog = catalog;
        _log = log;
    }

    // ------------------------------------------------------------ 查询

    [HttpGet]
    public async Task<PagedResult<PlayerListItemDto>> List([FromQuery] PlayerListQuery query, CancellationToken ct)
    {
        var onlineSince = DateTime.UtcNow.AddMinutes(-Math.Max(1, _game.OnlineWindowMinutes));
        var usePresence = await _db.PlayerPresences.AnyAsync(ct);

        var q = from u in _db.Users.AsNoTracking()
                join a in _db.Accounts.AsNoTracking() on u.AccountUID equals a.AccountUID
                select new { u, a };

        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = long.TryParse(keyword, out var id)
                ? q.Where(x => x.u.UserUID == id || x.u.SUID == id || x.u.AccountUID == id || EF.Functions.ILike(x.u.Name!, pattern, "\\"))
                : q.Where(x => EF.Functions.ILike(x.u.Name!, pattern, "\\"));
        }

        switch (query.Status)
        {
            case null or "":
                break;
            case "online":
                q = usePresence
                    ? q.Where(x => _db.PlayerPresences.Any(p => p.UserUID == x.u.UserUID && p.LastActiveTime >= onlineSince))
                    : q.Where(x => x.u.LastLoginTime >= onlineSince);
                break;
            case "banned":
                q = q.Where(x => x.a.IsBlocked);
                break;
            default:
                throw ApiException.BadRequest($"无效的状态筛选：{query.Status}");
        }

        var total = await q.CountAsync(ct);

        var descending = !string.Equals(query.SortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        q = query.SortBy switch
        {
            "userUid" => descending ? q.OrderByDescending(x => x.u.UserUID) : q.OrderBy(x => x.u.UserUID),
            "level" => (descending ? q.OrderByDescending(x => x.u.Level) : q.OrderBy(x => x.u.Level)).ThenBy(x => x.u.UserUID),
            "gold" => (descending ? q.OrderByDescending(x => x.u.Gold) : q.OrderBy(x => x.u.Gold)).ThenBy(x => x.u.UserUID),
            "diamond" => (descending ? q.OrderByDescending(x => x.u.Diamond) : q.OrderBy(x => x.u.Diamond)).ThenBy(x => x.u.UserUID),
            "lastLoginAt" => (descending ? q.OrderByDescending(x => x.u.LastLoginTime) : q.OrderBy(x => x.u.LastLoginTime)).ThenBy(x => x.u.UserUID),
            null or "" or "createdAt" => (descending ? q.OrderByDescending(x => x.u.CreateTime) : q.OrderBy(x => x.u.CreateTime)).ThenBy(x => x.u.UserUID),
            _ => throw ApiException.BadRequest($"不支持按 {query.SortBy} 排序"),
        };

        var items = await q.Skip(query.Offset).Take(query.PageSize)
            .Select(x => new PlayerListItemDto
            {
                UserUid = x.u.UserUID,
                Suid = x.u.SUID,
                AccountUid = x.u.AccountUID,
                Name = x.u.Name ?? "",
                Level = x.u.Level,
                Gold = x.u.Gold,
                Diamond = x.u.Diamond,
                CurStamina = x.u.CurStamina,
                MaxStamina = x.u.MaxStamina,
                CreatedAt = x.u.CreateTime,
                LastLoginAt = x.u.LastLoginTime,
                IsOnline = usePresence
                    ? _db.PlayerPresences.Any(p => p.UserUID == x.u.UserUID && p.LastActiveTime >= onlineSince)
                    : x.u.LastLoginTime >= onlineSince,
                IsBanned = x.a.IsBlocked,
            })
            .ToListAsync(ct);

        return new PagedResult<PlayerListItemDto>(items, total);
    }

    [HttpGet("{userUid:long}")]
    public async Task<PlayerDetailDto> Get(long userUid, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserUID == userUid, ct)
            ?? throw ApiException.NotFound($"玩家 {userUid} 不存在");
        var account = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.AccountUID == user.AccountUID, ct);

        var now = DateTime.UtcNow;
        var onlineSince = now.AddMinutes(-Math.Max(1, _game.OnlineWindowMinutes));
        var isOnline = await _db.PlayerPresences.AnyAsync(ct)
            ? await _db.PlayerPresences.AnyAsync(p => p.UserUID == userUid && p.LastActiveTime >= onlineSince, ct)
            : user.LastLoginTime >= onlineSince;

        var activeBan = await _db.BanRecords.AsNoTracking()
            .Where(b => b.AccountUID == user.AccountUID && !b.IsLifted && (b.EndAt == null || b.EndAt > now))
            .OrderByDescending(b => b.Id)
            .FirstOrDefaultAsync(ct);

        return new PlayerDetailDto
        {
            UserUid = user.UserUID,
            Suid = user.SUID,
            AccountUid = user.AccountUID,
            ServerUid = user.ServerUID,
            GuildUid = user.GuildUID,
            Name = user.Name ?? "",
            Level = user.Level,
            Exp = user.Exp,
            Gold = user.Gold,
            Diamond = user.Diamond,
            Cash = user.Cash,
            CurStamina = user.CurStamina,
            MaxStamina = user.MaxStamina,
            Lang = user.Lang,
            Country = user.Country,
            CreatedAt = user.CreateTime,
            LastLoginAt = user.LastLoginTime,
            IsOnline = isOnline,
            IsBanned = account?.IsBlocked ?? false,
            Platform = account?.Platform ?? 0,
            DeviceId = account?.DID ?? "",
            AccountCreatedAt = account?.CreateTime ?? user.CreateTime,
            ActiveBan = activeBan is null ? null : BanDto.From(activeBan, now),
            CharacterCount = await _db.Characters.CountAsync(c => c.UserUID == userUid, ct),
            ItemCount = await _db.Inventory.CountAsync(i => i.UserUID == userUid, ct),
            StageCount = await _db.StageProgresses.CountAsync(s => s.UserUID == userUid, ct),
            GachaCount = await _db.GachaHistories.CountAsync(g => g.UserUID == userUid, ct),
            MailCount = await _db.Mails.CountAsync(m => m.UserUID == userUid && !m.IsDelete, ct),
        };
    }

    [HttpGet("{userUid:long}/characters")]
    public async Task<List<PlayerCharacterDto>> Characters(long userUid, CancellationToken ct)
    {
        await EnsureUserExistsAsync(userUid, ct);
        var rows = await _db.Characters.AsNoTracking()
            .Where(c => c.UserUID == userUid)
            .OrderBy(c => c.TID).ThenBy(c => c.CharacterUID)
            .ToListAsync(ct);
        return rows.Select(ToCharacterDto).ToList();
    }

    [HttpGet("{userUid:long}/items")]
    public async Task<PagedResult<PlayerItemDto>> Items(long userUid, [FromQuery] InventoryQuery query, CancellationToken ct)
    {
        await EnsureUserExistsAsync(userUid, ct);
        var q = _db.Inventory.AsNoTracking().Where(i => i.UserUID == userUid);
        if (!string.IsNullOrEmpty(query.Kind))
        {
            if (!InventoryKinds.All.Contains(query.Kind)) throw ApiException.BadRequest($"无效的道具大类：{query.Kind}");
            q = q.Where(i => i.Kind == query.Kind);
        }
        if (query.Tid is { } tid) q = q.Where(i => i.TID == tid);

        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(i => i.Kind).ThenBy(i => i.TID).ThenBy(i => i.ItemUID)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);
        return new PagedResult<PlayerItemDto>(rows.Select(ToItemDto).ToList(), total);
    }

    [HttpGet("{userUid:long}/stages")]
    public async Task<PagedResult<PlayerStageDto>> Stages(long userUid, [FromQuery] StageQuery query, CancellationToken ct)
    {
        await EnsureUserExistsAsync(userUid, ct);
        var q = _db.StageProgresses.AsNoTracking().Where(s => s.UserUID == userUid);
        if (query.StageType is { } stageType) q = q.Where(s => s.StageType == stageType);

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(s => s.StageTID)
            .Skip(query.Offset).Take(query.PageSize)
            .Select(s => new PlayerStageDto
            {
                Id = s.Id,
                StageTid = s.StageTID,
                StageType = s.StageType,
                ClearRank = s.ClearRank,
                PlayCnt = s.PlayCnt,
                ClearCnt = s.ClearCnt,
                BestTurn = s.BestTurn,
                UpdatedAt = s.UpdateTime,
            })
            .ToListAsync(ct);
        return new PagedResult<PlayerStageDto>(items, total);
    }

    [HttpGet("{userUid:long}/gacha-logs")]
    public async Task<PagedResult<GachaHistoryDto>> GachaLogs(long userUid, [FromQuery] PageQuery query, CancellationToken ct)
    {
        await EnsureUserExistsAsync(userUid, ct);
        var q = _db.GachaHistories.AsNoTracking().Where(g => g.UserUID == userUid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(g => g.CreateTime).ThenByDescending(g => g.Id)
            .Skip(query.Offset).Take(query.PageSize)
            .Select(g => new GachaHistoryDto
            {
                Id = g.Id,
                UserUid = g.UserUID,
                GachaTid = g.GachaTID,
                RewardTid = g.RewardTID,
                RewardQuality = g.RewardQuality,
                PityCount = g.PityCount,
                CreatedAt = g.CreateTime,
            })
            .ToListAsync(ct);
        return new PagedResult<GachaHistoryDto>(items, total);
    }

    [HttpGet("{userUid:long}/mails")]
    public async Task<PagedResult<PlayerMailDto>> Mails(long userUid, [FromQuery] PageQuery query, CancellationToken ct)
    {
        await EnsureUserExistsAsync(userUid, ct);
        var q = _db.Mails.AsNoTracking().Where(m => m.UserUID == userUid);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(m => m.CreateTime).ThenByDescending(m => m.MailUID)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);

        var items = rows.Select(m => new PlayerMailDto
        {
            MailUid = m.MailUID,
            Title = m.Title ?? "",
            Message = m.Message ?? "",
            Rewards = ParseRewards(m.RewardListJson),
            IsRead = m.IsRead,
            IsDelete = m.IsDelete,
            CreatedAt = m.CreateTime,
            ExpireAt = m.ExpireTime,
        }).ToList();
        return new PagedResult<PlayerMailDto>(items, total);
    }

    // ------------------------------------------------------------ 修改

    /// <summary>加/扣金币、钻石、体力。用单条带条件的 UPDATE 完成，不会覆盖游戏服同时发生的变动。</summary>
    [HttpPost("{userUid:long}/currency")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<CurrencyResultDto> ModifyCurrency(long userUid, ModifyCurrencyRequest request, CancellationToken ct)
    {
        var reason = RequireReason(request.Reason);
        var amount = request.Amount;
        if (amount == 0) throw ApiException.BadRequest("变动数量不能为 0");

        var (label, max) = request.Type switch
        {
            "Gold" => ("金币", MaxCurrency),
            "Gem" => ("钻石", MaxCurrency),
            "Stamina" => ("体力", (long)MaxStaminaValue),
            _ => throw ApiException.BadRequest($"无效的货币类型：{request.Type}（可选 Gold / Gem / Stamina）"),
        };
        if (Math.Abs(amount) > max) throw ApiException.BadRequest($"单次变动数量不能超过 {max}");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var target = _db.Users.Where(u => u.UserUID == userUid);
        int affected;
        switch (request.Type)
        {
            case "Gold":
                affected = await target.Where(u => u.Gold + amount >= 0 && u.Gold + amount <= max)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Gold, u => u.Gold + amount), ct);
                break;
            case "Gem":
                affected = await target.Where(u => u.Diamond + amount >= 0 && u.Diamond + amount <= max)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Diamond, u => u.Diamond + amount), ct);
                break;
            default:
                var delta = (int)amount;
                var staminaMax = (int)max;
                affected = await target.Where(u => u.CurStamina + delta >= 0 && u.CurStamina + delta <= staminaMax)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.CurStamina, u => u.CurStamina + delta), ct);
                break;
        }

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.UserUID == userUid)
            .Select(u => new { u.Name, u.Gold, u.Diamond, u.CurStamina })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound($"玩家 {userUid} 不存在");
        long current = request.Type switch { "Gold" => user.Gold, "Gem" => user.Diamond, _ => user.CurStamina };

        if (affected == 0)
        {
            throw ApiException.BadRequest(amount < 0
                ? $"扣除失败：玩家当前{label}为 {current}，不足以扣除 {-amount}"
                : $"增加失败：玩家当前{label}为 {current}，增加后将超过上限 {max}");
        }

        var before = current - amount;
        _log.Log(LogModules.Player, "ModifyCurrency",
            $"{(amount > 0 ? "增加" : "扣除")}玩家 {user.Name}（{userUid}）{label} {Math.Abs(amount)}：{before} → {current}",
            "Player", userUid.ToString(),
            new { request.Type, Amount = amount, Before = before, After = current, Reason = reason });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CurrencyResultDto(request.Type, before, current);
    }

    [HttpPost("{userUid:long}/level")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> SetLevel(long userUid, SetLevelRequest request, CancellationToken ct)
    {
        var reason = RequireReason(request.Reason);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserUID == userUid, ct)
            ?? throw ApiException.NotFound($"玩家 {userUid} 不存在");

        var before = user.Level;
        if (before == request.Level) throw ApiException.BadRequest($"玩家当前等级已经是 {before}");

        user.Level = request.Level; // 只会 UPDATE Level 这一列
        _log.Log(LogModules.Player, "SetLevel", $"修改玩家 {user.Name}（{userUid}）等级：{before} → {request.Level}",
            "Player", userUid.ToString(), new { Before = before, After = request.Level, Reason = reason });
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{userUid:long}/characters")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<PlayerCharacterDto> AddCharacter(long userUid, AddCharacterRequest request, CancellationToken ct)
    {
        var reason = RequireReason(request.Reason);
        var userName = await GetUserNameAsync(userUid, ct);

        if (await _db.Characters.AnyAsync(c => c.UserUID == userUid && c.TID == request.Tid, ct))
        {
            throw ApiException.Conflict($"玩家已拥有角色 TID {request.Tid}");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var segment = _game.UidSegments;
        var character = await InsertWithAllocatedUidAsync(
            _db.Characters.Select(c => c.CharacterUID), segment.CharacterStart, segment.CharacterEnd, "角色",
            uid => new PlayerCharacter
            {
                CharacterUID = uid,
                UserUID = userUid,
                TID = request.Tid,
                Level = request.Level,
                QualityValue = 1,
            },
            ct);

        var dto = ToCharacterDto(character);
        _log.Log(LogModules.Player, "AddCharacter",
            $"给玩家 {userName}（{userUid}）添加角色 {dto.Code ?? $"TID {dto.Tid}"}（Lv.{dto.Level}）",
            "Player", userUid.ToString(),
            new { request.Tid, request.Level, CharacterUID = character.CharacterUID.ToString(), Reason = reason });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return dto;
    }

    /// <summary>添加普通道具（Kind = ITEM）。玩家已有同 TID 的道具时叠加数量，否则新建一行。</summary>
    [HttpPost("{userUid:long}/items")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<PlayerItemDto> AddItem(long userUid, AddItemRequest request, CancellationToken ct)
    {
        var reason = RequireReason(request.Reason);
        var userName = await GetUserNameAsync(userUid, ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var existingUid = await _db.Inventory
            .Where(i => i.UserUID == userUid && i.TID == request.Tid && i.Kind == InventoryKinds.Item)
            .OrderBy(i => i.ItemUID)
            .Select(i => (long?)i.ItemUID)
            .FirstOrDefaultAsync(ct);

        InventoryItem item;
        long before;
        if (existingUid is { } itemUid)
        {
            var amount = request.Amount;
            var affected = await _db.Inventory
                .Where(i => i.ItemUID == itemUid && i.Amount + amount <= MaxItemAmount)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Amount, i => i.Amount + amount), ct);
            item = await _db.Inventory.AsNoTracking().FirstOrDefaultAsync(i => i.ItemUID == itemUid, ct)
                ?? throw ApiException.Conflict("该道具刚刚被游戏服删除，请重试");
            if (affected == 0)
            {
                throw ApiException.BadRequest($"添加失败：玩家当前持有 {item.Amount} 个，增加后将超过上限 {MaxItemAmount}");
            }
            before = item.Amount - amount;
        }
        else
        {
            var segment = _game.UidSegments;
            item = await InsertWithAllocatedUidAsync(
                _db.Inventory.Select(i => i.ItemUID), segment.ItemStart, segment.ItemEnd, "道具",
                uid => new InventoryItem
                {
                    ItemUID = uid,
                    UserUID = userUid,
                    TID = request.Tid,
                    Kind = InventoryKinds.Item,
                    Amount = request.Amount,
                },
                ct);
            before = 0;
        }

        _log.Log(LogModules.Player, "AddItem",
            $"给玩家 {userName}（{userUid}）添加道具 {request.Tid} ×{request.Amount}：{before} → {item.Amount}",
            "Player", userUid.ToString(),
            new { request.Tid, request.Amount, Before = before, After = item.Amount, ItemUID = item.ItemUID.ToString(), Reason = reason });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToItemDto(item);
    }

    // ------------------------------------------------------------ helpers

    /// <summary>
    /// 在号段内取“当前最大 UID + 1”插入新实例；与游戏服并发分配到同一个 UID 时（主键冲突）换下一个重试。
    /// 必须在事务内调用：EF 会为每次 SaveChanges 建保存点，冲突后回滚到保存点再重试。
    /// </summary>
    private async Task<T> InsertWithAllocatedUidAsync<T>(
        IQueryable<long> existingUids,
        long segmentStart,
        long segmentEnd,
        string what,
        Func<long, T> factory,
        CancellationToken ct) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            var max = await existingUids.Where(uid => uid >= segmentStart && uid <= segmentEnd).MaxAsync(uid => (long?)uid, ct);
            var next = (max ?? segmentStart) + 1;
            if (next > segmentEnd)
            {
                throw ApiException.Conflict($"{what} UID 号段（{segmentStart} - {segmentEnd}）已用尽，请检查配置 Game:UidSegments 是否与游戏服一致");
            }

            var entity = factory(next);
            _db.Add(entity);
            try
            {
                await _db.SaveChangesAsync(ct);
                return entity;
            }
            catch (DbUpdateException ex) when (
                ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                && attempt < UidAllocationRetries)
            {
                _db.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    private async Task EnsureUserExistsAsync(long userUid, CancellationToken ct)
    {
        if (!await _db.Users.AnyAsync(u => u.UserUID == userUid, ct))
        {
            throw ApiException.NotFound($"玩家 {userUid} 不存在");
        }
    }

    private async Task<string> GetUserNameAsync(long userUid, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking()
            .Where(u => u.UserUID == userUid)
            .Select(u => new { u.Name })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound($"玩家 {userUid} 不存在");
        return user.Name ?? "";
    }

    private static string RequireReason(string? reason)
    {
        var value = reason?.Trim() ?? "";
        if (value.Length == 0) throw ApiException.BadRequest("请填写操作原因");
        if (value.Length > 200) throw ApiException.BadRequest("操作原因最多 200 个字符");
        return value;
    }

    private PlayerCharacterDto ToCharacterDto(PlayerCharacter c) => new()
    {
        CharacterUid = c.CharacterUID,
        Tid = c.TID,
        Code = _catalog.FindCharacterCode(c.TID),
        Level = c.Level,
        Exp = c.Exp,
        QualityValue = c.QualityValue,
        RelationshipExp = c.RelationshipExp,
        Favorite = c.Favorite,
        CostumeId = c.CostumeID,
    };

    private static PlayerItemDto ToItemDto(InventoryItem i) => new()
    {
        ItemUid = i.ItemUID,
        Tid = i.TID,
        Kind = i.Kind ?? "",
        Amount = i.Amount,
        Level = i.Level,
        EquipCharUid = i.EquipCharUID,
        IsLock = i.IsLock,
        EndAt = TicksToUtc(i.EndTicks),
    };

    /// <summary>.NET Ticks → UTC 时间；0 或越界值视为“永久”。</summary>
    private static DateTime? TicksToUtc(long ticks)
        => ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>解析游戏服邮件的 RewardListJson（RewardItem[]）。格式不对时返回空列表，不让整个邮箱接口失败。</summary>
    private static List<MailRewardDto> ParseRewards(string? json)
    {
        var result = new List<MailRewardDto>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return result;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) continue;
                var tid = element.TryGetProperty("ItemTID", out var t) && t.TryGetInt32(out var tidValue) ? tidValue : 0;
                var amount = element.TryGetProperty("Amount", out var a) && a.TryGetInt64(out var amountValue) ? amountValue : 0;
                result.Add(new MailRewardDto(tid, amount));
            }
        }
        catch (JsonException)
        {
            // 这封邮件的附件 JSON 不是合法 JSON（不是 GM 后台写入的格式）：按“无附件”展示
        }
        return result;
    }
}
