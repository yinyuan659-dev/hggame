using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Shared.Constants;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;
using StarSailors.Shared.Packets.Req;
using StarSailors.Shared.Packets.Res;

namespace StarSailors.Server.Services;

/// <summary>
/// 商店：游戏内货币购买（Shop/ProductPurchase）与购买计数下发。
///
/// 配置来源：商品读 gm_shop_product（GM 后台可改）；商店重置周期读 gm_table_row 里的 TShop。
/// 现金商品不在 gm_shop_product 里，本服务不处理。
///
/// 奖励怎么发由 <see cref="RewardService"/> 决定（可堆叠道具、记忆碎片/防具/神器实例、固定与随机奖励组）。
/// 它判定发不了的奖励（限时道具、时装、收藏品等），对应商品一律拒绝购买且不扣费，而不是扣了钱发不出东西。
/// </summary>
public sealed class ShopService
{
    /// <summary>单次请求里同一商品的购买数量上限（防止金额/数量溢出）。</summary>
    public const int MaxBuyCountPerRequest = 9999;

    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly GmBridge _gm;
    private readonly RewardService _rewards;
    private readonly ILogger<ShopService> _log;

    public ShopService(GameDbContext db, IdGenerator ids, GmBridge gm, RewardService rewards, ILogger<ShopService> log)
    {
        _db = db;
        _ids = ids;
        _gm = gm;
        _rewards = rewards;
        _log = log;
    }

    // ---------------- 购买 ----------------

    /// <summary>
    /// 购买一批商品，整批要么全部成功要么全部不生效。
    /// 校验顺序：参数 → 商品存在/上架/售罄/销售期 → 奖励可发放 → 限购 → 货币余额 → 实例背包容量。
    /// </summary>
    public async Task<ShopProductPurchaseRes> PurchaseAsync(
        long userUid, IReadOnlyList<ShopProductPurchase> requests, CancellationToken ct = default)
    {
        // 同一商品在请求里出现多次时合并数量
        var wanted = new Dictionary<int, int>();
        foreach (var r in requests ?? Array.Empty<ShopProductPurchase>())
        {
            if (r == null || r.ProductID == 0 || r.ProductID > int.MaxValue
                || r.BuyCount == 0 || r.BuyCount > MaxBuyCountPerRequest)
            {
                return Fail(ErrorCode.INVALID_PARAM);
            }
            int id = (int)r.ProductID;
            int total = wanted.GetValueOrDefault(id) + (int)r.BuyCount;
            if (total > MaxBuyCountPerRequest) return Fail(ErrorCode.INVALID_PARAM);
            wanted[id] = total;
        }
        if (wanted.Count == 0) return Fail(ErrorCode.INVALID_PARAM);

        var now = DateTime.UtcNow;
        var products = await _gm.GetShopProductsAsync(wanted.Keys.ToList(), ct);
        foreach (int id in wanted.Keys)
        {
            if (!products.TryGetValue(id, out var p)) return Fail(ErrorCode.NOT_FIND_TABLE_DATA);
            if (!p.EnablePurchase) return Fail(ErrorCode.INVALID_CONDITION);
            if (p.IsSoldOut) return Fail(ErrorCode.FAILED_SHOP_BUY_REASON_PRODUCT_SOLDOUT);
            if ((p.StartDate.HasValue && now < p.StartDate.Value) || (p.EndDate.HasValue && now >= p.EndDate.Value))
            {
                return Fail(ErrorCode.NOT_OPEN_PERIOD_CONTENTS);
            }
            if (p.PriceItemCount < 0 || (p.PriceItemCount > 0 && p.PriceItemID <= 0))
            {
                return Fail(ErrorCode.INVALID_TABLE_VALUE);
            }
        }

        var plans = await PlanRewardsAsync(products.Values, ct);
        if (plans == null) return Fail(ErrorCode.FAILED_CREATE_ITEM);

        var resetTypes = await GetShopResetTypesAsync(products.Values.Select(p => p.ShopID), ct);

        // 锁住玩家行：同一玩家的并发购买串行执行，避免余额和限购被重复使用
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        // 用 ToListAsync 原样执行（不让 EF 再包一层子查询）
        var user = (await _db.Users
            .FromSqlInterpolated($"SELECT * FROM game_user WHERE \"UserUID\" = {userUid} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (user == null) return Fail(ErrorCode.NOT_FIND_USER);
        if (!user.IsCreated) return Fail(ErrorCode.REQUIRE_CREATE_CHARACTER);

        var productIds = wanted.Keys.ToList();
        var records = await _db.ShopPurchases
            .Where(x => x.UserUID == userUid && productIds.Contains(x.ProductTID))
            .ToDictionaryAsync(x => x.ProductTID, ct);

        var costs = new Dictionary<int, long>();
        var rolled = new RolledRewards(); // 随机奖励在这里掷骰；后面任何一步失败都不落库
        foreach (var (id, count) in wanted)
        {
            var p = products[id];
            records.TryGetValue(id, out var record);
            int bought = EffectiveBuyCount(record, resetTypes.GetValueOrDefault(p.ShopID), now);
            if (p.ProductCount > 0 && bought + count > p.ProductCount)
            {
                return Fail(ErrorCode.FAILED_SHOP_BUY_REASON_BUY_COUNT_LIMIT);
            }

            if (p.PriceItemCount > 0)
            {
                costs[p.PriceItemID] = costs.GetValueOrDefault(p.PriceItemID) + (long)p.PriceItemCount * count;
            }
            plans[id].Roll(count, _rewards.Rng, rolled);
        }
        var gains = rolled.Stacks;

        var wallet = await Wallet.LoadAsync(_db, _ids, user, costs.Keys.Concat(gains.Keys), ct);
        var balance = wallet.Check(costs, gains);
        if (balance != ErrorCode.SUCCEED) return Fail(balance);
        var capacity = await _rewards.CheckCapacityAsync(userUid, rolled, ct);
        if (capacity != ErrorCode.SUCCEED) return Fail(capacity);

        // ---- 以上全部通过，开始落账 ----
        wallet.Apply(costs, gains);
        var instances = _rewards.CreateInstances(userUid, rolled);

        foreach (var (id, count) in wanted)
        {
            var p = products[id];
            if (!records.TryGetValue(id, out var record))
            {
                record = new ShopPurchase { UserUID = userUid, ProductTID = id };
                _db.ShopPurchases.Add(record);
                records[id] = record;
            }
            record.BuyCount = EffectiveBuyCount(record, resetTypes.GetValueOrDefault(p.ShopID), now) + count;
            record.TotalBuyCount += count;
            record.ShopTID = p.ShopID;
            record.LastBuyTime = now;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var res = new ShopProductPurchaseRes
        {
            ErrorCode = ErrorCode.SUCCEED,
            ShopBundle = new ShopBundle(),
            ConsumeBundle = new ConsumeBundle(),
            RewardBundle = new RewardBundle(),
        };
        wallet.WriteConsume(res.ConsumeBundle, costs);
        wallet.WriteReward(res.RewardBundle, gains);
        RewardService.AddInstances(res.RewardBundle, instances);
        foreach (var record in records.Values)
        {
            res.ShopBundle.UpdateProductList.Add(ToModel(record, record.BuyCount));
        }
        return res;
    }

    // ---------------- 购买计数下发 ----------------

    /// <summary>玩家的商店购买计数（已按各商店的重置周期归零），用于全量存档和 DataSync/ShopInfoRefresh。</summary>
    public async Task<ShopBundle> BuildShopBundleAsync(long userUid, CancellationToken ct = default)
    {
        var bundle = new ShopBundle();
        var records = await _db.ShopPurchases.AsNoTracking()
            .Where(x => x.UserUID == userUid)
            .OrderBy(x => x.ProductTID)
            .ToListAsync(ct);
        if (records.Count == 0) return bundle;

        var now = DateTime.UtcNow;
        var resetTypes = await GetShopResetTypesAsync(records.Select(r => r.ShopTID), ct);
        foreach (var record in records)
        {
            var model = ToModel(record, EffectiveBuyCount(record, resetTypes.GetValueOrDefault(record.ShopTID), now));
            bundle.ShopProductList.Add(model);
            bundle.ShopProductMap[model.ProductTID] = model;
        }
        return bundle;
    }

    // ---------------- 内部 ----------------

    private static ShopProductPurchaseRes Fail(ErrorCode code) => new() { ErrorCode = code };

    private static ShopProduct ToModel(ShopPurchase record, int buyCount) => new()
    {
        ShopTID = (uint)record.ShopTID,
        ProductTID = (uint)record.ProductTID,
        BuyCount = (uint)buyCount,
        TotalBuyCount = (uint)record.TotalBuyCount,
    };

    /// <summary>当前周期内已买次数：上次购买早于本周期起点则视为 0。</summary>
    private static int EffectiveBuyCount(ShopPurchase record, TResetType resetType, DateTime now)
    {
        if (record == null) return 0;
        return record.LastBuyTime < ResetSchedule.PeriodStart(resetType, now) ? 0 : record.BuyCount;
    }

    /// <summary>商店 ID → 重置周期（TShop.ResetType）。查不到的商店按不重置处理，限购只会更严不会更松。</summary>
    private async Task<Dictionary<int, TResetType>> GetShopResetTypesAsync(IEnumerable<int> shopIds, CancellationToken ct)
    {
        var map = new Dictionary<int, TResetType>();
        var rows = await _gm.GetTableRowsAsync("TShop", "ID", shopIds.Distinct().Select(id => (long)id).ToList(), ct);
        foreach (var row in rows)
        {
            if (Enum.TryParse<TResetType>(row.Value<string>("ResetType"), true, out var type))
            {
                map[row.Value<int>("ID")] = type;
            }
        }
        return map;
    }

    /// <summary>
    /// 每个商品买一份的发放计划（商品 ID → 计划）。
    /// 任一商品的奖励当前无法发放时返回 null（原因写日志）。
    /// </summary>
    private async Task<Dictionary<int, RewardPlan>> PlanRewardsAsync(
        IReadOnlyCollection<ShopProductConfig> products, CancellationToken ct)
    {
        var sources = new List<RewardSource>();
        foreach (var p in products)
        {
            switch (p.ProductType)
            {
                case "ITEM":
                    sources.Add(new RewardSource(p.ProductID, false, p.RewardID, p.RewardCount));
                    break;
                case "REWARD":
                    sources.Add(new RewardSource(p.ProductID, true, p.RewardID, p.RewardCount));
                    break;
                default: // CHARACTERCOSTUME 等
                    _log.LogWarning("商品 {ProductID} 暂不支持购买：商品类型 {Type} 尚未实现", p.ProductID, p.ProductType);
                    return null;
            }
        }
        return await _rewards.PlanAsync(sources, ct);
    }
}
