using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Server.Services;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Packets.Req;
using StarSailors.Shared.Packets.Res;

namespace StarSailors.Tests;

/// <summary>
/// 抽卡验收测试：
///   1. 掷骰规则（GachaPool，不碰数据库）：各品质概率、UP 占比、十连保底位、配置校验；
///   2. Gacha/Use 的业务逻辑（直接调 GachaService）：扣费 / 发角色 / 重复角色折算碎片 / 发记忆碎片 /
///      附赠道具 / 点数与次数 / 次数上限 / 各种拒绝情况不扣费 / 并发，以及全量存档里的卡池状态和角色技能；
///   3. Gacha/PointUse：用点数换角色 / 记忆碎片、已有角色折算、点数不足、并发。
/// 用独立测试库；gm_gacha_banner、gm_gacha_rate、gm_table_row 用原始 SQL 建并写入少量夹具数据
/// （表结构与 GM 后台、tools/import_tabledata.py 建的一致）。
/// </summary>
public static class GachaTests
{
    private const long Uid = 1;
    private const long Uid2 = 2;
    private const long Uid3 = 3;

    private const int Ticket = 2502;        // 角色池的抽卡道具，每抽 1 个
    private const int MemoryTicket = 2507;  // 记忆券池的抽卡道具，每抽 20 个
    private const int BondFragment = 2503;  // 附赠道具

    public static async Task<int> RunAsync()
    {
        int failures = 0;
        void Check(bool cond, string msg)
        {
            Console.WriteLine((cond ? "[PASS] " : "[FAIL] ") + msg);
            if (!cond) failures++;
        }

        RunPoolTests(Check);
        await RunServiceTestsAsync(Check);

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "==== 抽卡 全部通过 ====" : $"==== 抽卡 失败 {failures} 项 ====");
        return failures;
    }

    // =====================================================================
    // 掷骰规则
    // =====================================================================

    private static void RunPoolTests(Action<bool, string> Check)
    {
        // 和正式 UP 池同样的结构：2 星角色 3 个（1 个副 UP），3 星角色 2 个（1 个 UP），
        // 3 星记忆碎片 2 个（没有 UP），4 星 2 个（1 个副 UP），5 星 3 个（1 个 UP）
        var entries = new List<GachaPoolEntry>
        {
            new(1, GachaRewardKind.Character, 1301, 2, false, true),
            new(2, GachaRewardKind.Character, 1302, 2, false, false),
            new(3, GachaRewardKind.Character, 1303, 2, false, false),
            new(4, GachaRewardKind.Character, 1310, 3, true, false),
            new(5, GachaRewardKind.Character, 1311, 3, false, false),
            new(6, GachaRewardKind.MemoryPiece, 40301, 3, false, false),
            new(7, GachaRewardKind.MemoryPiece, 40302, 3, false, false),
            new(8, GachaRewardKind.MemoryPiece, 40401, 4, false, true),
            new(9, GachaRewardKind.MemoryPiece, 40402, 4, false, false),
            new(10, GachaRewardKind.MemoryPiece, 40501, 5, true, false),
            new(11, GachaRewardKind.MemoryPiece, 40502, 5, false, false),
            new(12, GachaRewardKind.MemoryPiece, 40503, 5, false, false),
        };
        var once = new List<GachaRateSlot>
        {
            new(GachaRewardKind.Character, 2, 1700, 5000),
            new(GachaRewardKind.Character, 3, 200, 5000),
            new(GachaRewardKind.MemoryPiece, 3, 7600, 0),
            new(GachaRewardKind.MemoryPiece, 4, 400, 5000),
            new(GachaRewardKind.MemoryPiece, 5, 100, 5000),
        };
        var tenth = new List<GachaRateSlot>
        {
            new(GachaRewardKind.Character, 2, 1700, 5000),
            new(GachaRewardKind.Character, 3, 200, 5000),
            new(GachaRewardKind.MemoryPiece, 4, 8000, 5000),
            new(GachaRewardKind.MemoryPiece, 5, 100, 5000),
        };

        var pool = GachaPool.Create(entries, once, tenth, out string error);
        Check(pool != null && error == null, $"掷骰规则：正常配置可以建立（{error ?? "无错误"}）");
        if (pool == null) return;
        Check(pool.SupportsTen && pool.Entries.Count == entries.Count, "掷骰规则：支持十连，12 个奖品都可能抽到");

        // 观测占比和期望占比的差在 5 个标准差以内算吻合（随机种子固定，结果可重复）
        static bool Near(long hits, long total, double expected)
        {
            double sd = Math.Sqrt(expected * (1 - expected) / total);
            return Math.Abs((double)hits / total - expected) < 5 * sd;
        }

        // ---- 单抽 20 万次 ----
        const int N = 200_000;
        var rng = new Random(20261206);
        var hits = new Dictionary<int, int>();
        for (int i = 0; i < N; i++)
        {
            var e = pool.Roll(1, rng)[0];
            hits[e.Tid] = hits.GetValueOrDefault(e.Tid) + 1;
        }
        int Slot(GachaRewardKind kind, int quality)
            => entries.Where(e => e.Kind == kind && e.Quality == quality).Sum(e => hits.GetValueOrDefault(e.Tid));

        int char2 = Slot(GachaRewardKind.Character, 2), char3 = Slot(GachaRewardKind.Character, 3);
        int mp3 = Slot(GachaRewardKind.MemoryPiece, 3), mp4 = Slot(GachaRewardKind.MemoryPiece, 4), mp5 = Slot(GachaRewardKind.MemoryPiece, 5);
        Check(Near(char2, N, 0.17) && Near(char3, N, 0.02) && Near(mp3, N, 0.76) && Near(mp4, N, 0.04) && Near(mp5, N, 0.01),
            $"单抽各品质占比吻合 17% / 2% / 76% / 4% / 1%（实际 {100.0 * char2 / N:F2}% / {100.0 * char3 / N:F2}% / {100.0 * mp3 / N:F2}% / {100.0 * mp4 / N:F2}% / {100.0 * mp5 / N:F2}%）");
        Check(Near(hits[1310], char3, 0.5) && Near(hits[1311], char3, 0.5),
            $"3 星角色里 UP 角色占一半（UP {hits[1310]} / 非 UP {hits[1311]}）");
        Check(Near(hits[1301], char2, 0.5) && Near(hits[1302], char2, 0.25) && Near(hits[1303], char2, 0.25),
            $"2 星角色里副 UP 占一半，其余两个平分另一半（{hits[1301]} / {hits[1302]} / {hits[1303]}）");
        Check(Near(hits[40501], mp5, 0.5) && Near(hits[40502], mp5, 0.25) && Near(hits[40503], mp5, 0.25),
            $"5 星记忆碎片里 UP 占一半，其余两个平分另一半（{hits[40501]} / {hits[40502]} / {hits[40503]}）");
        Check(Near(hits[40301], mp3, 0.5) && Near(hits[40302], mp3, 0.5),
            $"没有 UP 的 3 星记忆碎片等概率（{hits[40301]} / {hits[40302]}）");

        // ---- 十连 2 万次：前九抽走普通概率，最后一抽是保底位 ----
        const int Tens = 20_000;
        int lastMp3 = 0, lastMp4 = 0, firstNineMp3 = 0;
        for (int i = 0; i < Tens; i++)
        {
            var ten = pool.Roll(10, rng);
            firstNineMp3 += ten.Take(9).Count(e => e.Kind == GachaRewardKind.MemoryPiece && e.Quality == 3);
            var last = ten[9];
            if (last.Kind == GachaRewardKind.MemoryPiece && last.Quality == 3) lastMp3++;
            if (last.Kind == GachaRewardKind.MemoryPiece && last.Quality == 4) lastMp4++;
        }
        Check(lastMp3 == 0, $"十连最后一抽从不出 3 星记忆碎片（{Tens} 次十连里出了 {lastMp3} 次）");
        Check(Near(lastMp4, Tens, 0.80), $"十连最后一抽 4 星记忆碎片占 80%（实际 {100.0 * lastMp4 / Tens:F2}%）");
        Check(Near(firstNineMp3, Tens * 9, 0.76), $"十连前九抽 3 星记忆碎片仍占 76%（实际 {100.0 * firstNineMp3 / (Tens * 9):F2}%）");

        // ---- 配置校验 ----
        var badSum = once.Select(s => s.Quality == 2 ? s with { Rate = 1600 } : s).ToList();
        Check(GachaPool.Create(entries, badSum, tenth, out error) == null && error != null, $"概率合计不是 10000 时拒绝（{error}）");

        var noGrade3 = entries.Where(e => !(e.Kind == GachaRewardKind.Character && e.Quality == 3)).ToList();
        Check(GachaPool.Create(noGrade3, once, tenth, out error) == null && error != null, $"某一档有概率但奖池里没有奖品时拒绝（{error}）");

        Check(GachaPool.Create(entries, new List<GachaRateSlot>(), tenth, out error) == null, $"没有单抽概率时拒绝（{error}）");

        var onceOnly = GachaPool.Create(entries, once, new List<GachaRateSlot>(), out error);
        bool tenRejected = false;
        try { onceOnly?.Roll(10, rng); } catch (InvalidOperationException) { tenRejected = true; }
        Check(onceOnly != null && !onceOnly.SupportsTen && tenRejected, "没有十连概率的卡池可以建立，但不能十连");

        // 概率为 0 的档：奖品不会被抽到，也不要求奖池里有奖品
        var zeroSlot = new List<GachaRateSlot>
        {
            new(GachaRewardKind.MemoryPiece, 3, 10000, 0),
            new(GachaRewardKind.Character, 9, 0, 0),
        };
        var zeroPool = GachaPool.Create(entries, zeroSlot, new List<GachaRateSlot>(), out error);
        Check(zeroPool != null && zeroPool.Entries.Count == 2, "概率为 0 的档被忽略，只有 2 个 3 星记忆碎片可能抽到");
    }

    // =====================================================================
    // Gacha/Use
    // =====================================================================

    private static async Task RunServiceTestsAsync(Action<bool, string> Check)
    {
        string conn = Environment.GetEnvironmentVariable("STARSAILORS_DB_GACHATEST")
            ?? "Host=127.0.0.1;Port=5432;Database=starsailors_gachatest;Username=postgres;Password=postgres";
        var options = new DbContextOptionsBuilder<GameDbContext>().UseNpgsql(conn).Options;
        var ids = new IdGenerator();

        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
            db.Database.EnsureCreated();
            db.Accounts.Add(new Account { AccountUID = 1, DID = "gacha1", Token = "gacha1" });
            db.Accounts.Add(new Account { AccountUID = 2, DID = "gacha2", Token = "gacha2" });
            db.Accounts.Add(new Account { AccountUID = 3, DID = "gacha3", Token = "gacha3" });
            db.Users.Add(new User { UserUID = Uid, AccountUID = 1, SUID = 1, Name = "Puller", IsCreated = true, Diamond = 5000 });
            db.Users.Add(new User { UserUID = Uid2, AccountUID = 2, SUID = 2, Name = "Other", IsCreated = true });
            db.Users.Add(new User { UserUID = Uid3, AccountUID = 3, SUID = 3, Name = "NoHero", Diamond = 5000 }); // 还没建角色
            db.SaveChanges();
            ids.Initialize(db);
            db.Inventory.Add(new InventoryItem { ItemUID = ids.NextItemUid(), UserUID = Uid, TID = Ticket, Kind = "ITEM", Amount = 3 });
            db.Inventory.Add(new InventoryItem { ItemUID = ids.NextItemUid(), UserUID = Uid, TID = MemoryTicket, Kind = "ITEM", Amount = 45 });
            db.SaveChanges();
        }
        await SeedConfigAsync(conn);

        // 随机数用固定种子（每次请求递增），测试结果可重复
        int seed = 5000;
        GachaService NewGacha(GameDbContext db)
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var rewards = new RewardService(db, ids, gm, NullLogger<RewardService>.Instance)
            {
                Rng = new Random(Interlocked.Increment(ref seed)),
            };
            return new GachaService(db, ids, gm, rewards, NullLogger<GachaService>.Instance);
        }

        // 每次调用用新的 DbContext，等同于一次独立请求
        async Task<GachaUseRes> Pull(uint gachaTid, int count, int items = 0, int free = 0, int cash = 0, bool discount = false, long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return await NewGacha(db).UseAsync(uid, new GachaUseReq
            {
                GachaTID = gachaTid,
                GachaCount = count,
                UseItemAmount = items,
                FreeDiamondAmount = free,
                CashDiamondAmount = cash,
                IsDiscount = discount,
            });
        }
        async Task<GachaPointUseRes> Exchange(uint gachaTid, uint goodsTid, long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return await NewGacha(db).UsePointAsync(uid, new GachaPointUseReq { GachaTID = gachaTid, PointGoodsTID = goodsTid });
        }
        long Owned(int tid, long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return db.Inventory.AsNoTracking().Where(i => i.UserUID == uid && i.Kind == "ITEM" && i.TID == tid).Sum(i => (long?)i.Amount) ?? 0;
        }
        long Diamond()
        {
            using var db = new GameDbContext(options);
            return db.Users.AsNoTracking().Single(x => x.UserUID == Uid).Diamond;
        }
        List<PlayerCharacter> Characters(long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return db.Characters.AsNoTracking().Where(c => c.UserUID == uid).OrderBy(c => c.CharacterUID).ToList();
        }
        List<InventoryItem> MemoryPieces(long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return db.Inventory.AsNoTracking().Where(i => i.UserUID == uid && i.Kind == "MEMORYPIECE").ToList();
        }
        GachaState State(int gachaTid, long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return db.GachaStates.AsNoTracking().SingleOrDefault(s => s.UserUID == uid && s.GachaTID == gachaTid);
        }
        List<GachaHistory> History(int gachaTid, long uid = Uid)
        {
            using var db = new GameDbContext(options);
            return db.GachaHistories.AsNoTracking().Where(h => h.UserUID == uid && h.GachaTID == gachaTid).OrderBy(h => h.Id).ToList();
        }
        // 玩家 1 的全部存档数字，用来确认“被拒绝的请求什么都没改”
        string Snapshot()
        {
            using var db = new GameDbContext(options);
            var user = db.Users.AsNoTracking().Single(x => x.UserUID == Uid);
            var items = db.Inventory.AsNoTracking().Where(i => i.UserUID == Uid).OrderBy(i => i.ItemUID)
                .Select(i => i.ItemUID + ":" + i.TID + "x" + i.Amount).ToList();
            var states = db.GachaStates.AsNoTracking().Where(s => s.UserUID == Uid).OrderBy(s => s.GachaTID)
                .Select(s => s.GachaTID + ":" + s.Point + "/" + s.Count + "/" + s.ExchangeCharacterCount + "/" + s.ExchangeMemoryPieceCount).ToList();
            return $"dia={user.Diamond} chars={db.Characters.Count(c => c.UserUID == Uid)} " +
                   $"history={db.GachaHistories.Count(h => h.UserUID == Uid)} items=[{string.Join(",", items)}] states=[{string.Join(",", states)}]";
        }

        // ---------- 单抽：用道具付，抽到新角色 ----------
        var res = await Pull(110, 1, items: 1);
        Check(res.ErrorCode == ErrorCode.SUCCEED, $"角色池单抽成功（实际 {res.ErrorCode}）");
        Check(Owned(Ticket) == 2 && Diamond() == 5000, $"抽卡道具 3 → 2，钻石不动（实际 {Owned(Ticket)} / {Diamond()}）");
        var chars = Characters();
        var first = chars.SingleOrDefault();
        Check(first != null && (first.TID == 1310 || first.TID == 1311) && first.Level == 1 && first.QualityValue == 3,
            $"获得 1 个 3 星角色，1 级（TID {first?.TID}，品质 {first?.QualityValue}）");
        var firstSkills = first == null ? new List<uint>() : RewardService.ToCharacter(first).SkillList.Select(s => s.SkillTID).ToList();
        Check(first != null && firstSkills.Count == 5 && !firstSkills.Contains((uint)(first.TID * 100000 + 32010))
                && RewardService.ToCharacter(first).SkillList.All(s => s.Level == 1),
            $"角色带 5 个 1 级技能：普攻、主动×2、必杀、3 星解锁的被动；5 星才解锁的被动不带（实际 {firstSkills.Count} 个）");
        Check(Owned(BondFragment) == 50, $"附赠因缘碎片 50（3 星角色一抽 50，实际 {Owned(BondFragment)}）");
        var state = State(110);
        Check(state != null && state.Point == 1 && state.Count == 1, $"卡池点数 1、累计 1 抽（实际 {state?.Point} / {state?.Count}）");
        Check(res.Gacha != null && res.Gacha.TID == 110 && res.Gacha.Point == 1 && res.Gacha.Count == 1
                && res.Gacha.GachaUID == (ulong)IdGenerator.GachaUid(110),
            "响应 Gacha：TID 110、点数 1、次数 1");
        var consumed = res.ConsumeBundle.Items.SingleOrDefault();
        Check(consumed != null && consumed.ItemTID == Ticket && consumed.Amount == 1
                && res.ConsumeBundle.ItemMap.TryGetValue(consumed.ItemUID, out var ticketLeft) && ticketLeft.Amount == 2,
            "响应 ConsumeBundle：消耗抽卡道具 1，余 2");
        var rewardChar = res.RewardBundle.Characters.SingleOrDefault();
        Check(rewardChar != null && first != null && rewardChar.CharUID == (ulong)first.CharacterUID && rewardChar.CharTID == (uint)first.TID
                && res.RewardBundle.CharacterMap.TryGetValue(rewardChar.CharUID, out var charModel) && charModel.SkillList.Count == 5
                && res.RewardBundle.FirstGetCharacters.SequenceEqual(new[] { (uint)first.TID }),
            "响应 RewardBundle：Characters / CharacterMap / FirstGetCharacters 都是这个新角色");
        var bonusItem = res.RewardBundle.Items.SingleOrDefault();
        Check(bonusItem != null && bonusItem.ItemTID == BondFragment && bonusItem.Amount == 50
                && res.RewardBundle.ItemMap.TryGetValue(bonusItem.ItemUID, out var bondOwned) && bondOwned.Amount == 50,
            "响应 RewardBundle：因缘碎片 +50，持有 50");
        Check(res.RewardDetailMap.Count == 2
                && res.RewardDetailMap[0].CharTID == (uint)(first?.TID ?? 0) && res.RewardDetailMap[0].Amount == 1
                && !res.RewardDetailMap[0].IsCharPieceExchangeItem && !res.RewardDetailMap[0].IsDefaultItem
                && res.RewardDetailMap[1].IsDefaultItem && res.RewardDetailMap[1].ItemTID == BondFragment && res.RewardDetailMap[1].Amount == 50,
            "响应 RewardDetailMap：一条角色明细 + 一条附赠道具明细");
        var history = History(110);
        Check(history.Count == 1 && history[0].RewardTID == first?.TID && history[0].RewardQuality == 3 && history[0].PityCount == 1,
            "抽卡记录 1 条：奖品 TID、品质 3、第 1 抽");

        // ---------- 十连：道具和钻石混着付；重复角色折算成碎片 ----------
        res = await Pull(110, 10, items: 2, free: 8 * 160);
        Check(res.ErrorCode == ErrorCode.SUCCEED, $"角色池十连成功：2 个道具 + 8×160 钻石（实际 {res.ErrorCode}）");
        Check(Owned(Ticket) == 0 && Diamond() == 5000 - 1280, $"抽卡道具 2 → 0，钻石 5000 → 3720（实际 {Owned(Ticket)} / {Diamond()}）");
        Check(res.ConsumeBundle.Items.Count == 2
                && res.ConsumeBundle.Items.Any(i => i.ItemTID == Ticket && i.Amount == 2)
                && res.ConsumeBundle.Items.Any(i => i.ItemTID == 2001 && i.Amount == 1280)
                && res.ConsumeBundle.ItemMap.TryGetValue(2001, out var diamondLeft) && diamondLeft.Amount == 3720,
            "响应 ConsumeBundle：道具 2、钻石 1280，钻石余 3720");

        // 这 11 抽里各角色出了几次，以抽卡记录为准（它和发奖是两条独立的落库路径）
        history = History(110);
        int drawn1310 = history.Count(h => h.RewardTID == 1310), drawn1311 = history.Count(h => h.RewardTID == 1311);
        Check(history.Count == 11 && drawn1310 + drawn1311 == 11 && history.Select(h => h.PityCount).SequenceEqual(Enumerable.Range(1, 11)),
            $"抽卡记录共 11 条，第 1~11 抽，全是池里的两个 3 星角色（1310 ×{drawn1310}，1311 ×{drawn1311}）");
        Check(drawn1310 >= 2 && drawn1311 >= 2, "两个角色都抽到了至少 2 次（下面的折算数量才有区分度）");
        chars = Characters();
        Check(chars.Count == 2 && chars.Select(c => c.TID).OrderBy(t => t).SequenceEqual(new[] { 1310, 1311 }),
            $"两个角色各只有 1 个，重复的没有再发角色（实际 {chars.Count} 个）");
        Check(Owned(31310) == 110L * (drawn1310 - 1), $"UP 角色 1310 重复 {drawn1310 - 1} 次，每次折算 110 碎片（实际 {Owned(31310)}）");
        Check(Owned(31311) == 30L * (drawn1311 - 1), $"非 UP 角色 1311 重复 {drawn1311 - 1} 次，每次折算 30 碎片（实际 {Owned(31311)}）");
        Check(Owned(BondFragment) == 50 * 11, $"因缘碎片 50 × 11 = 550（实际 {Owned(BondFragment)}）");
        state = State(110);
        Check(state.Point == 11 && state.Count == 11 && res.Gacha.Point == 11 && res.Gacha.Count == 11, $"卡池点数 11、累计 11 抽（实际 {state.Point} / {state.Count}）");

        var mains = Enumerable.Range(0, 10).Select(i => res.RewardDetailMap.GetValueOrDefault(i)).ToList();
        int newInThisPull = res.RewardBundle.Characters.Count;
        Check(res.RewardDetailMap.Count == 20 && mains.All(d => d != null && d.CharTID != 0 && !d.IsDefaultItem)
                && mains.Count(d => !d.IsCharPieceExchangeItem) == newInThisPull && newInThisPull == 1
                && mains.Where(d => d.IsCharPieceExchangeItem).All(d =>
                    (d.CharTID == 1310 && d.ItemTID == 31310 && d.Amount == 110) || (d.CharTID == 1311 && d.ItemTID == 31311 && d.Amount == 30))
                && Enumerable.Range(10, 10).All(i => res.RewardDetailMap[i].IsDefaultItem && res.RewardDetailMap[i].Amount == 50),
            "响应 RewardDetailMap：10 条角色明细（1 条新角色 + 9 条带折算碎片）+ 10 条附赠道具明细");
        Check(res.RewardBundle.Items.Where(i => i.ItemTID == 31310).Sum(i => i.Amount) + res.RewardBundle.Items.Where(i => i.ItemTID == 31311).Sum(i => i.Amount)
                == mains.Where(d => d.IsCharPieceExchangeItem).Sum(d => d.Amount),
            "响应 RewardBundle 里的碎片数量和明细里的折算数量一致");

        // ---------- 付费方式不对：不扣费、不发奖 ----------
        string before = Snapshot();
        Check((await Pull(110, 10, free: 160)).ErrorCode == ErrorCode.INVALID_PARAM, "十连只付 1 抽的钱：拒绝");
        Check((await Pull(110, 1, free: 150)).ErrorCode == ErrorCode.INVALID_PARAM, "单抽付 150 钻（不是 160 的整数倍）：拒绝");
        Check((await Pull(110, 1, free: 320)).ErrorCode == ErrorCode.INVALID_PARAM, "单抽付 2 抽的钱：拒绝");
        Check((await Pull(110, 1)).ErrorCode == ErrorCode.INVALID_PARAM, "收费卡池什么都不付：拒绝");
        Check((await Pull(110, 1, free: -160)).ErrorCode == ErrorCode.INVALID_PARAM, "金额为负：拒绝");
        Check((await Pull(110, 5, free: 800)).ErrorCode == ErrorCode.INVALID_PARAM, "抽 5 次（只能 1 或 10）：拒绝");
        Check((await Pull(110, 1, free: 160, discount: true)).ErrorCode == ErrorCode.GACHA_INVALID_DISCOUNT, "折扣抽（没有实现）：拒绝");
        Check((await Pull(110, 1, items: 1)).ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, "抽卡道具已经用完还用道具付：余额不足");
        Check((await Pull(110, 1, cash: 160)).ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, "用付费钻石付（玩家没有付费钻石）：余额不足");
        Check((await Pull(110, 10, free: 1440, cash: 160)).ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, "十连里有 1 抽用付费钻石：余额不足，免费钻石也不扣");
        Check(Snapshot() == before, "以上请求之后存档完全没变");

        // ---------- 卡池状态不对：不扣费、不发奖 ----------
        Check((await Pull(999, 1, free: 160)).ErrorCode == ErrorCode.NOT_FIND_GACHA, "卡池不存在：NOT_FIND_GACHA");
        Check((await Pull(400, 1, free: 160)).ErrorCode == ErrorCode.NOT_FIND_GACHA, "卡池已关闭：NOT_FIND_GACHA");
        Check((await Pull(401, 1, free: 160)).ErrorCode == ErrorCode.GACHA_PERIOD_EXPIRE, "卡池档期已结束：GACHA_PERIOD_EXPIRE");
        Check((await Pull(402, 1, free: 160)).ErrorCode == ErrorCode.NOT_OPEN_PERIOD_CONTENTS, "卡池档期未开始：NOT_OPEN_PERIOD_CONTENTS");
        Check((await Pull(403, 1, free: 160)).ErrorCode == ErrorCode.NOT_FIND_TABLE_DATA, "GM 表里有、数值表里没有的卡池：NOT_FIND_TABLE_DATA");
        Check((await Pull(500, 1)).ErrorCode == ErrorCode.INVALID_TABLE_VALUE, "价格被配成 0 的收费卡池：拒绝，不能免费抽");
        Check((await Pull(600, 1, free: 160)).ErrorCode == ErrorCode.INVALID_TABLE_VALUE, "概率表里有 3 星角色但奖池里没有：拒绝");
        Check((await Pull(601, 1, free: 160)).ErrorCode == ErrorCode.FAILED_CREATE_ITEM, "奖池里有发不出去的记忆碎片：拒绝");
        Check((await Pull(602, 1, free: 160)).ErrorCode == ErrorCode.INVALID_TABLE_VALUE, "奖池里的角色重复时没有可折算的碎片：拒绝");
        Check((await Pull(110, 1, free: 160, uid: 99)).ErrorCode == ErrorCode.NOT_FIND_USER, "玩家不存在：NOT_FIND_USER");
        using (var db = new GameDbContext(options))
        {
            var noHero = await Pull(110, 1, free: 160, uid: Uid3);
            Check(noHero.ErrorCode == ErrorCode.REQUIRE_CREATE_CHARACTER && db.Users.AsNoTracking().Single(u => u.UserUID == Uid3).Diamond == 5000
                    && !db.Characters.Any(c => c.UserUID == Uid3),
                $"还没建角色的玩家抽卡：REQUIRE_CREATE_CHARACTER，不扣钻石、不发角色（实际 {noHero.ErrorCode}）");
        }
        Check(Snapshot() == before, "以上请求之后存档完全没变");

        // ---------- 钻石不够 ----------
        await TestSupport.ExecAsync(conn, "UPDATE game_user SET \"Diamond\" = 159 WHERE \"UserUID\" = 1");
        before = Snapshot();
        Check((await Pull(110, 1, free: 160)).ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, "钻石 159 抽 160 的单抽：余额不足");
        Check(Snapshot() == before, "余额不足时存档完全没变（点数、次数、抽卡记录都没动）");

        // ---------- 新手池：免费、只能十连、最后一抽必出 3 星角色、累计只能抽 10 次 ----------
        Check((await Pull(200, 1)).ErrorCode == ErrorCode.INVALID_PARAM, "新手池单抽（只能十连）：拒绝");
        Check((await Pull(200, 10, free: 1600)).ErrorCode == ErrorCode.INVALID_PARAM, "新手池付钻石（它不收费）：拒绝");
        int mpBefore = MemoryPieces().Count;
        long bondBefore = Owned(BondFragment);
        res = await Pull(200, 10);
        Check(res.ErrorCode == ErrorCode.SUCCEED && res.ConsumeBundle.Items.Count == 0 && Diamond() == 159, $"新手池十连成功，不扣任何东西（实际 {res.ErrorCode}）");
        var pieces = MemoryPieces();
        Check(pieces.Count - mpBefore == 9 && pieces.All(p => p.TID == 40301 || p.TID == 40302),
            $"前九抽是 9 个 3 星记忆碎片实例（实际 +{pieces.Count - mpBefore}）");
        var pieceModel = pieces.Count > 0 ? RewardService.ToMemoryPiece(pieces[0]) : null;
        Check(pieceModel != null && pieceModel.Level == 1 && pieceModel.TID == (uint)(pieces[0].TID - 40000) && pieceModel.SkillList.Count == 2,
            "记忆碎片实例 1 级、带配置 TID 和 2 个技能（和商店买到的一样）");
        Check(Characters().Count == 3 && Characters().Any(c => c.TID == 1312), "最后一抽是新手池唯一的 3 星角色 1312");
        Check(res.RewardDetailMap.Count == 20 && res.RewardDetailMap[9].CharTID == 1312
                && Enumerable.Range(0, 9).All(i => res.RewardDetailMap[i].CharTID == 0 && res.RewardDetailMap[i].ItemTID / 100 == 403),
            "响应 RewardDetailMap：前 9 条是记忆碎片，第 10 条是角色 1312");
        Check(res.RewardBundle.MemoryPieceMap.Count == 9 && res.RewardBundle.Items.Count(i => i.ItemTID == 40301 || i.ItemTID == 40302) == 9
                && res.RewardBundle.Characters.Count == 1,
            "响应 RewardBundle：9 个记忆碎片实例 + 1 个角色");
        Check(Owned(BondFragment) - bondBefore == 9 * 1 + 50, $"因缘碎片 +59（3 星记忆碎片每抽 1，3 星角色 50；实际 +{Owned(BondFragment) - bondBefore}）");
        state = State(200);
        Check(state != null && state.Count == 10 && state.Point == 0, $"新手池累计 10 抽，不累计点数（实际 {state?.Count} / {state?.Point}）");
        before = Snapshot();
        Check((await Pull(200, 10)).ErrorCode == ErrorCode.GACHA_INVALID_MAX_COUNT, "新手池第二次十连：超过累计 10 次上限，拒绝");
        Check(Snapshot() == before, "被上限拒绝后存档完全没变");

        // 另一个玩家同时发 5 个新手池十连：只有 1 个成功
        var racing = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Pull(200, 10, uid: Uid2))));
        int raceOk = racing.Count(r => r.ErrorCode == ErrorCode.SUCCEED);
        int raceCapped = racing.Count(r => r.ErrorCode == ErrorCode.GACHA_INVALID_MAX_COUNT);
        Check(raceOk == 1 && raceCapped == 4, $"并发 5 个新手池十连恰好成功 1 个（成功 {raceOk} / 超上限 {raceCapped}）");
        Check(MemoryPieces(Uid2).Count == 9 && Characters(Uid2).Count == 1 && State(200, Uid2)?.Count == 10 && History(200, Uid2).Count == 10,
            "并发后玩家 2 只有 9 个记忆碎片 + 1 个角色，累计 10 抽");
        Check(State(200).Count == 10 && Characters().Count == 3, "玩家 2 抽卡不影响玩家 1 的状态");

        // ---------- 记忆券池：只收道具（每抽 20 个）、只能单抽、不附赠道具、不累计点数 ----------
        Check((await Pull(300, 1, free: 160)).ErrorCode == ErrorCode.INVALID_PARAM, "只收道具的卡池付钻石：拒绝");
        Check((await Pull(300, 10, items: 200)).ErrorCode == ErrorCode.INVALID_PARAM, "只能单抽的卡池十连：拒绝");
        Check((await Pull(300, 1, items: 1)).ErrorCode == ErrorCode.INVALID_PARAM, "每抽要 20 个道具却只付 1 个：拒绝");
        mpBefore = MemoryPieces().Count;
        bondBefore = Owned(BondFragment);
        res = await Pull(300, 1, items: 20);
        var newPiece = res.RewardBundle.MemoryPieceMap.Values.SingleOrDefault();
        Check(res.ErrorCode == ErrorCode.SUCCEED && Owned(MemoryTicket) == 25, $"记忆券池单抽成功，记忆券 45 → 25（实际 {res.ErrorCode} / {Owned(MemoryTicket)}）");
        Check(MemoryPieces().Count - mpBefore == 1 && newPiece != null && (newPiece.ItemTID == 40501 || newPiece.ItemTID == 40502),
            "获得 1 个 5 星记忆碎片实例");
        Check(Owned(BondFragment) == bondBefore && res.RewardDetailMap.Count == 1 && !res.RewardDetailMap[0].IsDefaultItem,
            "这个卡池不附赠道具：因缘碎片不变，明细只有 1 条");
        Check(State(300).Count == 1 && State(300).Point == 0, "记忆券池累计 1 抽，不累计点数");
        Check((await Pull(300, 1, items: 20)).ErrorCode == ErrorCode.SUCCEED && Owned(MemoryTicket) == 5, "再抽一次，记忆券 25 → 5");
        Check((await Pull(300, 1, items: 20)).ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT && Owned(MemoryTicket) == 5, "只剩 5 个记忆券：余额不足，不扣");

        // ---------- 记忆碎片背包满了：不扣费 ----------
        await TestSupport.ExecAsync(conn, "UPDATE inventory SET \"Amount\" = 20 WHERE \"UserUID\" = 1 AND \"TID\" = 2507");
        using (var db = new GameDbContext(options))
        {
            int fill = RewardService.MaxInstancesPerKind - db.Inventory.Count(i => i.UserUID == Uid && i.Kind == "MEMORYPIECE");
            for (int i = 0; i < fill; i++)
            {
                db.Inventory.Add(new InventoryItem { ItemUID = ids.NextMemoryPieceUid(), UserUID = Uid, TID = 40301, Kind = "MEMORYPIECE", Amount = 1, Level = 1 });
            }
            db.SaveChanges();
        }
        before = Snapshot();
        Check((await Pull(300, 1, items: 20)).ErrorCode == ErrorCode.NOT_ENOUGH_MEMORY_PIECE_EMPTY_AMOUNT, $"记忆碎片已有 {RewardService.MaxInstancesPerKind} 个时再抽：背包已满");
        Check(Snapshot() == before, "背包已满被拒后存档完全没变（记忆券没扣）");
        await TestSupport.ExecAsync(conn, "DELETE FROM inventory WHERE \"UserUID\" = 1 AND \"Kind\" = 'MEMORYPIECE' AND \"ExtraJson\" = '{}'");

        // ---------- 并发单抽：钻石只够 10 抽，同时发 20 抽 ----------
        await TestSupport.ExecAsync(conn, "UPDATE game_user SET \"Diamond\" = 1600 WHERE \"UserUID\" = 1");
        int countBefore = State(110).Count;
        var all = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Pull(110, 1, free: 160))));
        int ok = all.Count(r => r.ErrorCode == ErrorCode.SUCCEED);
        int poor = all.Count(r => r.ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT);
        Check(ok == 10 && poor == 10, $"并发 20 抽恰好成功 10 抽（成功 {ok} / 余额不足 {poor}）");
        Check(Diamond() == 0, $"并发后钻石 1600 → 0，没有多扣或少扣（实际 {Diamond()}）");
        Check(State(110).Count - countBefore == 10 && State(110).Point == 21 && History(110).Count == 21,
            $"并发后累计次数 +10、点数 21、抽卡记录 21 条（实际 +{State(110).Count - countBefore} / {State(110).Point} / {History(110).Count}）");
        Check(Characters().Count == 3 && Characters().Select(c => c.CharacterUID).Distinct().Count() == 3, "并发抽到的都是已有角色，没有多发角色");

        // ---------- 全量存档：卡池状态、角色技能 ----------
        using (var db = new GameDbContext(options))
        {
            var map = await NewGacha(db).BuildGachaMapAsync(Uid);
            Check(map.Values.Select(g => (int)g.TID).OrderBy(t => t).SequenceEqual(new[] { 110, 200, 300, 403, 500, 600, 601, 602 }),
                $"GachaMap 只含已开启且在档期内的卡池（实际 {string.Join(",", map.Values.Select(g => g.TID).OrderBy(t => t))}）");
            Check(map.TryGetValue((ulong)IdGenerator.GachaUid(110), out var g110) && g110.Point == 21 && g110.Count == 21
                    && map[(ulong)IdGenerator.GachaUid(200)].Count == 10 && map[(ulong)IdGenerator.GachaUid(500)].Count == 0,
                "GachaMap 带玩家在各卡池的点数和累计次数，没抽过的卡池是 0");

            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var load = await new PlayerService(db, ids, new GameServerOptions(), gm, new RewardService(db, ids, gm, NullLogger<RewardService>.Instance)).BuildLoadUserDataAsync(Uid);
            Check(load.CharMap.Count == 3 && load.CharMap.Values.All(c => c.SkillList.Count == 5 && c.QualityValue == 3),
                "全量存档 CharMap：3 个角色都带 5 个技能");
            Check(load.ItemMap.Values.Any(i => i.TID == 31310 && i.Amount == Owned(31310)) && load.MemoryPieceMap.Count == MemoryPieces().Count,
                "全量存档里有折算来的角色碎片和抽到的记忆碎片");
        }

        // =====================================================================
        // 点数兑换（Gacha/PointUse）。卡池 110：角色 100 点，记忆碎片 50 点；
        // 兑换品 1 = 角色 1310（已有，本池 UP），2 = 记忆碎片 40501，3 = 角色 1313（没有，不在本池奖池里），4 = 角色 1399（没有碎片道具）
        // =====================================================================
        async Task SetPoint(int point) => await TestSupport.ExecAsync(conn,
            $"UPDATE gacha_state SET \"Point\" = {point} WHERE \"UserUID\" = 1 AND \"GachaTID\" = 110");

        before = Snapshot();
        Check((await Exchange(110, 3)).ErrorCode == ErrorCode.NOT_ENOUGH_GACHA_POINT, "点数 21 换 100 点的角色：NOT_ENOUGH_GACHA_POINT");
        Check((await Exchange(110, 0)).ErrorCode == ErrorCode.INVALID_PARAM, "没指定兑换品：INVALID_PARAM");
        Check(Snapshot() == before, "以上请求之后存档完全没变");

        await SetPoint(365);
        int historyBefore = History(110).Count;
        long bondBeforeExchange = Owned(BondFragment);
        var ex = await Exchange(110, 3);
        Check(ex.ErrorCode == ErrorCode.SUCCEED && State(110).Point == 265, $"365 点换没有的角色 1313：成功，点数 365 → 265（实际 {ex.ErrorCode} / {State(110).Point}）");
        var got1313 = Characters().SingleOrDefault(c => c.TID == 1313);
        Check(got1313 != null && got1313.Level == 1 && got1313.QualityValue == 3 && RewardService.ToCharacter(got1313).SkillList.Count == 5,
            "获得角色 1313：1 级、3 星、5 个技能");
        var spent = ex.ConsumeBundle.GachaPoints.SingleOrDefault();
        Check(spent != null && spent.GachaTID == 110 && spent.GachaUID == (ulong)IdGenerator.GachaUid(110)
                && spent.CharacterID == 1313 && spent.ItemID == 0 && spent.Amount == 100 && ex.ConsumeBundle.Items.Count == 0,
            "响应 ConsumeBundle.GachaPoints：卡池 110、角色 1313、消耗 100 点");
        Check(ex.RewardBundle.Characters.Count == 1 && ex.RewardBundle.Characters[0].CharTID == 1313
                && ex.RewardBundle.CharacterMap.Count == 1 && ex.RewardBundle.FirstGetCharacters.SequenceEqual(new uint[] { 1313 }),
            "响应 RewardBundle：新角色 1313");
        Check(ex.Gacha != null && ex.Gacha.Point == 265 && ex.Gacha.Count == 21 && ex.Gacha.PityCharacterCount == 1 && ex.Gacha.PityMemoryPieceCount == 0,
            "响应 Gacha：点数 265、累计次数仍是 21、兑换过 1 次角色");
        Check(History(110).Count == historyBefore && Owned(BondFragment) == bondBeforeExchange, "兑换不算抽卡：不写抽卡记录、不附赠因缘碎片");

        ex = await Exchange(110, 3);
        Check(ex.ErrorCode == ErrorCode.SUCCEED && State(110).Point == 165 && Characters().Count(c => c.TID == 1313) == 1 && Owned(31313) == 30,
            $"再换一次 1313（已有，不在本池奖池里）：折算 30 碎片，不再发角色，点数 → 165（实际 {ex.ErrorCode} / {State(110).Point} / {Owned(31313)}）");
        Check(ex.RewardBundle.Characters.Count == 0 && ex.RewardBundle.Items.Any(i => i.ItemTID == 31313 && i.Amount == 30), "响应 RewardBundle：碎片 31313 ×30，没有角色");

        long pieces1310 = Owned(31310);
        ex = await Exchange(110, 1);
        Check(ex.ErrorCode == ErrorCode.SUCCEED && State(110).Point == 65 && Owned(31310) - pieces1310 == 110,
            $"换已有的本池 UP 角色 1310：按 UP 折算 110 碎片，点数 → 65（实际 {ex.ErrorCode} / {State(110).Point} / +{Owned(31310) - pieces1310}）");

        int piecesBefore = MemoryPieces().Count;
        ex = await Exchange(110, 2);
        var exchangedPiece = ex.RewardBundle?.MemoryPieceMap.Values.SingleOrDefault();
        Check(ex.ErrorCode == ErrorCode.SUCCEED && State(110).Point == 15 && MemoryPieces().Count - piecesBefore == 1
                && exchangedPiece != null && exchangedPiece.ItemTID == 40501,
            $"换记忆碎片 40501（50 点）：得到 1 个实例，点数 → 15（实际 {ex.ErrorCode} / {State(110).Point}）");
        Check(ex.ConsumeBundle.GachaPoints.Single().ItemID == 40501 && ex.ConsumeBundle.GachaPoints.Single().Amount == 50
                && ex.Gacha.PityCharacterCount == 3 && ex.Gacha.PityMemoryPieceCount == 1,
            "响应：消耗 50 点；累计兑换角色 3 次、记忆碎片 1 次");

        before = Snapshot();
        Check((await Exchange(110, 2)).ErrorCode == ErrorCode.NOT_ENOUGH_GACHA_POINT, "只剩 15 点再换 50 点的记忆碎片：NOT_ENOUGH_GACHA_POINT");
        Check(Snapshot() == before, "点数不足时存档完全没变");

        await SetPoint(500);
        before = Snapshot();
        Check((await Exchange(110, 9)).ErrorCode == ErrorCode.NOT_FIND_TABLE_DATA, "别的卡池的兑换品：NOT_FIND_TABLE_DATA");
        Check((await Exchange(110, 12345)).ErrorCode == ErrorCode.NOT_FIND_TABLE_DATA, "不存在的兑换品：NOT_FIND_TABLE_DATA");
        Check((await Exchange(300, 2)).ErrorCode == ErrorCode.INVALID_CONDITION, "没有点数兑换的卡池：INVALID_CONDITION");
        Check((await Exchange(400, 1)).ErrorCode == ErrorCode.NOT_FIND_GACHA, "已关闭的卡池：NOT_FIND_GACHA");
        Check((await Exchange(401, 1)).ErrorCode == ErrorCode.GACHA_PERIOD_EXPIRE, "档期已结束的卡池：GACHA_PERIOD_EXPIRE");
        Check((await Exchange(110, 1, uid: Uid3)).ErrorCode == ErrorCode.REQUIRE_CREATE_CHARACTER, "还没建角色的玩家：REQUIRE_CREATE_CHARACTER");
        Check((await Exchange(110, 1, uid: Uid2)).ErrorCode == ErrorCode.NOT_ENOUGH_GACHA_POINT, "没在这个卡池抽过的玩家：NOT_ENOUGH_GACHA_POINT");
        Check(Snapshot() == before, "以上请求之后存档完全没变");

        // 已有的角色没有碎片可折算：拒绝，不扣点数
        using (var db = new GameDbContext(options))
        {
            db.Characters.Add(new PlayerCharacter { CharacterUID = ids.NextCharUid(), UserUID = Uid, TID = 1399, Level = 1, QualityValue = 3 });
            db.SaveChanges();
        }
        before = Snapshot();
        Check((await Exchange(110, 4)).ErrorCode == ErrorCode.ALREADY_GET_CHARACTER, "已有的角色 1399 没有碎片可折算：ALREADY_GET_CHARACTER");
        Check(Snapshot() == before, "被拒后点数没扣");

        // 记忆碎片背包满了：拒绝，不扣点数
        using (var db = new GameDbContext(options))
        {
            int fill = RewardService.MaxInstancesPerKind - db.Inventory.Count(i => i.UserUID == Uid && i.Kind == "MEMORYPIECE");
            for (int i = 0; i < fill; i++)
            {
                db.Inventory.Add(new InventoryItem { ItemUID = ids.NextMemoryPieceUid(), UserUID = Uid, TID = 40301, Kind = "MEMORYPIECE", Amount = 1, Level = 1 });
            }
            db.SaveChanges();
        }
        before = Snapshot();
        Check((await Exchange(110, 2)).ErrorCode == ErrorCode.NOT_ENOUGH_MEMORY_PIECE_EMPTY_AMOUNT, "记忆碎片背包已满时兑换记忆碎片：背包已满");
        Check(Snapshot() == before, "背包已满被拒后点数没扣");
        await TestSupport.ExecAsync(conn, "DELETE FROM inventory WHERE \"UserUID\" = 1 AND \"Kind\" = 'MEMORYPIECE' AND \"ExtraJson\" = '{}'");

        // 并发：点数只够换 1 次，同时发 5 次
        await SetPoint(100);
        pieces1310 = Owned(31310);
        var exchanges = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Exchange(110, 1))));
        int exchangeOk = exchanges.Count(r => r.ErrorCode == ErrorCode.SUCCEED);
        int exchangePoor = exchanges.Count(r => r.ErrorCode == ErrorCode.NOT_ENOUGH_GACHA_POINT);
        Check(exchangeOk == 1 && exchangePoor == 4, $"并发 5 次兑换恰好成功 1 次（成功 {exchangeOk} / 点数不足 {exchangePoor}）");
        Check(State(110).Point == 0 && Owned(31310) - pieces1310 == 110, $"并发后点数 100 → 0，碎片只发了一份（实际 {State(110).Point} / +{Owned(31310) - pieces1310}）");

        // ---------- 重启后角色 UID 不撞 ----------
        var restarted = new IdGenerator();
        using (var db = new GameDbContext(options))
        {
            restarted.Initialize(db);
        }
        long maxCharUid = Characters().Concat(Characters(Uid2)).Max(c => c.CharacterUID);
        Check(restarted.NextCharUid() > maxCharUid, "重启后新角色 UID 大于库里已有的最大角色 UID");

        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
        }
    }

    private static async Task SeedConfigAsync(string conn)
    {
        await TestSupport.ExecAsync(conn,
            "CREATE TABLE gm_gacha_banner (" +
            "\"GachaTID\" integer PRIMARY KEY, \"Name\" varchar(60) NOT NULL DEFAULT '', \"GachaType\" varchar(16) NOT NULL DEFAULT 'NORMAL', " +
            "\"UseCurrencyType\" varchar(16) NOT NULL DEFAULT 'ALL', \"UseItemTID\" integer NOT NULL DEFAULT 0, " +
            "\"UseItemCount\" integer NOT NULL DEFAULT 0, \"UseDiamondCount\" integer NOT NULL DEFAULT 0, " +
            "\"PityGachaPoint\" integer NOT NULL DEFAULT 0, \"MaxGachaCount\" integer NOT NULL DEFAULT 0, " +
            "\"StartAt\" timestamptz, \"EndAt\" timestamptz, \"IsEnabled\" boolean NOT NULL DEFAULT true, " +
            "\"SortOrder\" integer NOT NULL DEFAULT 0, \"UpdatedAt\" timestamptz NOT NULL DEFAULT now())");
        await TestSupport.ExecAsync(conn,
            "CREATE TABLE gm_gacha_rate (" +
            "\"Id\" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"GachaTID\" integer NOT NULL, " +
            "\"CountType\" varchar(8) NOT NULL DEFAULT 'ONCE', \"RewardType\" varchar(16) NOT NULL DEFAULT 'CHARACTER', " +
            "\"QualityValue\" integer NOT NULL, \"Rate\" integer NOT NULL, \"PickUpRate\" integer NOT NULL DEFAULT 0)");
        await TestSupport.CreateTableRowTableAsync(conn);

        // 卡池：(TID, 货币类型, 道具, 每抽道具数, 每抽钻石, 兑换点数, 次数上限, 开始, 结束, 开启)
        await TestSupport.ExecAsync(conn,
            "INSERT INTO gm_gacha_banner (\"GachaTID\",\"UseCurrencyType\",\"UseItemTID\",\"UseItemCount\",\"UseDiamondCount\",\"PityGachaPoint\",\"MaxGachaCount\",\"StartAt\",\"EndAt\",\"IsEnabled\") VALUES " +
            "(110, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, true)," +                             // 角色池：只出两个 3 星角色，1310 是 UP
            "(200, 'ALL',  0,    0,  0,   0,   10, NULL, NULL, true)," +                             // 新手池：免费，只能十连，累计 10 次
            "(300, 'ITEM', 2507, 20, 0,   0,   0,  NULL, NULL, true)," +                             // 记忆券池：只收道具，只能单抽
            "(400, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, false)," +                            // 已关闭
            "(401, 'ALL',  2502, 1,  160, 100, 0,  NULL, now() - interval '1 day', true)," +         // 档期已结束
            "(402, 'ALL',  2502, 1,  160, 100, 0,  now() + interval '1 day', NULL, true)," +         // 档期未开始
            "(403, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, true)," +                             // 数值表里没有
            "(500, 'ALL',  0,    0,  0,   100, 0,  NULL, NULL, true)," +                             // 收费卡池的价格被配成 0
            "(600, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, true)," +                             // 概率表和奖池对不上
            "(601, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, true)," +                             // 奖池里有发不出去的记忆碎片
            "(602, 'ALL',  2502, 1,  160, 100, 0,  NULL, NULL, true)");                              // 奖池里的角色没有碎片道具

        // 概率：(卡池, 抽数类型, 奖品种类, 品质, 概率, UP 概率)
        await TestSupport.ExecAsync(conn,
            "INSERT INTO gm_gacha_rate (\"GachaTID\",\"CountType\",\"RewardType\",\"QualityValue\",\"Rate\",\"PickUpRate\") VALUES " +
            "(110, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(110, 'TENTH', 'CHARACTER',   3, 10000, 5000)," +
            "(200, 'ONCE',  'MEMORYPIECE', 3, 10000, 0)," +
            "(200, 'TENTH', 'CHARACTER',   3, 10000, 0)," +
            "(300, 'ONCE',  'MEMORYPIECE', 5, 10000, 0)," +
            "(400, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(401, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(402, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(403, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(500, 'ONCE',  'CHARACTER',   3, 10000, 5000)," +
            "(600, 'ONCE',  'CHARACTER',   3, 10000, 0)," +
            "(601, 'ONCE',  'MEMORYPIECE', 3, 10000, 0)," +
            "(602, 'ONCE',  'CHARACTER',   3, 10000, 0)");

        var rows = new List<(string Table, string Json)>
        {
            ("TGacha", "{\"ID\":110,\"RewardID\":\"5110\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1,\"PointGoodsGroupID\":7110,\"PityGachaPoint2\":50}"),
            ("TGacha", "{\"ID\":200,\"RewardID\":\"5200\",\"GachaCountType\":\"TENTH\",\"GachaUseCurrencyType\":\"NONE\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":300,\"RewardID\":\"5300\",\"GachaCountType\":\"ONCE\",\"GachaUseCurrencyType\":\"ITEM\",\"IsGetDefaultItem\":0}"),
            ("TGacha", "{\"ID\":400,\"RewardID\":\"5110\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":401,\"RewardID\":\"5110\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":402,\"RewardID\":\"5110\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":500,\"RewardID\":\"5110\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":600,\"RewardID\":\"5600\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":601,\"RewardID\":\"5601\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),
            ("TGacha", "{\"ID\":602,\"RewardID\":\"5602\",\"GachaCountType\":\"ALL\",\"GachaUseCurrencyType\":\"ALL\",\"IsGetDefaultItem\":1}"),

            // 奖池（ID / GroupID 在正式数据里是数字字符串）
            ("TGachaReward", "{\"ID\":\"5110001\",\"GroupID\":\"5110\",\"CharacterID\":1310,\"ItemID\":0,\"GetCount\":1,\"IsPickup\":1,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5110002\",\"GroupID\":\"5110\",\"CharacterID\":1311,\"ItemID\":0,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5200001\",\"GroupID\":\"5200\",\"CharacterID\":1312,\"ItemID\":0,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5200002\",\"GroupID\":\"5200\",\"CharacterID\":0,\"ItemID\":40301,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5200003\",\"GroupID\":\"5200\",\"CharacterID\":0,\"ItemID\":40302,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5300001\",\"GroupID\":\"5300\",\"CharacterID\":0,\"ItemID\":40501,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5300002\",\"GroupID\":\"5300\",\"CharacterID\":0,\"ItemID\":40502,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5600001\",\"GroupID\":\"5600\",\"CharacterID\":0,\"ItemID\":40301,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5601001\",\"GroupID\":\"5601\",\"CharacterID\":0,\"ItemID\":40399,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),
            ("TGachaReward", "{\"ID\":\"5602001\",\"GroupID\":\"5602\",\"CharacterID\":1399,\"ItemID\":0,\"GetCount\":1,\"IsPickup\":0,\"IsSubPickup\":0}"),

            // 点数兑换品：卡池 110 的组是 7110；9 号属于别的组
            ("TGachaPointGoods", "{\"ID\":1,\"GroupID\":7110,\"CharacterID\":1310,\"ItemID\":0,\"GetCount\":1,\"Order\":0}"),
            ("TGachaPointGoods", "{\"ID\":2,\"GroupID\":7110,\"CharacterID\":0,\"ItemID\":40501,\"GetCount\":1,\"Order\":0}"),
            ("TGachaPointGoods", "{\"ID\":3,\"GroupID\":7110,\"CharacterID\":1313,\"ItemID\":0,\"GetCount\":1,\"Order\":0}"),
            ("TGachaPointGoods", "{\"ID\":4,\"GroupID\":7110,\"CharacterID\":1399,\"ItemID\":0,\"GetCount\":1,\"Order\":0}"),
            ("TGachaPointGoods", "{\"ID\":9,\"GroupID\":7999,\"CharacterID\":1311,\"ItemID\":0,\"GetCount\":1,\"Order\":0}"),

            // 附赠道具和重复折算（和正式数据一致）
            ("TGachaExchange", "{\"ID\":2,\"IsCharacter\":1,\"IsMemoryPiece\":0,\"QualityTypeValue\":2,\"GetDefaultItem\":2503,\"GetItemCount\":5,\"IsOverLapReward\":1,\"OverLapRewardCount\":5,\"OverLapPickupRewardCount\":20}"),
            ("TGachaExchange", "{\"ID\":3,\"IsCharacter\":1,\"IsMemoryPiece\":0,\"QualityTypeValue\":3,\"GetDefaultItem\":2503,\"GetItemCount\":50,\"IsOverLapReward\":1,\"OverLapRewardCount\":30,\"OverLapPickupRewardCount\":110}"),
            ("TGachaExchange", "{\"ID\":6,\"IsCharacter\":0,\"IsMemoryPiece\":1,\"QualityTypeValue\":3,\"GetDefaultItem\":2503,\"GetItemCount\":1,\"IsOverLapReward\":0,\"OverLapRewardCount\":0,\"OverLapPickupRewardCount\":0}"),
            ("TGachaExchange", "{\"ID\":7,\"IsCharacter\":0,\"IsMemoryPiece\":1,\"QualityTypeValue\":4,\"GetDefaultItem\":2503,\"GetItemCount\":5,\"IsOverLapReward\":0,\"OverLapRewardCount\":0,\"OverLapPickupRewardCount\":0}"),
            ("TGachaExchange", "{\"ID\":8,\"IsCharacter\":0,\"IsMemoryPiece\":1,\"QualityTypeValue\":5,\"GetDefaultItem\":2503,\"GetItemCount\":50,\"IsOverLapReward\":0,\"OverLapRewardCount\":0,\"OverLapPickupRewardCount\":0}"),

            ("TItem", "{\"ID\":2001,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2502,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2503,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2507,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            // 记忆碎片 40399 的配置（TMemoryPiece 399）故意不给
            ("TItem", "{\"ID\":40399,\"ItemType\":\"MEMORYPIECE\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"QualityValue\":3,\"MemoryPieceID\":399}"),
            // 角色 1399 没有碎片道具
            ("TCharacter", "{\"ID\":1399,\"QualityType\":\"GRADE\",\"QualityValue\":3,\"AcquireLevel\":1,\"SkillGroupID\":1399,\"CharacterPieceID\":0}"),
            ("TSkill", "{\"ID\":139901010,\"GroupID\":1399,\"SkillType\":\"NORMAL\",\"Level\":1,\"LevelMax\":10,\"UnlockQualityType\":\"NONE\",\"UnlockQualityValue\":0}"),
        };

        // 3 星角色：普攻、主动×2、必杀没有解锁条件；被动 1 在 3 星解锁，被动 2 在 5 星解锁（和正式数据的结构一致）
        foreach (int id in new[] { 1310, 1311, 1312, 1313 })
        {
            rows.Add(("TCharacter", $"{{\"ID\":{id},\"QualityType\":\"GRADE\",\"QualityValue\":3,\"AcquireLevel\":1,\"SkillGroupID\":{id},\"CharacterPieceID\":{30000 + id}}}"));
            rows.Add(("TItem", $"{{\"ID\":{30000 + id},\"ItemType\":\"PIECE\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}}"));
            foreach (var (suffix, type, unlockType, unlockValue) in new[]
            {
                (01010, "NORMAL", "NONE", 0), (21010, "ACTIVE", "NONE", 0), (22010, "ACTIVE", "NONE", 0),
                (41010, "ULTIMATE", "NONE", 0), (31010, "PASSIVE", "GRADE", 3), (32010, "PASSIVE", "GRADE", 5),
            })
            {
                rows.Add(("TSkill", $"{{\"ID\":{id * 100000 + suffix},\"GroupID\":{id},\"SkillType\":\"{type}\",\"Level\":1,\"LevelMax\":10," +
                                    $"\"UnlockQualityType\":\"{unlockType}\",\"UnlockQualityValue\":{unlockValue}}}"));
            }
        }

        // 记忆碎片：道具 403xx 是 3 星，405xx 是 5 星；各带基础技能和属性技能
        foreach (var (itemId, quality) in new[] { (40301, 3), (40302, 3), (40501, 5), (40502, 5) })
        {
            int configId = itemId - 40000;
            rows.Add(("TItem", $"{{\"ID\":{itemId},\"ItemType\":\"MEMORYPIECE\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":0,\"QualityValue\":{quality},\"MemoryPieceID\":{configId}}}"));
            rows.Add(("TMemoryPiece", $"{{\"ID\":{configId},\"SkillGroupID\":{configId * 10 + 1},\"StatSkillGroupID\":{configId * 10 + 2},\"UncapSkillGroupID\":0}}"));
            rows.Add(("TSkill", $"{{\"ID\":{configId * 1000 + 101},\"GroupID\":{configId * 10 + 1},\"Level\":1,\"LevelMax\":6,\"UnlockUncapValue\":0}}"));
            rows.Add(("TSkill", $"{{\"ID\":{configId * 1000 + 201},\"GroupID\":{configId * 10 + 2},\"Level\":1,\"LevelMax\":6,\"UnlockUncapValue\":0}}"));
        }

        await TestSupport.InsertTableRowsAsync(conn, rows);
    }
}
