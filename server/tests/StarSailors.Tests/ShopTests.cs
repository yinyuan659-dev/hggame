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
/// 商店购买验收测试（Shop/ProductPurchase 的业务逻辑，直接调 ShopService）：
/// 扣费 / 发奖 / 限购 / 周期重置 / 整批原子性 / 不支持的奖励不扣费 / 并发，
/// 以及记忆碎片、防具、神器实例的生成（含随机奖励组、背包容量、全量存档下发）。
/// 用独立测试库；gm_shop_product、gm_table_row 用原始 SQL 建并写入少量夹具数据
/// （表结构与 tools/seed_server_config.py、tools/import_tabledata.py 建的一致）。
/// </summary>
public static class ShopTests
{
    private const long Uid = 1;

    public static async Task<int> RunAsync()
    {
        string conn = Environment.GetEnvironmentVariable("STARSAILORS_DB_SHOPTEST")
            ?? "Host=127.0.0.1;Port=5432;Database=starsailors_shoptest;Username=postgres;Password=postgres";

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
            db.Accounts.Add(new Account { AccountUID = 1, DID = "shop", Token = "shop" });
            db.Users.Add(new User { UserUID = Uid, AccountUID = 1, SUID = 1, Name = "Buyer", IsCreated = true, Gold = 2000, Diamond = 150 });
            db.Accounts.Add(new Account { AccountUID = 2, DID = "shop2", Token = "shop2" });
            db.Users.Add(new User { UserUID = 2, AccountUID = 2, SUID = 2, Name = "NoHero", Gold = 2000 }); // 还没建角色
            db.SaveChanges();
            ids.Initialize(db);
        }
        await SeedConfigAsync(conn);

        // 随机数用固定种子（每次请求递增），测试结果可重复
        int seed = 1000;
        ShopService NewShop(GameDbContext db, IdGenerator idGen = null)
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var rewards = new RewardService(db, idGen ?? ids, gm, NullLogger<RewardService>.Instance)
            {
                Rng = new Random(Interlocked.Increment(ref seed)),
            };
            return new ShopService(db, idGen ?? ids, gm, rewards, NullLogger<ShopService>.Instance);
        }

        // 每次调用用新的 DbContext，等同于一次独立请求
        async Task<ShopProductPurchaseRes> Buy(params (uint Id, uint Count)[] list)
        {
            using var db = new GameDbContext(options);
            return await NewShop(db).PurchaseAsync(Uid,
                list.Select(x => new ShopProductPurchase { ProductID = x.Id, BuyCount = x.Count }).ToList());
        }
        List<InventoryItem> Instances(string kind)
        {
            using var db = new GameDbContext(options);
            return db.Inventory.AsNoTracking().Where(i => i.UserUID == Uid && i.Kind == kind).ToList();
        }
        (long Gold, long Diamond) Balance()
        {
            using var db = new GameDbContext(options);
            var u = db.Users.AsNoTracking().Single(x => x.UserUID == Uid);
            return (u.Gold, u.Diamond);
        }
        long Owned(int tid)
        {
            using var db = new GameDbContext(options);
            return db.Inventory.AsNoTracking().Where(i => i.UserUID == Uid && i.TID == tid).Sum(i => (long?)i.Amount) ?? 0;
        }
        ShopPurchase Record(int productId)
        {
            using var db = new GameDbContext(options);
            return db.ShopPurchases.AsNoTracking().SingleOrDefault(r => r.UserUID == Uid && r.ProductTID == productId);
        }

        // ---------- 正常购买：扣金币、发道具、记次数 ----------
        var res = await Buy((1, 2));
        Check(res.ErrorCode == ErrorCode.SUCCEED, $"商品1 ×2 购买成功（实际 {res.ErrorCode}）");
        Check(Balance().Gold == 1000, $"金币 2000 → 1000（实际 {Balance().Gold}）");
        Check(Owned(4001) == 2, $"道具 4001 持有 2（实际 {Owned(4001)}）");
        Check(Record(1)?.BuyCount == 2 && Record(1)?.TotalBuyCount == 2, "购买计数 BuyCount=2 / TotalBuyCount=2");
        var consumed = res.ConsumeBundle.Items.SingleOrDefault();
        Check(consumed != null && consumed.ItemTID == 1001 && consumed.Amount == 1000, "响应 ConsumeBundle：消耗金币 1000");
        Check(res.ConsumeBundle.ItemMap.TryGetValue(1001, out var goldItem) && goldItem.Amount == 1000, "响应 ConsumeBundle.ItemMap：金币余额 1000");
        var rewarded = res.RewardBundle.Items.SingleOrDefault();
        Check(rewarded != null && rewarded.ItemTID == 4001 && rewarded.Amount == 2, "响应 RewardBundle：获得 4001 ×2");
        Check(rewarded != null && res.RewardBundle.ItemMap.TryGetValue(rewarded.ItemUID, out var got) && got.Amount == 2, "响应 RewardBundle.ItemMap：4001 持有 2");
        var updated = res.ShopBundle.UpdateProductList.SingleOrDefault();
        Check(updated != null && updated.ProductTID == 1 && updated.ShopTID == 900 && updated.BuyCount == 2, "响应 ShopBundle.UpdateProductList：商品1 BuyCount=2");

        // ---------- 还没建角色的玩家不能买 ----------
        using (var db = new GameDbContext(options))
        {
            var noHero = await NewShop(db).PurchaseAsync(2, new List<ShopProductPurchase> { new() { ProductID = 1, BuyCount = 1 } });
            Check(noHero.ErrorCode == ErrorCode.REQUIRE_CREATE_CHARACTER
                    && db.Users.AsNoTracking().Single(u => u.UserUID == 2).Gold == 2000,
                $"还没建角色的玩家购买：REQUIRE_CREATE_CHARACTER，不扣金币（实际 {noHero.ErrorCode}）");
        }

        // ---------- 限购 ----------
        res = await Buy((1, 2));
        Check(res.ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, $"限购 3 已买 2 再买 2 → 超限（实际 {res.ErrorCode}）");
        Check(Balance().Gold == 1000 && Owned(4001) == 2, "超限时不扣费不发奖");
        res = await Buy((1, 1));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Balance().Gold == 500, "再买 1 个刚好到上限，成功");
        res = await Buy((1, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, "到上限后再买 → 超限");

        // ---------- 余额不足 / 整批原子性 ----------
        res = await Buy((2, 2));
        Check(res.ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, $"钻石 150 买 200 的东西 → 余额不足（实际 {res.ErrorCode}）");
        res = await Buy((2, 1), (1, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, "一批里有一个超限 → 整批失败");
        Check(Balance().Diamond == 150 && Owned(4001) == 3 && Record(2) == null, "整批失败时，批内能买的那个也没生效");

        // ---------- 免费的固定奖励组 ----------
        res = await Buy((3, 1));
        Check(res.ErrorCode == ErrorCode.SUCCEED, $"免费礼包购买成功（实际 {res.ErrorCode}）");
        Check(res.ConsumeBundle.Items.Count == 0, "免费礼包无消耗");
        Check(Balance().Diamond == 350 && Owned(2507) == 5, $"礼包发放钻石 200 + 道具 2507 ×5（实际 钻石 {Balance().Diamond} / 2507 {Owned(2507)}）");
        res = await Buy((3, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, "免费礼包限购 1，第二次领 → 超限");

        // ---------- 发不出的奖励：拒绝且不扣费 ----------
        res = await Buy((4, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_CREATE_ITEM && Balance().Gold == 500, $"记忆碎片缺 TMemoryPiece 配置 → 拒绝且不扣费（实际 {res.ErrorCode}）");
        res = await Buy((5, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_CREATE_ITEM && Balance().Gold == 500, $"随机奖励组的权重之和不是 10000 → 拒绝且不扣费（实际 {res.ErrorCode}）");
        Check(Owned(4001) == 3, "被拒绝的随机奖励组没有发出任何东西");

        // ---------- 背包里的货币 ----------
        res = await Buy((6, 1));
        Check(res.ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT, "没有货币 1003 → 余额不足");
        using (var db = new GameDbContext(options))
        {
            db.Inventory.Add(new InventoryItem { ItemUID = ids.NextItemUid(), UserUID = Uid, TID = 1003, Kind = "ITEM", Amount = 50 });
            db.SaveChanges();
        }
        res = await Buy((6, 1));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Owned(1003) == 20 && Owned(2507) == 6, $"用背包货币 1003 购买：50 → 20，2507 5 → 6（实际 {Owned(1003)} / {Owned(2507)}）");

        // ---------- 商品状态与参数 ----------
        Check((await Buy((7, 1))).ErrorCode == ErrorCode.INVALID_CONDITION, "已下架商品 → INVALID_CONDITION");
        Check((await Buy((8, 1))).ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_PRODUCT_SOLDOUT, "标记售罄的商品 → SOLDOUT");
        Check((await Buy((9, 1))).ErrorCode == ErrorCode.NOT_OPEN_PERIOD_CONTENTS, "销售期已结束的商品 → NOT_OPEN_PERIOD_CONTENTS");
        Check((await Buy((12345, 1))).ErrorCode == ErrorCode.NOT_FIND_TABLE_DATA, "不存在的商品 → NOT_FIND_TABLE_DATA");
        Check((await Buy((1, 0))).ErrorCode == ErrorCode.INVALID_PARAM, "购买数量 0 → INVALID_PARAM");
        Check((await Buy()).ErrorCode == ErrorCode.INVALID_PARAM, "空请求 → INVALID_PARAM");

        // ---------- 周期重置 ----------
        await ExecAsync(conn, "UPDATE shop_purchase SET \"LastBuyTime\" = now() - interval '8 day' WHERE \"ProductTID\" = 1");
        await ExecAsync(conn, "UPDATE game_user SET \"Gold\" = 5000");
        res = await Buy((1, 3));
        Check(res.ErrorCode == ErrorCode.SUCCEED, $"周重置商店：上次购买在 8 天前，限购重新计数（实际 {res.ErrorCode}）");
        Check(Record(1)?.BuyCount == 3 && Record(1)?.TotalBuyCount == 6, $"重置后 BuyCount=3，TotalBuyCount 累计 6（实际 {Record(1)?.BuyCount} / {Record(1)?.TotalBuyCount}）");
        await ExecAsync(conn, "UPDATE shop_purchase SET \"LastBuyTime\" = now() - interval '400 day' WHERE \"ProductTID\" = 3");
        Check((await Buy((3, 1))).ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, "不重置的商店：隔 400 天限购依然有效");

        // ---------- 购买计数下发 / 全量存档 ----------
        await ExecAsync(conn, "UPDATE shop_purchase SET \"LastBuyTime\" = now() - interval '8 day' WHERE \"ProductTID\" = 6");
        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var bundle = await NewShop(db).BuildShopBundleAsync(Uid);
            Check(bundle.ShopProductList.Count == 3, $"ShopBundle 含 3 个买过的商品（实际 {bundle.ShopProductList.Count}）");
            Check(bundle.ShopProductMap.TryGetValue(1, out var p1) && p1.BuyCount == 3, "ShopBundle：商品1 本周期 BuyCount=3");
            Check(bundle.ShopProductMap.TryGetValue(6, out var p6) && p6.BuyCount == 0 && p6.TotalBuyCount == 1, "ShopBundle：商品6 已过周期，BuyCount 归 0、TotalBuyCount 保留");

            var load = await new PlayerService(db, ids, new GameServerOptions(), gm, new RewardService(db, ids, gm, NullLogger<RewardService>.Instance)).BuildLoadUserDataAsync(Uid);
            Check(load.ItemMap.Values.Any(i => i.TID == 4001 && i.Amount == 6), "全量存档 ItemMap 含买到的道具 4001 ×6");
            Check(load.ItemMap.Values.Any(i => i.TID == 2507 && i.Amount == 6), "全量存档 ItemMap 含 2507 ×6");
        }

        // ---------- 实例类奖励：记忆碎片 ----------
        await ExecAsync(conn, "UPDATE game_user SET \"Gold\" = 100000");
        res = await Buy((10, 2));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Balance().Gold == 99800, $"记忆碎片 ×2 购买成功，金币 100000 → 99800（实际 {res.ErrorCode} / {Balance().Gold}）");
        var pieces = res.RewardBundle.MemoryPieceMap.Values.ToList();
        Check(pieces.Count == 2 && pieces.Select(p => p.MemoryPieceUID).Distinct().Count() == 2, "生成 2 个 UID 不同的记忆碎片实例");
        Check(res.RewardBundle.Items.Count == 2
            && res.RewardBundle.Items.All(i => i.ItemTID == 40309 && i.Amount == 1 && res.RewardBundle.MemoryPieceMap.ContainsKey(i.ItemUID)),
            "RewardBundle.Items 每个实例一条（数量 1），UID 能在 MemoryPieceMap 里找到");
        var piece = pieces.First();
        Check(piece.TID == 309 && piece.ItemTID == 40309 && piece.Level == 1 && piece.Exp == 0 && piece.UncapValue == 0
            && piece.IsLock && piece.EquipCharUID == 0 && piece.Status == EMemoryPieceStatus.NORMAL,
            "记忆碎片初始形态：TID=配置 ID、ItemTID=道具 ID、1 级、未突破、按 IsDefaultLock 上锁");
        Check(piece.SkillList.Select(s => s.SkillTID).SequenceEqual(new uint[] { 330917101, 330927201 })
            && piece.SkillList.All(s => s.Level == 1 && s.Exp == 0),
            "记忆碎片带基础技能和属性技能各 1 级，不带要突破才解锁的技能");
        Check(Instances("MEMORYPIECE").Count == 2
            && Instances("MEMORYPIECE").All(r => r.ItemUID > 721000000100000000 && r.ItemUID < 721000000200000000),
            "记忆碎片落库 2 行，UID 在记忆碎片号段内");

        // ---------- 实例类奖励：随机防具箱 ----------
        res = await Buy((11, 40));
        var armors = res.RewardBundle.EquipmentMap.Values.ToList();
        Check(res.ErrorCode == ErrorCode.SUCCEED && armors.Count == 40 && res.RewardBundle.Items.Count == 40 && Balance().Gold == 99400,
            $"防具箱 ×40：生成 40 件防具，扣 400 金币（实际 {res.ErrorCode} / {armors.Count} 件 / 金币 {Balance().Gold}）");
        Check(armors.All(a => a.Level == 1 && a.Exp == 0 && a.StatList.Count == 1 && a.Enchant == null && !a.IsLock && a.EquipCharUID == 0),
            "防具初始形态：1 级、只有一条主属性、没有待确认的附魔");
        Check(armors.All(a =>
                (a.ItemTID == 50151 && a.TID == 40151 && a.StatList[0].TID == 15011)
                || (a.ItemTID == 50154 && a.TID == 40154 && new uint[] { 15041, 15042, 15043 }.Contains(a.StatList[0].TID))),
            "主属性只从该防具自己的主属性组里取（不取副属性行和权重 0 的行）");
        Check(armors.Any(a => a.ItemTID == 50151) && armors.Any(a => a.ItemTID == 50154), "40 次抽取里两种防具都出现过");
        Check(armors.Where(a => a.ItemTID == 50154).Select(a => a.StatList[0].TID).Distinct().Count() >= 2, "戒指的主属性是随机的");
        Check(Instances("EQUIPMENT").Count == 40
            && Instances("EQUIPMENT").All(r => r.ItemUID > 721000000200000000 && r.ItemUID < 721000000300000000),
            "防具落库 40 行，UID 在防具号段内");

        // ---------- 实例类奖励：随机神器箱（限购 2） ----------
        res = await Buy((12, 2));
        var artifacts = res.RewardBundle.ArtifactMap.Values.ToList();
        Check(res.ErrorCode == ErrorCode.SUCCEED && artifacts.Count == 2, $"神器箱 ×2：生成 2 个神器（实际 {res.ErrorCode} / {artifacts.Count}）");
        Check(artifacts.All(a => a.TID == a.ItemTID && a.Level == 1 && a.Slot == 0 && a.IsLock && a.SkillList.Count == 2
                && a.SkillList[0].SkillTID == a.ItemTID * 100 + 11 && a.SkillList[1].SkillTID == a.ItemTID * 100 + 22),
            "神器带增益、减益两个技能，技能 TID 来自各自的技能组");
        Check(artifacts.All(a => a.SkillList[0].Level >= 1 && a.SkillList[0].Level <= 3 && a.SkillList[1].Level == 3),
            "神器技能等级按各自的等级概率组取（夹具里减益组只有 3 级）");
        Check(Instances("ARTIFACT").All(r => r.ItemUID > 721000000300000000 && r.ItemUID < 721000000400000000), "神器 UID 在神器号段内");
        Check((await Buy((12, 1))).ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT, "神器箱限购 2，第 3 个 → 超限");

        // ---------- 不可堆叠的突破材料（PIECE）：一行，数量累加 ----------
        res = await Buy((13, 3));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Owned(30309) == 3, $"突破材料 ×3 购买成功（实际 {res.ErrorCode} / 持有 {Owned(30309)}）");
        res = await Buy((13, 2));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Owned(30309) == 5 && Instances("ITEM").Count(r => r.TID == 30309) == 1,
            "再买 2 个：仍是一行，数量 5");

        // ---------- 仍然发不了的奖励：拒绝且不扣费 ----------
        long goldBefore = Balance().Gold;
        Check((await Buy((14, 1))).ErrorCode == ErrorCode.FAILED_CREATE_ITEM && Balance().Gold == goldBefore, "限时道具 → 拒绝且不扣费");
        Check((await Buy((15, 1))).ErrorCode == ErrorCode.FAILED_CREATE_ITEM && Balance().Gold == goldBefore,
            "随机奖励组里只要有一个候选发不了 → 整个商品拒绝且不扣费");

        // ---------- 含实例的整批原子性 ----------
        res = await Buy((10, 1), (12, 1));
        Check(res.ErrorCode == ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT && Instances("MEMORYPIECE").Count == 2 && Balance().Gold == goldBefore,
            "一批里神器箱超限 → 同批的记忆碎片也没有生成、没有扣费");

        // ---------- 实例背包容量 ----------
        int room = RewardService.MaxInstancesPerKind - Instances("EQUIPMENT").Count;
        res = await Buy((11, (uint)room + 1));
        Check(res.ErrorCode == ErrorCode.NOT_ENOUGH_EQUIPMENT_EMPTY_AMOUNT && Instances("EQUIPMENT").Count == 40 && Balance().Gold == goldBefore,
            $"防具超过持有上限 → 拒绝且不扣费（实际 {res.ErrorCode}）");
        res = await Buy((11, (uint)room));
        Check(res.ErrorCode == ErrorCode.SUCCEED && Instances("EQUIPMENT").Count == RewardService.MaxInstancesPerKind,
            $"刚好买满到上限 → 成功（实际 {res.ErrorCode} / {Instances("EQUIPMENT").Count} 件）");

        // ---------- 重启后（新的 IdGenerator 从库里续号）继续生成实例不撞主键 ----------
        using (var db = new GameDbContext(options))
        {
            var restarted = new IdGenerator();
            restarted.Initialize(db);
            var afterRestart = await NewShop(db, restarted).PurchaseAsync(Uid,
                new List<ShopProductPurchase> { new() { ProductID = 10, BuyCount = 1 } });
            Check(afterRestart.ErrorCode == ErrorCode.SUCCEED && Instances("MEMORYPIECE").Select(r => r.ItemUID).Distinct().Count() == 3,
                $"重启后再买记忆碎片成功，UID 不重复（实际 {afterRestart.ErrorCode}）");
            ids.Initialize(db); // 后面的用例继续用原来的分配器，同步到库里的最大值
        }

        // ---------- 全量存档带上实例 ----------
        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var load = await new PlayerService(db, ids, new GameServerOptions(), gm, new RewardService(db, ids, gm, NullLogger<RewardService>.Instance)).BuildLoadUserDataAsync(Uid);
            Check(load.MemoryPieceMap.Count == 3 && load.EquipmentMap.Count == RewardService.MaxInstancesPerKind && load.ArtifactMap.Count == 2,
                $"全量存档：记忆碎片 3 / 防具 {RewardService.MaxInstancesPerKind} / 神器 2（实际 {load.MemoryPieceMap.Count} / {load.EquipmentMap.Count} / {load.ArtifactMap.Count}）");
            Check(load.MemoryPieceMap.TryGetValue(piece.MemoryPieceUID, out var reloaded)
                && reloaded.TID == piece.TID && reloaded.ItemTID == piece.ItemTID && reloaded.IsLock == piece.IsLock
                && reloaded.SkillList.Select(s => (s.SkillTID, s.Level)).SequenceEqual(piece.SkillList.Select(s => (s.SkillTID, s.Level))),
                "全量存档里的记忆碎片与购买时下发的一致");
            Check(armors.All(a => load.EquipmentMap.TryGetValue(a.EquipmentUID, out var e)
                    && e.TID == a.TID && e.ItemTID == a.ItemTID && e.StatList.Count == 1 && e.StatList[0].TID == a.StatList[0].TID),
                "全量存档里的防具（含主属性）与购买时下发的一致");
            Check(artifacts.All(a => load.ArtifactMap.TryGetValue(a.ArtifactUID, out var x)
                    && x.TID == a.TID && x.SkillList.Select(s => (s.SkillTID, s.Level)).SequenceEqual(a.SkillList.Select(s => (s.SkillTID, s.Level)))),
                "全量存档里的神器（含技能等级）与购买时下发的一致");
            Check(load.ItemMap.Values.Any(i => i.TID == 30309 && i.Amount == 5), "全量存档 ItemMap 含突破材料 30309 ×5");
            Check(load.ItemMap.Values.All(i => i.TID != 40309 && i.TID != 50151 && i.TID != 50154 && i.TID != 61601 && i.TID != 62601),
                "实例不会混进 ItemMap");
        }

        // ---------- 并发：钻石只够买 10 次，20 个请求同时到 ----------
        await ExecAsync(conn, "UPDATE game_user SET \"Diamond\" = 1000");
        long ownedBefore = Owned(4001);
        var all = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Buy((2, 1)))));
        int ok = all.Count(r => r.ErrorCode == ErrorCode.SUCCEED);
        int poor = all.Count(r => r.ErrorCode == ErrorCode.NOT_ENOUGH_ITEM_AMOUNT);
        Check(ok == 10 && poor == 10, $"并发 20 笔恰好成功 10 笔（成功 {ok} / 余额不足 {poor}）");
        Check(Balance().Diamond == 0, $"并发后钻石 1000 → 0，没有多扣或少扣（实际 {Balance().Diamond}）");
        Check(Owned(4001) - ownedBefore == 20 && Record(2)?.TotalBuyCount == 10,
            $"并发后道具 +20、购买计数 10（实际 +{Owned(4001) - ownedBefore} / {Record(2)?.TotalBuyCount}）");

        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "==== 商店 全部通过 ====" : $"==== 商店 失败 {failures} 项 ====");
        return failures;
    }

    private static async Task SeedConfigAsync(string conn)
    {
        await ExecAsync(conn,
            "CREATE TABLE gm_shop_product (" +
            "\"ProductID\" integer PRIMARY KEY, \"ShopID\" integer NOT NULL, \"Name\" varchar(60) NOT NULL DEFAULT '', " +
            "\"ProductType\" varchar(24) NOT NULL DEFAULT 'ITEM', \"RewardID\" integer NOT NULL DEFAULT 0, " +
            "\"RewardCount\" integer NOT NULL DEFAULT 0, \"PriceItemID\" integer NOT NULL DEFAULT 0, " +
            "\"PriceItemCount\" integer NOT NULL DEFAULT 0, \"ProductCount\" integer NOT NULL DEFAULT 0, " +
            "\"IsSoldOut\" boolean NOT NULL DEFAULT false, \"IsDiscount\" boolean NOT NULL DEFAULT false, " +
            "\"DiscountRate\" integer NOT NULL DEFAULT 0, \"StartDate\" timestamptz, \"EndDate\" timestamptz, " +
            "\"IsBonus\" boolean NOT NULL DEFAULT false, \"BonusAmount\" integer NOT NULL DEFAULT 0, " +
            "\"DisplayOrder\" integer NOT NULL DEFAULT 0, \"EnablePurchase\" boolean NOT NULL DEFAULT false, " +
            "\"UpdatedAt\" timestamptz NOT NULL DEFAULT now())");
        await TestSupport.CreateTableRowTableAsync(conn);

        // 商店 900 每周重置，901 不重置
        // 商品：(ID, 商店, 类型, 内容ID, 内容数量, 货币, 单价, 限购, 售罄, 结束时间, 上架)
        await ExecAsync(conn,
            "INSERT INTO gm_shop_product (\"ProductID\",\"ShopID\",\"ProductType\",\"RewardID\",\"RewardCount\",\"PriceItemID\",\"PriceItemCount\",\"ProductCount\",\"IsSoldOut\",\"EndDate\",\"EnablePurchase\") VALUES " +
            "(1, 900, 'ITEM',   4001,  1, 1001, 500, 3, false, NULL, true)," +                       // 金币买道具，限购 3
            "(2, 900, 'ITEM',   4001,  2, 2001, 100, 0, false, NULL, true)," +                       // 钻石买道具，不限购
            "(3, 901, 'REWARD', 500,   1, 0,    0,   1, false, NULL, true)," +                       // 免费固定礼包，限购 1
            "(4, 900, 'ITEM',   40208, 1, 1001, 10,  0, false, NULL, true)," +                       // 记忆碎片（不可堆叠）
            "(5, 900, 'REWARD', 600,   1, 1001, 10,  0, false, NULL, true)," +                       // 随机奖励组
            "(6, 900, 'ITEM',   2507,  1, 1003, 30,  0, false, NULL, true)," +                       // 用背包里的货币买
            "(7, 900, 'ITEM',   4001,  1, 1001, 1,   0, false, NULL, false)," +                      // 已下架
            "(8, 900, 'ITEM',   4001,  1, 1001, 1,   0, true,  NULL, true)," +                       // 标记售罄
            "(9, 900, 'ITEM',   4001,  1, 1001, 1,   0, false, now() - interval '1 day', true)," +   // 销售期已结束
            "(10, 900, 'ITEM',   40309, 1, 1001, 100, 0, false, NULL, true)," +                      // 记忆碎片（配置齐全）
            "(11, 900, 'REWARD', 700,   1, 1001, 10,  0, false, NULL, true)," +                      // 随机防具箱
            "(12, 901, 'REWARD', 800,   1, 1001, 10,  2, false, NULL, true)," +                      // 随机神器箱，限购 2
            "(13, 901, 'ITEM',   30309, 1, 1001, 10,  5, false, NULL, true)," +                      // 不可堆叠的突破材料
            "(14, 900, 'ITEM',   2601,  1, 1001, 100, 10, false, NULL, true)," +                     // 限时道具
            "(15, 900, 'REWARD', 810,   1, 1001, 10,  0, false, NULL, true)");                       // 随机组里有发不了的候选

        (string Table, string Json)[] rows =
        {
            ("TShop", "{\"ID\":900,\"ResetType\":\"WEEKLY\"}"),
            ("TShop", "{\"ID\":901,\"ResetType\":\"NONE\"}"),
            ("TItem", "{\"ID\":4001,\"ItemType\":\"EXP\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2507,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2001,\"ItemType\":\"CURRENCY\",\"IsStack\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":40208,\"ItemType\":\"MEMORYPIECE\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":40309,\"ItemType\":\"MEMORYPIECE\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":1,\"MemoryPieceID\":309}"),
            ("TItem", "{\"ID\":50151,\"ItemType\":\"ARMOR\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":0,\"ArmorID\":40151}"),
            ("TItem", "{\"ID\":50154,\"ItemType\":\"ARMOR\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":0,\"ArmorID\":40154}"),
            ("TItem", "{\"ID\":61601,\"ItemType\":\"ARTIFACT\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":1,\"ArtifactID\":61601}"),
            ("TItem", "{\"ID\":62601,\"ItemType\":\"ARTIFACT\",\"IsStack\":0,\"DurationTime\":0,\"LimitedTime\":0,\"IsDefaultLock\":1,\"ArtifactID\":62601}"),
            ("TItem", "{\"ID\":30309,\"ItemType\":\"PIECE\",\"IsStack\":0,\"IsUnique\":1,\"DurationTime\":0,\"LimitedTime\":0}"),
            ("TItem", "{\"ID\":2601,\"ItemType\":\"TICKET\",\"IsStack\":1,\"IsUnique\":1,\"DurationTime\":0,\"LimitedTime\":7}"),

            // 记忆碎片 309：基础技能、属性技能、突破 3 阶才解锁的技能
            ("TMemoryPiece", "{\"ID\":309,\"SkillGroupID\":33091,\"StatSkillGroupID\":33092,\"UncapSkillGroupID\":33093}"),
            ("TSkill", "{\"ID\":330917101,\"GroupID\":33091,\"Level\":1,\"LevelMax\":6,\"UnlockUncapValue\":0}"),
            ("TSkill", "{\"ID\":330927201,\"GroupID\":33092,\"Level\":1,\"LevelMax\":6,\"UnlockUncapValue\":0}"),
            ("TSkill", "{\"ID\":330937301,\"GroupID\":33093,\"Level\":1,\"LevelMax\":1,\"UnlockUncapValue\":3}"),

            // 防具：头盔主属性组只有 1 条；戒指主属性组 3 条可用 + 1 条权重 0 + 1 条副属性（后两条不应被取到）
            ("TArmor", "{\"ID\":40151,\"ArmorType\":\"HEAD\",\"ArmorMainStatGID\":1501,\"ArmorSubStatGID\":0}"),
            ("TArmor", "{\"ID\":40154,\"ArmorType\":\"RING\",\"ArmorMainStatGID\":1504,\"ArmorSubStatGID\":0}"),
            ("TArmorStat", "{\"ID\":15011,\"GroupID\":1501,\"ArmorStatPositionType\":\"MAIN\",\"ArmorStatChanceRate\":1}"),
            ("TArmorStat", "{\"ID\":15041,\"GroupID\":1504,\"ArmorStatPositionType\":\"MAIN\",\"ArmorStatChanceRate\":1}"),
            ("TArmorStat", "{\"ID\":15042,\"GroupID\":1504,\"ArmorStatPositionType\":\"MAIN\",\"ArmorStatChanceRate\":1}"),
            ("TArmorStat", "{\"ID\":15043,\"GroupID\":1504,\"ArmorStatPositionType\":\"MAIN\",\"ArmorStatChanceRate\":1}"),
            ("TArmorStat", "{\"ID\":15048,\"GroupID\":1504,\"ArmorStatPositionType\":\"MAIN\",\"ArmorStatChanceRate\":0}"),
            ("TArmorStat", "{\"ID\":15049,\"GroupID\":1504,\"ArmorStatPositionType\":\"SUB\",\"ArmorStatChanceRate\":1000}"),

            // 神器：增益等级 1~3，减益等级固定 3
            ("TArtifact", "{\"ID\":61601,\"BuffSkillGroupID\":616011,\"DebuffSkillGroupID\":616012,\"BuffSkillLevelRateGroupID\":10,\"DebuffSkillLevelRateGroupID\":20}"),
            ("TArtifact", "{\"ID\":62601,\"BuffSkillGroupID\":626011,\"DebuffSkillGroupID\":626012,\"BuffSkillLevelRateGroupID\":10,\"DebuffSkillLevelRateGroupID\":20}"),
            ("TSkill", "{\"ID\":6160111,\"GroupID\":616011,\"Level\":1,\"LevelMax\":3,\"UnlockUncapValue\":0}"),
            ("TSkill", "{\"ID\":6160122,\"GroupID\":616012,\"Level\":1,\"LevelMax\":3,\"UnlockUncapValue\":0}"),
            ("TSkill", "{\"ID\":6260111,\"GroupID\":626011,\"Level\":1,\"LevelMax\":3,\"UnlockUncapValue\":0}"),
            ("TSkill", "{\"ID\":6260122,\"GroupID\":626012,\"Level\":1,\"LevelMax\":3,\"UnlockUncapValue\":0}"),
            ("TArtifactSkillLevel", "{\"ID\":101,\"GroupID\":10,\"SkillLevel\":1,\"SkillLevelRate\":5000}"),
            ("TArtifactSkillLevel", "{\"ID\":102,\"GroupID\":10,\"SkillLevel\":2,\"SkillLevelRate\":3000}"),
            ("TArtifactSkillLevel", "{\"ID\":103,\"GroupID\":10,\"SkillLevel\":3,\"SkillLevelRate\":2000}"),
            ("TArtifactSkillLevel", "{\"ID\":203,\"GroupID\":20,\"SkillLevel\":3,\"SkillLevelRate\":10000}"),

            ("TReward", "{\"ID\":5001,\"GroupID\":500,\"RewardType\":\"FIXED\",\"SetCount\":0,\"GetRate\":10000,\"RewardPrizeID\":5001,\"Amount\":1}"),
            ("TReward", "{\"ID\":6001,\"GroupID\":600,\"RewardType\":\"FIXEDRANDOM\",\"SetCount\":1,\"GetRate\":10000,\"RewardPrizeID\":6001,\"Amount\":1}"),
            ("TReward", "{\"ID\":7001,\"GroupID\":700,\"RewardType\":\"FIXEDRANDOM\",\"SetCount\":1,\"GetRate\":10000,\"RewardPrizeID\":7001,\"Amount\":1}"),
            ("TReward", "{\"ID\":8001,\"GroupID\":800,\"RewardType\":\"FIXEDRANDOM\",\"SetCount\":1,\"GetRate\":10000,\"RewardPrizeID\":8001,\"Amount\":1}"),
            ("TReward", "{\"ID\":8101,\"GroupID\":810,\"RewardType\":\"FIXEDRANDOM\",\"SetCount\":1,\"GetRate\":10000,\"RewardPrizeID\":8101,\"Amount\":1}"),
            ("TRewardPrize", "{\"ID\":50011,\"GroupID\":5001,\"ItemID\":2001,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":200,\"GetRate\":10000}"),
            ("TRewardPrize", "{\"ID\":50012,\"GroupID\":5001,\"ItemID\":2507,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":5,\"GetRate\":10000}"),
            ("TRewardPrize", "{\"ID\":60011,\"GroupID\":6001,\"ItemID\":4001,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":250}"),       // 权重之和 ≠ 10000
            ("TRewardPrize", "{\"ID\":70011,\"GroupID\":7001,\"ItemID\":50151,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":4000}"),
            ("TRewardPrize", "{\"ID\":70012,\"GroupID\":7001,\"ItemID\":50154,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":6000}"),
            ("TRewardPrize", "{\"ID\":80011,\"GroupID\":8001,\"ItemID\":61601,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":5000}"),
            ("TRewardPrize", "{\"ID\":80012,\"GroupID\":8001,\"ItemID\":62601,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":5000}"),
            ("TRewardPrize", "{\"ID\":81011,\"GroupID\":8101,\"ItemID\":4001,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":5000}"),
            ("TRewardPrize", "{\"ID\":81012,\"GroupID\":8101,\"ItemID\":2601,\"CharacterID\":0,\"SummonID\":0,\"GetCount\":1,\"GetRate\":5000}"),      // 限时道具，发不了
        };
        await TestSupport.InsertTableRowsAsync(conn, rows);
    }

    private static Task ExecAsync(string conn, string sql) => TestSupport.ExecAsync(conn, sql);
}
