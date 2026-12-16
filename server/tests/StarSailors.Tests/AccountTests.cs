using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using StarSailors.Database;
using StarSailors.Server.Services;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Packets.Req;
using StarSailors.Shared.Packets.Res;

namespace StarSailors.Tests;

/// <summary>
/// 建号流程验收测试：Character/Login 只建玩家档 → Character/CreateChar 选主角 + 起名 → Character/LoadChar 读存档。
/// 用独立测试库；gm_game_const、gm_table_row 用原始 SQL 建并写入少量夹具数据。
/// </summary>
public static class AccountTests
{
    public static async Task<int> RunAsync()
    {
        string conn = Environment.GetEnvironmentVariable("STARSAILORS_DB_ACCOUNTTEST")
            ?? "Host=127.0.0.1;Port=5432;Database=starsailors_accounttest;Username=postgres;Password=postgres";

        int failures = 0;
        void Check(bool cond, string msg)
        {
            Console.WriteLine((cond ? "[PASS] " : "[FAIL] ") + msg);
            if (!cond) failures++;
        }

        var options = new DbContextOptionsBuilder<GameDbContext>().UseNpgsql(conn).Options;
        var ids = new IdGenerator();
        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
            db.Database.EnsureCreated();
            ids.Initialize(db);
        }
        await SeedConfigAsync(conn);

        PlayerService NewPlayers(GameDbContext db)
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            return new PlayerService(db, ids, new GameServerOptions(), gm,
                new RewardService(db, ids, gm, NullLogger<RewardService>.Instance));
        }
        // 每次调用用新的 DbContext，等同于一次独立请求
        async Task<LoginAccountRes> Login(string token)
        {
            using var db = new GameDbContext(options);
            return await NewPlayers(db).GuestLoginAsync(token, 2);
        }
        async Task<ErrorCode> Create(string suid, string name, uint tid, string lang = null)
        {
            using var db = new GameDbContext(options);
            return await NewPlayers(db).CreateUserAsync(new CreateUserReq { SUID = suid, Name = name, TID = tid, Lang = lang });
        }
        async Task<LoadUserDataRes> Load(string suid)
        {
            using var db = new GameDbContext(options);
            return await NewPlayers(db).BuildLoadUserDataBySuidAsync(suid);
        }
        // 玩家的名字、是否已建角色、角色 TID 列表
        (string Name, bool IsCreated, List<int> Characters) Saved(string suid)
        {
            using var db = new GameDbContext(options);
            var user = db.Users.AsNoTracking().Single(u => u.SUID == long.Parse(suid));
            var chars = db.Characters.AsNoTracking().Where(c => c.UserUID == user.UserUID).OrderBy(c => c.CharacterUID).Select(c => c.TID).ToList();
            return (user.Name, user.IsCreated, chars);
        }

        // ---------- 登录：只建玩家档，没有角色 ----------
        var login = await Login("tok-a");
        string suid = login.AccountData?.SUID;
        Check(login.ErrorCode == ErrorCode.SUCCEED && !string.IsNullOrEmpty(suid) && login.AccountData.IsCreate == 0,
            $"新号登录成功，IsCreate=0（还没建角色；实际 {login.ErrorCode} / {login.AccountData?.IsCreate}）");
        Check(!Saved(suid).IsCreated && Saved(suid).Characters.Count == 0, "登录后有玩家档，但没有任何角色（不再塞占位角色 11010）");
        Check((await Load(suid)).ErrorCode == ErrorCode.REQUIRE_CREATE_CHARACTER, "没建角色就读存档：REQUIRE_CREATE_CHARACTER");

        var again = await Login("tok-a");
        Check(again.AccountData.SUID == suid && again.AccountData.IsCreate == 0, "没建角色就退出，再登录还是同一个 SUID、IsCreate=0");

        // ---------- 建角色：参数不对都拒绝，什么都不改 ----------
        string before = Saved(suid).ToString();
        Check(await Create("abc", "Sailor", 1101) == ErrorCode.INVALID_PARAM, "SUID 不是数字：INVALID_PARAM");
        Check(await Create(null, "Sailor", 1101) == ErrorCode.INVALID_PARAM, "没带 SUID：INVALID_PARAM");
        Check(await Create("999999", "Sailor", 1101) == ErrorCode.NOT_FIND_USER, "SUID 不存在：NOT_FIND_USER（不会回退到别的玩家）");
        Check(await Create(suid, "", 1101) == ErrorCode.INVALID_PARAM, "名字为空：INVALID_PARAM");
        Check(await Create(suid, "   ", 1101) == ErrorCode.INVALID_PARAM, "名字全是空格：INVALID_PARAM");
        Check(await Create(suid, "ab", 1101) == ErrorCode.INVALID_PARAM, "名字 2 个英文字符（下限 3）：INVALID_PARAM");
        Check(await Create(suid, new string('a', 25), 1101) == ErrorCode.INVALID_PARAM, "名字 25 个字符（上限 24）：INVALID_PARAM");
        Check(await Create(suid, "Sai\nlor", 1101) == ErrorCode.INVALID_PARAM, "名字里有换行：INVALID_PARAM");
        Check(await Create(suid, "Sailor", 0) == ErrorCode.INVALID_TID, "没选主角：INVALID_TID");
        Check(await Create(suid, "Sailor", 1102) == ErrorCode.INVALID_TID, "选转职后的主角 1102（TIER 2）：INVALID_TID");
        Check(await Create(suid, "Sailor", 1310) == ErrorCode.INVALID_TID, "选伙伴 1310：INVALID_TID");
        Check(await Create(suid, "Sailor", 11010) == ErrorCode.INVALID_TID, "选数值表里没有的 11010：INVALID_TID");
        Check(Saved(suid).ToString() == before, "以上请求之后玩家档完全没变，没有建出角色");

        // ---------- 建角色：女主角 + 中文名 ----------
        Check(await Create(suid, "  小明  ", 1201, lang: "7") == ErrorCode.SUCCEED, "选女主角 1201、名字“小明”（两个汉字）：成功");
        var saved = Saved(suid);
        Check(saved.IsCreated && saved.Name == "小明" && saved.Characters.SequenceEqual(new[] { 1201 }), $"玩家档：已建角色、名字去掉了首尾空格、只有主角 1201（实际 {saved.Name} / {string.Join(",", saved.Characters)}）");

        var load = await Load(suid);
        var hero = load.CharMap?.Values.SingleOrDefault();
        Check(load.ErrorCode == ErrorCode.SUCCEED && hero != null && hero.TID == 1201 && hero.Level == 1 && hero.QualityValue == 1,
            $"读存档成功，CharMap 里是 1 级的主角 1201（实际 {load.ErrorCode} / {hero?.TID}）");
        Check(hero != null && hero.SkillList.Select(s => s.SkillTID).OrderBy(t => t).SequenceEqual(new uint[] { 110101, 110102, 110103, 110104, 110105 })
                && hero.SkillList.All(s => s.Level == 1),
            "主角带技能组 1101 的 5 个技能（男女主角共用），各 1 级");
        Check(load.Profile.UserName == "小明" && load.UserOption.Lang == "7", "存档里的名字和语言是建角色时填的");

        login = await Login("tok-a");
        Check(login.AccountData.SUID == suid && login.AccountData.IsCreate == 1, "建完角色再登录：IsCreate=1");

        // 已经建过角色再发一次：不改任何东西
        Check(await Create(suid, "Other", 1101) == ErrorCode.SUCCEED, "已建角色的玩家再发一次建角色：返回成功");
        Check(Saved(suid).ToString() == saved.ToString(), "但名字和主角都没变，也没有多出角色");

        // ---------- 男主角 + 英文名 ----------
        string suidB = (await Login("tok-b")).AccountData.SUID;
        Check(suidB != suid && await Create(suidB, "Tom", 1101) == ErrorCode.SUCCEED && Saved(suidB).Characters.SequenceEqual(new[] { 1101 }),
            "另一个号选男主角 1101、名字 Tom（3 个字符）：成功");
        Check(Saved(suid).Characters.SequenceEqual(new[] { 1201 }), "不影响第一个号");

        // ---------- 并发：同一个新号同时发 20 次建角色 ----------
        string suidC = (await Login("tok-c")).AccountData.SUID;
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => Create(suidC, "Racer" + i, 1101))));
        Check(results.All(r => r == ErrorCode.SUCCEED) && Saved(suidC).Characters.Count == 1,
            $"并发 20 次建角色都返回成功，但只建出 1 个主角（实际 {Saved(suidC).Characters.Count} 个）");

        // 建角色是先锁玩家行再判断“建没建过”的（上面的并发测试窗口很窄，这里直接验证）：
        // 另一个事务锁着这一行并把它标成已建角色、还没提交时发来建角色请求；
        // 请求必须等到那个事务提交、看到“已建”后什么都不做。如果它不等锁，就会按“没建过”多建一个主角。
        string suidE = (await Login("tok-e")).AccountData.SUID;
        string nameE = Saved(suidE).Name;
        await using (var holder = new NpgsqlConnection(conn))
        {
            await holder.OpenAsync();
            await using var holderTx = await holder.BeginTransactionAsync();
            await using (var cmd = holder.CreateCommand())
            {
                cmd.Transaction = holderTx;
                cmd.CommandText =
                    $"SELECT 1 FROM game_user WHERE \"SUID\" = {long.Parse(suidE)} FOR UPDATE; " +
                    $"UPDATE game_user SET \"IsCreated\" = true WHERE \"SUID\" = {long.Parse(suidE)}";
                await cmd.ExecuteNonQueryAsync();
            }
            var pending = Task.Run(() => Create(suidE, "Locked", 1101));
            bool waited = await Task.WhenAny(pending, Task.Delay(700)) != pending;
            await holderTx.CommitAsync();
            var code = await pending;
            var savedE = Saved(suidE);
            Check(waited && code == ErrorCode.SUCCEED && savedE.Characters.Count == 0 && savedE.Name == nameE,
                $"建角色先等玩家行的锁、再判断是否已建：另一个事务先建完时它不再建第二个主角（等待 {waited} / 角色 {savedE.Characters.Count} 个 / 名字 {savedE.Name}）");
        }

        // ---------- 数值表读不到名字长度时用兜底值 ----------
        await TestSupport.ExecAsync(conn, "DELETE FROM gm_game_const");
        string suidD = (await Login("tok-d")).AccountData.SUID;
        Check(await Create(suidD, "ab", 1101) == ErrorCode.INVALID_PARAM && await Create(suidD, "abc", 1101) == ErrorCode.SUCCEED,
            "gm_game_const 里没有名字长度时按 3 ~ 24 处理");

        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "==== 建号 全部通过 ====" : $"==== 建号 失败 {failures} 项 ====");
        return failures;
    }

    private static async Task SeedConfigAsync(string conn)
    {
        await TestSupport.ExecAsync(conn,
            "CREATE TABLE gm_game_const (\"Key\" varchar(64) PRIMARY KEY, \"Value1\" bigint NOT NULL DEFAULT 0, " +
            "\"Value2\" bigint NOT NULL DEFAULT 0, \"Value3\" bigint NOT NULL DEFAULT 0, \"Description\" text NOT NULL DEFAULT '', " +
            "\"UpdatedBy\" varchar(32), \"UpdatedAt\" timestamptz)");
        await TestSupport.ExecAsync(conn,
            "INSERT INTO gm_game_const (\"Key\",\"Value1\") VALUES ('TEXTUSERNAMEMINCOUNT', 3), ('TEXTUSERNAMEMAXCOUNT', 24)");
        await TestSupport.CreateTableRowTableAsync(conn);

        var rows = new List<(string Table, string Json)>
        {
            // 主角：1101 男 / 1201 女是初始职业（TIER 1），共用技能组 1101；1102 是转职后的形态
            ("TCharacter", "{\"ID\":1101,\"CharacterType\":\"HERO\",\"GenderType\":\"MAN\",\"QualityType\":\"TIER\",\"QualityValue\":1,\"AcquireLevel\":1,\"SkillGroupID\":1101,\"CharacterPieceID\":0}"),
            ("TCharacter", "{\"ID\":1201,\"CharacterType\":\"HERO\",\"GenderType\":\"WOMAN\",\"QualityType\":\"TIER\",\"QualityValue\":1,\"AcquireLevel\":1,\"SkillGroupID\":1101,\"CharacterPieceID\":0}"),
            ("TCharacter", "{\"ID\":1102,\"CharacterType\":\"HERO\",\"GenderType\":\"MAN\",\"QualityType\":\"TIER\",\"QualityValue\":2,\"AcquireLevel\":60,\"SkillGroupID\":1102,\"CharacterPieceID\":0}"),
            ("TCharacter", "{\"ID\":1310,\"CharacterType\":\"COWORKER\",\"GenderType\":\"WOMAN\",\"QualityType\":\"GRADE\",\"QualityValue\":3,\"AcquireLevel\":1,\"SkillGroupID\":1310,\"CharacterPieceID\":31310}"),
            ("TSkill", "{\"ID\":110201,\"GroupID\":1102,\"SkillType\":\"NORMAL\",\"Level\":1,\"UnlockQualityType\":\"NONE\",\"UnlockQualityValue\":0}"),
            ("TSkill", "{\"ID\":131001,\"GroupID\":1310,\"SkillType\":\"NORMAL\",\"Level\":1,\"UnlockQualityType\":\"NONE\",\"UnlockQualityValue\":0}"),
        };
        // 主角技能组 1101：普攻、主动×2、必杀、破防，都没有解锁条件（和正式数据的结构一致）
        string[] types = { "NORMAL", "ACTIVE", "ACTIVE", "ULTIMATE", "BREAK" };
        for (int i = 0; i < types.Length; i++)
        {
            rows.Add(("TSkill", $"{{\"ID\":{110101 + i},\"GroupID\":1101,\"SkillType\":\"{types[i]}\",\"Level\":1,\"UnlockQualityType\":\"NONE\",\"UnlockQualityValue\":0}}"));
        }
        await TestSupport.InsertTableRowsAsync(conn, rows);
    }
}
