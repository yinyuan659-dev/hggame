using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Shared.Constants;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;
using StarSailors.Shared.Packets.Res;
using DbCharacter = StarSailors.Database.Entities.PlayerCharacter;
using ModelCharacter = StarSailors.Shared.Models.Character;

namespace StarSailors.Server.Services;

/// <summary>
/// 玩家账号与存档服务：游客登录、初始数据创建、全量存档组装。
/// 输出对象为生成的客户端包类型（<see cref="LoginAccountRes"/> / <see cref="LoadUserDataRes"/> 等）。
/// </summary>
public sealed class PlayerService
{
    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly GameServerOptions _opt;
    private readonly GmBridge _gm;

    public PlayerService(GameDbContext db, IdGenerator ids, GameServerOptions opt, GmBridge gm)
    {
        _db = db;
        _ids = ids;
        _opt = opt;
        _gm = gm;
    }

    // ---------------- 登录 ----------------

    /// <summary>游客登录：按 token 查/建账号，并保证默认服拥有一个 User 档。</summary>
    public async Task<LoginAccountRes> GuestLoginAsync(string token, int platform)
    {
        var key = string.IsNullOrEmpty(token) ? Guid.NewGuid().ToString("N") : token;
        bool isCreate = false;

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
            isCreate = true;
        }
        else
        {
            account.LastLoginTime = DateTime.UtcNow;
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.AccountUID == account.AccountUID);
        if (user == null)
        {
            user = CreateInitialUser(account);
            isCreate = true;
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
                IsCreate = (byte)(isCreate ? 1 : 0),
                EncryptKey = Encoding.UTF8.GetBytes(account.EncryptKey),
                EncryptIv = Encoding.UTF8.GetBytes(account.EncryptIv),
                AppGuardUCID = account.AppGuardUCID,
            },
        };
    }

    /// <summary>创建新玩家及其初始数据（货币、体力、起始角色、欢迎邮件）。</summary>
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

        _db.Characters.Add(new DbCharacter
        {
            CharacterUID = _ids.NextCharUid(),
            UserUID = user.UserUID,
            TID = 11010,
            Level = 1,
            QualityValue = 1,
        });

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
            NextDailyResetTicks = NextDailyReset(now).Ticks,
            NextWeeklyResetTicks = NextWeeklyReset(now).Ticks,
            NextMonthlyResetTicks = NextMonthlyReset(now).Ticks,
            NextShopDailyResetTicks = NextDailyReset(now).Ticks,
            NextShopWeeklyResetTicks = NextWeeklyReset(now).Ticks,
            NextShopMonthlyResetTicks = NextMonthlyReset(now).Ticks,
        };

        res.StaminaList.Add(stamina);

        // 货币（以 Item 形式进 ItemMap，key 为货币 TID）
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_GOLD, user.Gold);
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_DIA, user.Diamond);
        AddCurrency(res.ItemMap, ConstTid.ITEM_CURRENCY_CASH, user.Cash);

        // 角色
        foreach (var c in chars)
        {
            res.CharMap[(ulong)c.CharacterUID] = new ModelCharacter
            {
                CharacterUID = (ulong)c.CharacterUID,
                TID = (uint)c.TID,
                Level = (ushort)c.Level,
                Exp = (uint)c.Exp,
                QualityValue = (uint)c.QualityValue,
                Favorite = (byte)(c.Favorite ? 1 : 0),
                CostumeID = (uint)c.CostumeID,
            };
        }

        // 默认队伍
        res.TeamList.Add(new TeamInfo { TeamNo = 0, ContentID = 0, IsSelected = true });

        return res;
    }

    // ---------------- helpers ----------------

    private static void AddCurrency(Dictionary<ulong, Item> map, uint tid, long amount)
    {
        map[tid] = new Item
        {
            ItemUID = tid,
            TID = tid,
            Amount = (int)Math.Min(amount, int.MaxValue),
            Status = EItemStatus.NORMAL,
        };
    }

    private static DateTime NextDailyReset(DateTime now)
        => new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);

    private static DateTime NextWeeklyReset(DateTime now)
    {
        int daysUntilMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0) daysUntilMonday = 7;
        return new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(daysUntilMonday);
    }

    private static DateTime NextMonthlyReset(DateTime now)
        => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
}
