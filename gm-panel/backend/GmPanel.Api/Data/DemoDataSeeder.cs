using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Game;
using GmPanel.Api.Models.Gm;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Data;

/// <summary>
/// 演示数据（开关：Database:SeedDemoData，默认关闭）。
/// 仅在玩家表为空时写入一批虚构玩家，方便在没有游戏服的本地环境体验后台界面。
/// 这些数据是随机编造的，不要在正式库开启。
/// </summary>
public static class DemoDataSeeder
{
    private const int PlayerCount = 60;
    private const long GameCharacterUidBase = 721_000_000_000_000_000L;
    private const long GameItemUidBase = 721_000_000_400_000_000L;

    // 取自角色目录（客户端资源里的 PC#### 编号）
    private static readonly int[] CharacterTids = { 1101, 1102, 1103, 1201, 1202, 1301, 1302, 1305, 1308, 1401, 1402, 1407 };

    // 客户端 ConstTid 里的几个道具：体力药水、遗迹派遣券、合成石、附魔石、常驻抽卡点数、冒险经验
    private static readonly int[] ItemTids = { 3001, 2601, 3702, 3703, 2510, 4000 };

    public static async Task SeedAsync(GmDbContext db, GameOptions game, ILogger logger, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(ct))
        {
            logger.LogInformation("玩家表已有数据，跳过演示数据写入");
            return;
        }

        var random = new Random(20261203);
        var now = DateTime.UtcNow;
        var epoch = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var sequence = 0;
        // 与游戏服 IdGenerator.NextGlobalId 相同的构造方式：毫秒时间戳左移 12 位 + 序号
        long GlobalId(DateTime at) => ((long)(at - epoch).TotalMilliseconds << 12) | (long)(++sequence & 0xFFF);

        // 与游戏服 IdGenerator 相同的起点：角色从 CHAR_START_UID 向上，道具从 CHAR_START_UID + 4 亿向上
        var characterUid = GameCharacterUidBase;
        var itemUid = GameItemUidBase;

        for (var i = 0; i < PlayerCount; i++)
        {
            var created = now.AddDays(-random.NextDouble() * 30).AddMinutes(-10);
            // 前 6 个玩家刚刚登录过（用于展示“在线”），其余随机分布在注册之后
            var lastLogin = i < 6
                ? now.AddSeconds(-random.Next(10, 170))
                : created.AddSeconds(random.NextDouble() * (now - created).TotalSeconds);

            var account = new Account
            {
                AccountUID = GlobalId(created),
                DID = $"demo-device-{i + 1:D4}",
                Token = Guid.NewGuid().ToString("N"),
                Platform = random.Next(1, 3),
                CreateTime = created,
                LastLoginTime = lastLogin,
            };
            var user = new User
            {
                UserUID = GlobalId(created),
                AccountUID = account.AccountUID,
                SUID = GlobalId(created),
                ServerUID = 1,
                Name = $"Sailor{10000 + i * 37 % 90000}",
                Level = random.Next(1, 60),
                Exp = random.Next(0, 50_000),
                Gold = random.Next(1_000, 5_000_000),
                Diamond = random.Next(0, 30_000),
                Lang = 4,
                Country = 86,
                CurStamina = random.Next(0, 160),
                MaxStamina = 120,
                StaminaUpdateTime = lastLogin,
                CreateTime = created,
                LastLoginTime = lastLogin,
            };
            db.Accounts.Add(account);
            db.Users.Add(user);

            foreach (var tid in CharacterTids.OrderBy(_ => random.Next()).Take(random.Next(1, 7)))
            {
                db.Characters.Add(new PlayerCharacter
                {
                    CharacterUID = ++characterUid,
                    UserUID = user.UserUID,
                    TID = tid,
                    Level = random.Next(1, user.Level + 1),
                    Exp = random.Next(0, 10_000),
                    QualityValue = random.Next(1, 6),
                    RelationshipExp = random.Next(0, 3_000),
                    Favorite = random.Next(5) == 0,
                });
            }

            foreach (var tid in ItemTids.OrderBy(_ => random.Next()).Take(random.Next(2, 6)))
            {
                db.Inventory.Add(new InventoryItem
                {
                    ItemUID = ++itemUid,
                    UserUID = user.UserUID,
                    TID = tid,
                    Kind = InventoryKinds.Item,
                    Amount = random.Next(1, 500),
                });
            }

            var stageCount = random.Next(0, 12);
            for (var s = 0; s < stageCount; s++)
            {
                var cleared = random.Next(4) != 0;
                db.StageProgresses.Add(new StageProgress
                {
                    UserUID = user.UserUID,
                    StageTID = 10101 + s,
                    StageType = s % 3 == 0 ? 5 : 1, // TStageType：5 MAINSTORY / 1 ADVENTURE
                    ClearRank = cleared ? random.Next(1, 4) : 0,
                    PlayCnt = random.Next(1, 9),
                    ClearCnt = cleared ? random.Next(1, 5) : 0,
                    BestTurn = cleared ? random.Next(3, 20) : 0,
                    UpdateTime = lastLogin,
                });
            }

            var gachaCount = random.Next(0, 25);
            for (var g = 0; g < gachaCount; g++)
            {
                var at = created.AddSeconds(random.NextDouble() * (now - created).TotalSeconds);
                db.GachaHistories.Add(new GachaHistory
                {
                    UserUID = user.UserUID,
                    GachaTID = 1001,
                    RewardTID = CharacterTids[random.Next(CharacterTids.Length)],
                    RewardQuality = random.Next(100) < 4 ? 5 : random.Next(100) < 20 ? 4 : 3,
                    PityCount = g % 80,
                    CreateTime = at,
                });
                db.GameLogs.Add(new GameLog { UserUID = user.UserUID, LogType = "GACHA", Detail = "{\"GachaTID\":1001,\"Count\":1}", Ip = DemoIp(random), CreateTime = at });
            }

            db.GameLogs.Add(new GameLog { UserUID = user.UserUID, LogType = "REGISTER", Ip = DemoIp(random), CreateTime = created });
            var loginCount = random.Next(1, 12);
            for (var l = 0; l < loginCount; l++)
            {
                var at = l == 0 ? lastLogin : created.AddSeconds(random.NextDouble() * (lastLogin - created).TotalSeconds);
                db.GameLogs.Add(new GameLog { UserUID = user.UserUID, LogType = GameLogTypes.Login, Detail = "{\"Platform\":" + account.Platform + "}", Ip = DemoIp(random), CreateTime = at });
            }

            if (i < 6)
            {
                db.PlayerPresences.Add(new PlayerPresence { UserUID = user.UserUID, LastActiveTime = now.AddSeconds(-random.Next(5, 60)) });
            }
        }

        if (!await db.GachaBanners.AnyAsync(ct))
        {
            db.GachaBanners.Add(new GachaBanner
            {
                GachaTID = 1001,
                Name = "常驻召唤（演示）",
                GachaType = "ALWAYS",
                UseCurrencyType = "ALL",
                UseItemTID = 2510,
                UseItemCount = 1,
                UseDiamondCount = 300,
                PityGachaPoint = 80,
                IsEnabled = true,
                UpdatedAt = now,
            });
            foreach (var countType in new[] { "ONCE", "TENTH" })
            {
                db.GachaRates.AddRange(
                    new GachaRate { GachaTID = 1001, CountType = countType, RewardType = "CHARACTER", QualityValue = 5, Rate = 300, PickUpRate = 0 },
                    new GachaRate { GachaTID = 1001, CountType = countType, RewardType = "CHARACTER", QualityValue = 4, Rate = 1700, PickUpRate = 0 },
                    new GachaRate { GachaTID = 1001, CountType = countType, RewardType = "MEMORYPIECE", QualityValue = 3, Rate = 8000, PickUpRate = 0 });
            }
        }

        if (!await db.ShopProducts.AnyAsync(ct))
        {
            db.ShopProducts.AddRange(
                new ShopProduct { ProductID = 1, ShopID = 1, Name = "体力药水（演示）", ProductType = "ITEM", RewardID = 3001, RewardCount = 1, PriceItemID = game.CurrencyTids.Gem, PriceItemCount = 50, ProductCount = 5, DisplayOrder = 1, EnablePurchase = true, UpdatedAt = now },
                new ShopProduct { ProductID = 2, ShopID = 1, Name = "合成石 ×10（演示）", ProductType = "ITEM", RewardID = 3702, RewardCount = 10, PriceItemID = game.CurrencyTids.Gold, PriceItemCount = 20_000, DisplayOrder = 2, EnablePurchase = true, IsDiscount = true, DiscountRate = 20, UpdatedAt = now },
                new ShopProduct { ProductID = 3, ShopID = 2, Name = "附魔石 ×5（演示）", ProductType = "ITEM", RewardID = 3703, RewardCount = 5, PriceItemID = game.CurrencyTids.Gem, PriceItemCount = 120, DisplayOrder = 1, EnablePurchase = false, UpdatedAt = now });
        }

        await db.SaveChangesAsync(ct);
        logger.LogWarning("已写入 {Count} 名演示玩家及相关演示数据（Database:SeedDemoData=true）。这些数据是虚构的，请勿在正式库使用该开关", PlayerCount);
    }

    private static string DemoIp(Random random) => $"10.0.{random.Next(0, 255)}.{random.Next(1, 255)}";
}
