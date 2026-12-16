using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Shared.Constants;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;
using StarSailors.Shared.Packets.Req;
using StarSailors.Shared.Packets.Res;

namespace StarSailors.Server.Services;

/// <summary>
/// 玩家账号与存档服务：游客登录、建角色、全量存档组装。
/// 输出对象为生成的客户端包类型（<see cref="LoginAccountRes"/> / <see cref="LoadUserDataRes"/> 等）。
///
/// 建号分两步，和客户端的流程对应：
///   1. Character/Login：建账号和玩家档（分配 SUID、初始货币和体力），这时还没有角色；
///   2. Character/CreateChar：客户端在选主角画面（男 / 女 + 起名）点确定后发来主角 TID 和名字，这里才建主角。
/// 没建角色的玩家读存档会得到 REQUIRE_CREATE_CHARACTER。
///
/// ⚠ <c>AccountInfo.IsCreate</c> 的含义是推定的：按“这个玩家是否已经建过角色”下发（新号 0，建完之后 1）。
/// 依据是它和 Favorite 一样是 byte（像是存档里的状态而不是一次性的标记），而且客户端自己另有一个
/// JustNowCreateUser 标记“刚刚建的号”。没有抓包对照；如果客户端的理解相反，改 <see cref="GuestLoginAsync"/> 里的一行。
/// </summary>
public sealed class PlayerService
{
    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly GameServerOptions _opt;
    private readonly GmBridge _gm;
    private readonly RewardService _rewards;

    /// <summary>名字长度的兜底值，数值表读不到 TEXTUSERNAMEMINCOUNT / TEXTUSERNAMEMAXCOUNT 时用（和数值表里的值相同）。</summary>
    private const int DefaultNameMin = 3;
    private const int DefaultNameMax = 24;

    public PlayerService(GameDbContext db, IdGenerator ids, GameServerOptions opt, GmBridge gm, RewardService rewards)
    {
        _db = db;
        _ids = ids;
        _opt = opt;
        _gm = gm;
        _rewards = rewards;
    }

    // ---------------- 登录 ----------------

    /// <summary>游客登录：按 token 查/建账号，并保证有一个玩家档（角色要等 Character/CreateChar 才建）。</summary>
    public async Task<LoginAccountRes> GuestLoginAsync(string token, int platform)
    {
        var key = string.IsNullOrEmpty(token) ? Guid.NewGuid().ToString("N") : token;

        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Token == key);

        // 封号检查：GM 后台维护 account.IsBlocked（含 ban_record 到期判定）。封禁中直接拒绝登录。
        if (account != null && await _gm.IsAccountBannedAsync(account.AccountUID))
        {
            return new LoginAccountRes { ErrorCode = ErrorCode.BLOCKED_ACCESS_USER };
        }

        if (account == null)
        {
            account = new Account
            {
                AccountUID = _ids.NextGlobalId(),
                DID = key,
                Token = key,
                Platform = platform,
                EncryptKey = Guid.NewGuid().ToString("N"),
                EncryptIv = Guid.NewGuid().ToString("N").Substring(0, 16),
                AppGuardUCID = Guid.NewGuid().ToString("N"),
                CreateTime = DateTime.UtcNow,
                LastLoginTime = DateTime.UtcNow,
            };
            _db.Accounts.Add(account);
        }
        else
        {
            account.LastLoginTime = DateTime.UtcNow;
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.AccountUID == account.AccountUID);
        if (user == null)
        {
            user = CreateInitialUser(account);
        }
        else
        {
            user.LastLoginTime = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();

        return new LoginAccountRes
        {
            ErrorCode = ErrorCode.SUCCEED,
            AccountData = new AccountInfo
            {
                UID = (ulong)account.AccountUID,
                SUID = user.SUID.ToString(),
                IsCreate = (byte)(user.IsCreated ? 1 : 0),
                EncryptKey = Encoding.UTF8.GetBytes(account.EncryptKey),
                EncryptIv = Encoding.UTF8.GetBytes(account.EncryptIv),
                AppGuardUCID = account.AppGuardUCID,
            },
        };
    }

    /// <summary>创建新玩家档及其初始数据（货币、体力、欢迎邮件）。主角不在这里建，见 <see cref="CreateUserAsync"/>。</summary>
    public User CreateInitialUser(Account account)
    {
        var user = new User
        {
            UserUID = _ids.NextGlobalId(),
            AccountUID = account.AccountUID,
            SUID = _ids.NextGlobalId(),
            ServerUID = _opt.ServerUID,
            Name = "Sailor" + (account.AccountUID % 100000),
            Level = 1,
            Gold = 10000,
            Diamond = 1200,
            Cash = 0,
            Lang = 4,
            Sound = 1,
            Country = 86,
            CurStamina = 120,
            MaxStamina = 120,
            StaminaUpdateTime = DateTime.UtcNow,
            CreateTime = DateTime.UtcNow,
            LastLoginTime = DateTime.UtcNow,
        };
        _db.Users.Add(user);

        _db.Mails.Add(new MailEntity
        {
            MailUID = _ids.NextGlobalId(),
            UserUID = user.UserUID,
            MailTID = 1,
            Title = "Welcome, Sailor!",
            Message = "欢迎来到星界旅人。祝航程愉快！",
            RewardListJson = "[]",
            Sender = (int)EMailSender.SYSTEM,
            CreateTime = DateTime.UtcNow,
            ExpireTime = DateTime.UtcNow.AddDays(30),
        });

        return user;
    }

    // ---------------- 建角色 ----------------

    /// <summary>
    /// Character/CreateChar：给还没建角色的玩家建主角并定名字。成功返回 SUCCEED，之后由调用方下发全量存档。
    ///
    /// - 主角只能是数值表里的初始职业主角（TCharacter：CharacterType=HERO 且 TIER 1，现在是男 1101 / 女 1201）；
    ///   其余主角 TID 是转职后的形态，不能直接选。
    /// - 名字去掉首尾空白后，长度要在 TEXTUSERNAMEMINCOUNT ~ TEXTUSERNAMEMAXCOUNT（3 ~ 24）之间，不能含控制字符。
    ///   客户端自己会先按这两个值拦一遍，但它是按字符数算还是把中日韩文字算 2 个不清楚，
    ///   所以这里取两种算法里宽的那边（下限按“非 ASCII 算 2”，上限按字符数），只挡明显不合理的名字。
    ///   名字不要求唯一（错误码里只有公会重名，没有玩家重名）；敏感词表不在数值表里，没有过滤。
    /// - 已经建过角色的玩家再发一次：什么都不改，照样返回成功（客户端超时重发时不会卡在登录）。
    /// </summary>
    public async Task<ErrorCode> CreateUserAsync(CreateUserReq req, CancellationToken ct = default)
    {
        if (req == null || !long.TryParse(req.SUID, NumberStyles.None, CultureInfo.InvariantCulture, out long suid))
        {
            return ErrorCode.INVALID_PARAM;
        }

        string name = (req.Name ?? "").Trim();
        var consts = await _gm.GetGameConstsAsync(ct);
        long nameMin = consts.TryGetValue("TEXTUSERNAMEMINCOUNT", out var min) && min.V1 > 0 ? min.V1 : DefaultNameMin;
        long nameMax = consts.TryGetValue("TEXTUSERNAMEMAXCOUNT", out var max) && max.V1 > 0 ? max.V1 : DefaultNameMax;
        int nameLength = new StringInfo(name).LengthInTextElements;
        int nameWidth = nameLength + name.Count(c => c > 0x7F && !char.IsLowSurrogate(c));
        bool nameOk = nameWidth >= nameMin && nameLength <= nameMax && !name.Any(char.IsControl);

        // 配置在进事务之前读好
        var errors = new Dictionary<int, string>();
        var heroes = req.TID is > 0 and <= int.MaxValue
            ? await _rewards.LoadCharactersAsync(new[] { (int)req.TID }, errors, ct)
            : new Dictionary<int, GrantCharacter>();

        // 锁住玩家行：同一个玩家并发发两次建角色，只会建出一个主角
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var user = (await _db.Users
            .FromSqlInterpolated($"SELECT * FROM game_user WHERE \"SUID\" = {suid} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (user == null) return ErrorCode.NOT_FIND_USER;
        if (user.IsCreated) return ErrorCode.SUCCEED;

        if (!nameOk) return ErrorCode.INVALID_PARAM;
        if (!heroes.TryGetValue((int)req.TID, out var hero) || hero.CharacterType != "HERO" || hero.QualityValue != 1)
        {
            return ErrorCode.INVALID_TID;
        }

        _rewards.CreateCharacter(user.UserUID, hero);
        user.Name = name;
        user.IsCreated = true;
        // 语言 / 语音 / 国家：存档里是数字。客户端发来的格式没见过，能当数字读就存，读不了就保留默认值。
        if (int.TryParse(req.Lang, out int lang)) user.Lang = lang;
        if (int.TryParse(req.Sound, out int sound)) user.Sound = sound;
        if (int.TryParse(req.Country, out int country)) user.Country = country;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ErrorCode.SUCCEED;
    }

    // ---------------- 全量存档 ----------------

    public async Task<long> ResolveUserUidBySuidAsync(string suid)
    {
        if (long.TryParse(suid, out var s))
        {
            var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.SUID == s);
            if (u != null) return u.UserUID;
        }
        // 回退：无 SUID 时取该连接最近账号（便于联调）
        var any = await _db.Users.AsNoTracking().OrderByDescending(x => x.LastLoginTime).FirstOrDefaultAsync();
        return any?.UserUID ?? 0;
    }

    public async Task<LoadUserDataRes> BuildLoadUserDataBySuidAsync(string suid)
    {
        var uid = await ResolveUserUidBySuidAsync(suid);
        if (uid == 0) return new LoadUserDataRes { ErrorCode = ErrorCode.NOT_FIND_USER };
        return await BuildLoadUserDataAsync(uid);
    }

    public async Task<LoadUserDataRes> BuildLoadUserDataAsync(long userUid)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserUID == userUid);
        if (user == null) return new LoadUserDataRes { ErrorCode = ErrorCode.NOT_FIND_USER };
        if (!user.IsCreated) return new LoadUserDataRes { ErrorCode = ErrorCode.REQUIRE_CREATE_CHARACTER };

        var chars = await _db.Characters.AsNoTracking().Where(c => c.UserUID == userUid).ToListAsync();

        var now = DateTime.UtcNow;
        var stamina = new Stamina
        {
            ItemTID = ConstTid.ITEM_STAMINA,
            CurStamina = user.CurStamina,
            MaxStamina = user.MaxStamina,
            StaminaMaxTicks = now.AddHours(2).Ticks,
            RegenTimeTicks = now.Ticks,
        };

        var res = new LoadUserDataRes
        {
            ErrorCode = ErrorCode.SUCCEED,
            AppGuardStatus = 1,
            UserData = new UserInfo
            {
                UserUID = (ulong)user.UserUID,
                AccountUID = (ulong)user.AccountUID,
                SUID = user.SUID.ToString(),
                BattleSpeed = 1,
                SelectedTeam = 0,
                StaminaList = new List<Stamina> { stamina },
            },
            Profile = new UserProfile
            {
                SUID = user.SUID.ToString(),
                AccountUID = (ulong)user.AccountUID,
                UserUID = (ulong)user.UserUID,
                UserName = user.Name,
                Level = (ushort)user.Level,
                Exp = (uint)user.Exp,
                LoginTicks = now.Ticks,
            },
            UserOption = new Option
            {
                Lang = user.Lang.ToString(),
                Sound = user.Sound.ToString(),
                Country = user.Country.ToString(),
            },
            CurrentTicks = now.Ticks,
            NextDailyResetTicks = ResetSchedule.NextDaily(now).Ticks,
            NextWeeklyResetTicks = ResetSchedule.NextWeekly(now).Ticks,
            NextMonthlyResetTicks = ResetSchedule.NextMonthly(now).Ticks,
            NextShopDailyResetTicks = ResetSchedule.NextDaily(now).Ticks,
            NextShopWeeklyResetTicks = ResetSchedule.NextWeekly(now).Ticks,
            NextShopMonthlyResetTicks = ResetSchedule.NextMonthly(now).Ticks,
        };

        res.StaminaList.Add(stamina);

        // 货币（以 Item 形式进 ItemMap，key 为货币 TID）
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_GOLD, user.Gold);
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_DIA, user.Diamond);
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_CASH, user.Cash);

        // 背包：可堆叠道具，以及记忆碎片 / 防具 / 神器实例（商店购买等发放的）
        var inventory = await _db.Inventory.AsNoTracking()
            .Where(i => i.UserUID == userUid)
            .ToListAsync();
        foreach (var i in inventory)
        {
            ulong uid = (ulong)i.ItemUID;
            switch (i.Kind)
            {
                case InventoryKind.Item:
                    if (i.Amount > 0) res.ItemMap[uid] = InventoryItemModel(i);
                    break;
                case InventoryKind.MemoryPiece:
                    res.MemoryPieceMap[uid] = RewardService.ToMemoryPiece(i);
                    break;
                case InventoryKind.Equipment:
                    res.EquipmentMap[uid] = RewardService.ToEquipment(i);
                    break;
                case InventoryKind.Artifact:
                    res.ArtifactMap[uid] = RewardService.ToArtifact(i);
                    break;
            }
        }

        // 角色
        foreach (var c in chars)
        {
            res.CharMap[(ulong)c.CharacterUID] = RewardService.ToCharacter(c);
        }

        // 默认队伍
        res.TeamList.Add(new TeamInfo { TeamNo = 0, ContentID = 0, IsSelected = true });

        return res;
    }

    // ---------------- helpers ----------------

    private static void AddCurrency(Dictionary<ulong, Item> map, uint tid, long amount)
        => map[tid] = CurrencyItem(tid, amount);

    /// <summary>存在 game_user 列里的货币（金币/钻石/现金）对应的客户端 Item：ItemUID 约定等于货币 TID。</summary>
    internal static Item CurrencyItem(uint tid, long amount) => new()
    {
        ItemUID = tid,
        TID = tid,
        Amount = (int)Math.Min(amount, int.MaxValue),
        Status = EItemStatus.NORMAL,
    };

    /// <summary>inventory 里的可堆叠道具对应的客户端 Item。</summary>
    internal static Item InventoryItemModel(InventoryItem row) => new()
    {
        ItemUID = (ulong)row.ItemUID,
        TID = (uint)row.TID,
        Amount = (int)Math.Min(row.Amount, int.MaxValue),
        EndTicks = row.EndTicks,
        IsLock = row.IsLock,
        Status = EItemStatus.NORMAL,
    };
}
