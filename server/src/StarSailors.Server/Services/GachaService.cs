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
/// 抽卡（Gacha/Use）和点数兑换（Gacha/PointUse）。
///
/// 配置来源：
///   - gm_gacha_banner：GM 后台可改的部分——开关、档期、单抽价格、次数上限、是否累计点数；
///   - gm_gacha_rate：各品质的概率和 UP 概率；
///   - gm_table_row：TGacha（奖池组、能单抽还是十连、给不给附赠道具）、TGachaReward（奖池）、
///     TGachaExchange（附赠道具数量、重复角色折算的碎片数量）、TGachaPointGoods（点数兑换品）、
///     TCharacter / TItem（品质和发放配置）。
///
/// 一抽的结果：
///   - 角色：没有就发角色；已经有了（包括同一次十连里先抽到的）就折算成该角色的碎片，
///     数量看 TGachaExchange，UP 角色用 OverLapPickupRewardCount，其余用 OverLapRewardCount；
///   - 记忆碎片：发一个实例（每抽到一次就是一个新实例，不折算）；
///   - 卡池的 IsGetDefaultItem=1 时，每一抽再按奖品的种类和品质附赠 GetDefaultItem × GetItemCount（因缘碎片）。
///
/// 每抽一次卡池点数 +1（只有配了兑换点数的卡池才累计），累计次数 +1。
/// 点数可以在卡池的兑换品组（TGacha.PointGoodsGroupID）里换东西：每个 UP 池是 1 个 3 星角色 + 它的 5 星记忆碎片，
/// 常驻池是 10 对。
///
/// ⚠ 没有官服抓包对照、按数值表和客户端类型定义推出来的部分：
///   - 响应里 RewardDetailMap 的排法（见 <see cref="BuildRewardDetails"/>）；
///   - 点数每抽 +1；
///   - 兑换价格：角色用 PityGachaPoint，记忆碎片用 PityGachaPoint2（见 <see cref="UsePointAsync"/>）；
///   - Gacha.PityCharacterCount / PityMemoryPieceCount 按“兑换过几次角色 / 记忆碎片”下发；
///   - 没有做“多少抽必出最高品质”的硬保底：数值表里只有点数兑换，没有硬保底的字段。
/// 还没做：卡池结束后剩余点数转成 2506（Gacha/PointMileageChange）、折扣抽（数值表里所有卡池的折扣都是 NONE）。
/// </summary>
public sealed class GachaService
{
    private const int FreeDiamond = (int)ConstTid.ITEM_CURRENCY_DIA;
    private const int PaidDiamond = (int)ConstTid.ITEM_CURRENCY_CASH_DIA;

    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly GmBridge _gm;
    private readonly RewardService _rewards;
    private readonly ILogger<GachaService> _log;

    public GachaService(GameDbContext db, IdGenerator ids, GmBridge gm, RewardService rewards, ILogger<GachaService> log)
    {
        _db = db;
        _ids = ids;
        _gm = gm;
        _rewards = rewards;
        _log = log;
    }

    // ---------------- 抽卡 ----------------

    /// <summary>
    /// 抽 1 次或 10 次，要么全部生效要么全部不生效。
    /// 校验顺序：参数 → 卡池存在/开启/档期 → 抽数与付费方式 → 奖池配置可发放 → 次数上限 → 余额 → 记忆碎片背包容量。
    /// </summary>
    public async Task<GachaUseRes> UseAsync(long userUid, GachaUseReq req, CancellationToken ct = default)
    {
        if (req == null || req.GachaTID == 0 || req.GachaTID > int.MaxValue
            || (req.GachaCount != 1 && req.GachaCount != GachaPool.TenCount)
            || req.UseItemAmount < 0 || req.FreeDiamondAmount < 0 || req.CashDiamondAmount < 0)
        {
            return Fail(ErrorCode.INVALID_PARAM);
        }
        int tid = (int)req.GachaTID;
        int count = req.GachaCount;

        var now = DateTime.UtcNow;
        var (banner, config, bannerError) = await LoadOpenBannerAsync(tid, now, ct);
        if (bannerError != ErrorCode.SUCCEED) return Fail(bannerError);

        // 这个卡池允许单抽、十连还是都可以
        string countType = config.Value<string>("GachaCountType");
        bool countAllowed = countType switch
        {
            "ALL" => true,
            "ONCE" => count == 1,
            "TENTH" => count == GachaPool.TenCount,
            _ => false,
        };
        if (!countAllowed) return Fail(ErrorCode.INVALID_PARAM);
        if (req.IsDiscount) return Fail(ErrorCode.GACHA_INVALID_DISCOUNT); // 折扣抽没有实现

        var costs = new Dictionary<int, long>();
        var priceError = ResolveCosts(banner, config, req, costs);
        if (priceError != ErrorCode.SUCCEED) return Fail(priceError);

        var (setup, setupError) = await LoadSetupAsync(tid, config, ct);
        if (setup == null) return Fail(setupError);
        if (count == GachaPool.TenCount && !setup.Pool.SupportsTen)
        {
            _log.LogWarning("卡池 {GachaTID} 不能十连：没有 TENTH 概率", tid);
            return Fail(ErrorCode.INVALID_TABLE_VALUE);
        }

        // 锁住玩家行：同一玩家的并发抽卡串行执行，避免余额和次数上限被重复使用
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var user = (await _db.Users
            .FromSqlInterpolated($"SELECT * FROM game_user WHERE \"UserUID\" = {userUid} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (user == null) return Fail(ErrorCode.NOT_FIND_USER);
        if (!user.IsCreated) return Fail(ErrorCode.REQUIRE_CREATE_CHARACTER);

        var state = await _db.GachaStates.FirstOrDefaultAsync(x => x.UserUID == userUid && x.GachaTID == tid, ct);
        int usedCount = state?.Count ?? 0;
        if (banner.MaxGachaCount > 0 && usedCount + count > banner.MaxGachaCount)
        {
            return Fail(ErrorCode.GACHA_INVALID_MAX_COUNT);
        }

        // ---- 掷骰。后面任何一步失败都不落库 ----
        var owned = (await _db.Characters.Where(c => c.UserUID == userUid).Select(c => c.TID).ToListAsync(ct)).ToHashSet();
        var rolled = new RolledRewards();
        var newCharacters = new List<GrantCharacter>();
        var pulls = new List<Pull>();
        foreach (var entry in setup.Pool.Roll(count, _rewards.Rng))
        {
            var pull = new Pull { Entry = entry };
            if (entry.Kind == GachaRewardKind.Character)
            {
                var character = setup.Characters[entry.Tid];
                if (owned.Add(entry.Tid))
                {
                    newCharacters.Add(character);
                }
                else
                {
                    var exchange = setup.Exchanges[(entry.Kind, entry.Quality)];
                    pull.PieceItemTid = character.PieceItemTid;
                    pull.PieceCount = entry.IsUp ? exchange.OverlapPickupCount : exchange.OverlapCount;
                    rolled.Add(setup.Stacks[pull.PieceItemTid], pull.PieceCount);
                }
            }
            else
            {
                rolled.Add(setup.MemoryPieces[entry.Tid], 1);
            }

            if (setup.GivesDefaultItem
                && setup.Exchanges.TryGetValue((entry.Kind, entry.Quality), out var bonus) && bonus.DefaultItemCount > 0)
            {
                pull.DefaultItemTid = bonus.DefaultItemTid;
                pull.DefaultItemCount = bonus.DefaultItemCount;
                rolled.Add(setup.Stacks[bonus.DefaultItemTid], bonus.DefaultItemCount);
            }
            pulls.Add(pull);
        }

        var wallet = await Wallet.LoadAsync(_db, _ids, user, costs.Keys.Concat(rolled.Stacks.Keys), ct);
        var balance = wallet.Check(costs, rolled.Stacks);
        if (balance != ErrorCode.SUCCEED) return Fail(balance);
        var capacity = await _rewards.CheckCapacityAsync(userUid, rolled, ct);
        if (capacity != ErrorCode.SUCCEED) return Fail(capacity);

        // ---- 以上全部通过，开始落账 ----
        wallet.Apply(costs, rolled.Stacks);
        var instances = _rewards.CreateInstances(userUid, rolled);
        var characters = newCharacters.Select(c => _rewards.CreateCharacter(userUid, c)).ToList();

        if (state == null)
        {
            state = new GachaState { UserUID = userUid, GachaTID = tid };
            _db.GachaStates.Add(state);
        }
        state.Count = usedCount + count;
        if (banner.PityGachaPoint > 0) state.Point += count;
        state.UpdateTime = now;

        for (int i = 0; i < pulls.Count; i++)
        {
            _db.GachaHistories.Add(new GachaHistory
            {
                UserUID = userUid,
                GachaTID = tid,
                RewardTID = pulls[i].Entry.Tid,
                RewardQuality = pulls[i].Entry.Quality,
                PityCount = usedCount + i + 1, // 这是玩家在这个卡池的第几抽
                CreateTime = now,
            });
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var res = new GachaUseRes
        {
            ErrorCode = ErrorCode.SUCCEED,
            ConsumeBundle = new ConsumeBundle(),
            RewardBundle = new RewardBundle(),
            Gacha = ToModel(banner, state),
            RewardDetailMap = BuildRewardDetails(pulls),
        };
        wallet.WriteConsume(res.ConsumeBundle, costs);
        wallet.WriteReward(res.RewardBundle, rolled.Stacks);
        RewardService.AddInstances(res.RewardBundle, instances);
        RewardService.AddCharacters(res.RewardBundle, characters);
        return res;
    }

    // ---------------- 点数兑换 ----------------

    /// <summary>
    /// 用卡池点数换一个兑换品（Gacha/PointUse）。换什么只看请求里的 PointGoodsTID
    /// （它必须在这个卡池的兑换品组里），请求里另外带的 CharacterID / ItemID 不参与判断。
    ///
    /// - 价格：角色 = PityGachaPoint（UP 池 100，常驻池 150），记忆碎片 = PityGachaPoint2（150）。
    ///   ⚠ 哪个价格对应哪种兑换品是推定：数值表只给了两个数，客户端按 (CharacterID, ItemID) 取价格
    ///   （GachaInformation.GetExchangePrice），而客户端各处都是“角色在前、记忆碎片在后”
    ///   （PityCharacterCount / PityMemoryPieceCount、GachaPointGoodsPair{character, memoryPiece}）。
    /// - 角色：没有就发角色；已经有了就和抽到重复角色一样折算成碎片（这个角色在本卡池是 UP 就按 UP 的数量）。
    /// - 记忆碎片：发一个实例。
    /// - 点数不够返回 NOT_ENOUGH_GACHA_POINT；卡池关闭或过了档期不能兑换。
    /// 兑换不算抽卡：不加累计次数、不附赠道具、不写抽卡记录。
    /// </summary>
    public async Task<GachaPointUseRes> UsePointAsync(long userUid, GachaPointUseReq req, CancellationToken ct = default)
    {
        static GachaPointUseRes Fail(ErrorCode code) => new() { ErrorCode = code };
        GachaPointUseRes Reject(ErrorCode code, string reason)
        {
            _log.LogWarning("卡池 {GachaTID} 的兑换品 {GoodsTID} 暂时不能兑换：{Reason}", req.GachaTID, req.PointGoodsTID, reason);
            return Fail(code);
        }

        if (req == null || req.GachaTID == 0 || req.GachaTID > int.MaxValue || req.PointGoodsTID == 0)
        {
            return Fail(ErrorCode.INVALID_PARAM);
        }
        int tid = (int)req.GachaTID;

        var now = DateTime.UtcNow;
        var (banner, config, bannerError) = await LoadOpenBannerAsync(tid, now, ct);
        if (bannerError != ErrorCode.SUCCEED) return Fail(bannerError);

        long goodsGroup = config.Value<long>("PointGoodsGroupID");
        if (goodsGroup <= 0) return Fail(ErrorCode.INVALID_CONDITION); // 这个卡池没有点数兑换
        var goods = (await _gm.GetTableRowsAsync("TGachaPointGoods", "ID", new[] { (long)req.PointGoodsTID }, ct))
            .FirstOrDefault(g => g.Value<long>("GroupID") == goodsGroup);
        if (goods == null) return Fail(ErrorCode.NOT_FIND_TABLE_DATA);

        int characterTid = goods.Value<int>("CharacterID");
        int itemTid = goods.Value<int>("ItemID");
        if ((characterTid > 0) == (itemTid > 0)) return Reject(ErrorCode.INVALID_TABLE_VALUE, "兑换品既不是角色也不是道具，或两者都是");
        if (goods.Value<int>("GetCount") != 1) return Reject(ErrorCode.INVALID_TABLE_VALUE, "兑换品的 GetCount≠1，含义未确认");

        int price = characterTid > 0 ? banner.PityGachaPoint : config.Value<int>("PityGachaPoint2");
        if (price <= 0) return Reject(ErrorCode.INVALID_TABLE_VALUE, "没有配置兑换价格");

        // ---- 发放配置，进事务之前读好 ----
        GrantCharacter character = null;
        GrantItem memoryPiece = null;
        GrantItem pieceItem = null; // 已有该角色时折算成的碎片；null = 折算不了
        long pieceCount = 0;
        if (characterTid > 0)
        {
            var errors = new Dictionary<int, string>();
            var characters = await _rewards.LoadCharactersAsync(new[] { characterTid }, errors, ct);
            if (!characters.TryGetValue(characterTid, out character)) return Reject(ErrorCode.INVALID_TABLE_VALUE, errors.Values.FirstOrDefault());

            var exchange = (await _gm.GetAllTableRowsAsync("TGachaExchange", ct)).FirstOrDefault(r =>
                r.Value<int>("IsCharacter") == 1 && r.Value<int>("QualityTypeValue") == character.QualityValue);
            if (exchange != null && exchange.Value<int>("IsOverLapReward") == 1 && character.PieceItemTid > 0)
            {
                bool isUp = long.TryParse(config.Value<string>("RewardID"), out long rewardGroup)
                    && (await _gm.GetTableRowsAsync("TGachaReward", "GroupID", new[] { rewardGroup }, ct)).Any(r =>
                        r.Value<int>("CharacterID") == characterTid
                        && (r.Value<int>("IsPickup") == 1 || r.Value<int>("IsSubPickup") == 1));
                pieceCount = exchange.Value<long>(isUp ? "OverLapPickupRewardCount" : "OverLapRewardCount");
                var catalog = await _rewards.LoadItemsAsync(new[] { character.PieceItemTid }, ct);
                if (pieceCount > 0 && catalog.TryGet(character.PieceItemTid, out var piece, out _) && piece.Kind == GrantKind.Stack)
                {
                    pieceItem = piece;
                }
            }
        }
        else
        {
            var catalog = await _rewards.LoadItemsAsync(new[] { itemTid }, ct);
            if (!catalog.TryGet(itemTid, out memoryPiece, out string itemError)) return Reject(ErrorCode.FAILED_CREATE_ITEM, itemError);
            if (memoryPiece.Kind != GrantKind.MemoryPiece) return Reject(ErrorCode.INVALID_TABLE_VALUE, $"兑换品道具 {itemTid} 不是记忆碎片");
        }

        // 锁住玩家行：同一玩家并发兑换时点数不会被花两次
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var user = (await _db.Users
            .FromSqlInterpolated($"SELECT * FROM game_user WHERE \"UserUID\" = {userUid} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (user == null) return Fail(ErrorCode.NOT_FIND_USER);
        if (!user.IsCreated) return Fail(ErrorCode.REQUIRE_CREATE_CHARACTER);

        var state = await _db.GachaStates.FirstOrDefaultAsync(x => x.UserUID == userUid && x.GachaTID == tid, ct);
        if (state == null || state.Point < price) return Fail(ErrorCode.NOT_ENOUGH_GACHA_POINT);

        var rolled = new RolledRewards();
        GrantCharacter newCharacter = null;
        if (character != null)
        {
            bool owned = await _db.Characters.AnyAsync(c => c.UserUID == userUid && c.TID == characterTid, ct);
            if (!owned) newCharacter = character;
            else if (pieceItem == null) return Fail(ErrorCode.ALREADY_GET_CHARACTER);
            else rolled.Add(pieceItem, pieceCount);
        }
        else
        {
            rolled.Add(memoryPiece, 1);
        }

        var noCosts = new Dictionary<int, long>();
        var wallet = await Wallet.LoadAsync(_db, _ids, user, rolled.Stacks.Keys, ct);
        var balance = wallet.Check(noCosts, rolled.Stacks);
        if (balance != ErrorCode.SUCCEED) return Fail(balance);
        var capacity = await _rewards.CheckCapacityAsync(userUid, rolled, ct);
        if (capacity != ErrorCode.SUCCEED) return Fail(capacity);

        // ---- 以上全部通过，开始落账 ----
        wallet.Apply(noCosts, rolled.Stacks);
        var instances = _rewards.CreateInstances(userUid, rolled);
        var characterRows = new List<PlayerCharacter>();
        if (newCharacter != null) characterRows.Add(_rewards.CreateCharacter(userUid, newCharacter));

        state.Point -= price;
        if (character != null) state.ExchangeCharacterCount++;
        else state.ExchangeMemoryPieceCount++;
        state.UpdateTime = now;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var res = new GachaPointUseRes
        {
            ErrorCode = ErrorCode.SUCCEED,
            ConsumeBundle = new ConsumeBundle(),
            RewardBundle = new RewardBundle(),
            Gacha = ToModel(banner, state),
        };
        res.ConsumeBundle.GachaPoints.Add(new ConsumeGachaPoint
        {
            GachaUID = (ulong)IdGenerator.GachaUid(tid),
            GachaTID = (uint)tid,
            CharacterID = (uint)characterTid,
            ItemID = (uint)itemTid,
            Amount = price,
        });
        wallet.WriteReward(res.RewardBundle, rolled.Stacks);
        RewardService.AddInstances(res.RewardBundle, instances);
        RewardService.AddCharacters(res.RewardBundle, characterRows);
        return res;
    }

    // ---------------- 卡池状态下发 ----------------

    /// <summary>当前开放的卡池和玩家在各卡池的点数、累计次数，用于全量存档（key 是卡池 UID）。</summary>
    public async Task<Dictionary<ulong, Gacha>> BuildGachaMapAsync(long userUid, CancellationToken ct = default)
    {
        var map = new Dictionary<ulong, Gacha>();
        var banners = await _gm.GetGachaBannersAsync(null, ct);
        if (banners.Count == 0) return map;

        var states = await _db.GachaStates.AsNoTracking()
            .Where(x => x.UserUID == userUid)
            .ToDictionaryAsync(x => x.GachaTID, ct);
        var now = DateTime.UtcNow;
        foreach (var banner in banners)
        {
            if (!banner.IsEnabled) continue;
            if (banner.StartAt.HasValue && now < banner.StartAt.Value) continue;
            if (banner.EndAt.HasValue && now >= banner.EndAt.Value) continue;
            var model = ToModel(banner, states.GetValueOrDefault(banner.GachaTID));
            map[model.GachaUID] = model;
        }
        return map;
    }

    // ---------------- 内部 ----------------

    /// <summary>一抽的结果。</summary>
    private sealed class Pull
    {
        public GachaPoolEntry Entry;

        /// <summary>重复角色折算成的碎片；不是重复角色时数量为 0。</summary>
        public int PieceItemTid;
        public long PieceCount;

        /// <summary>这一抽附赠的道具；没有时数量为 0。</summary>
        public int DefaultItemTid;
        public long DefaultItemCount;
    }

    /// <summary>TGachaExchange 的一行：某种奖品某个品质的附赠道具和重复折算数量。</summary>
    private sealed record Exchange(
        int DefaultItemTid, long DefaultItemCount, bool HasOverlapReward, long OverlapCount, long OverlapPickupCount);

    /// <summary>一个卡池抽卡要用到的全部配置，进事务之前读好。</summary>
    private sealed class Setup
    {
        public GachaPool Pool;
        public bool GivesDefaultItem;
        public Dictionary<int, GrantCharacter> Characters;
        public Dictionary<int, GrantItem> MemoryPieces = new();
        public Dictionary<int, GrantItem> Stacks = new();
        public Dictionary<(GachaRewardKind, int), Exchange> Exchanges = new();
    }

    private static GachaUseRes Fail(ErrorCode code) => new() { ErrorCode = code };

    /// <summary>
    /// 取一个现在能用的卡池：GM 表里存在、已开启、在档期内，并且数值表里有它。
    /// 返回 (GM 配置, TGacha 行, 错误码)；错误码不是 SUCCEED 时前两项为 null。
    /// </summary>
    private async Task<(GachaBannerConfig, JObject, ErrorCode)> LoadOpenBannerAsync(int gachaTid, DateTime now, CancellationToken ct)
    {
        var banner = (await _gm.GetGachaBannersAsync(gachaTid, ct)).FirstOrDefault();
        if (banner == null || !banner.IsEnabled) return (null, null, ErrorCode.NOT_FIND_GACHA);
        if (banner.StartAt.HasValue && now < banner.StartAt.Value) return (null, null, ErrorCode.NOT_OPEN_PERIOD_CONTENTS);
        if (banner.EndAt.HasValue && now >= banner.EndAt.Value) return (null, null, ErrorCode.GACHA_PERIOD_EXPIRE);

        var config = (await _gm.GetTableRowsAsync("TGacha", "ID", new[] { (long)gachaTid }, ct)).FirstOrDefault();
        if (config == null) return (null, null, ErrorCode.NOT_FIND_TABLE_DATA);
        return (banner, config, ErrorCode.SUCCEED);
    }

    private static Gacha ToModel(GachaBannerConfig banner, GachaState state) => new()
    {
        GachaUID = (ulong)IdGenerator.GachaUid(banner.GachaTID),
        TID = (uint)banner.GachaTID,
        StartTicks = banner.StartAt?.Ticks,
        EndTicks = banner.EndAt?.Ticks,
        Point = state?.Point ?? 0,
        Count = (uint)(state?.Count ?? 0),
        PityCharacterCount = (uint)(state?.ExchangeCharacterCount ?? 0),
        PityMemoryPieceCount = (uint)(state?.ExchangeMemoryPieceCount ?? 0),
    };

    /// <summary>
    /// 核对客户端报上来的付费方式并算出要扣什么：每一抽要么付道具要么付钻石，可以混着付，
    /// 加起来必须正好是这次的抽数。扣哪个道具以卡池配置为准，不看请求里的 ItemUID。
    /// 付费钻石（2000）目前没有任何获得途径，报了就会因余额不足被拒。
    /// </summary>
    private ErrorCode ResolveCosts(GachaBannerConfig banner, JObject config, GachaUseReq req, Dictionary<int, long> costs)
    {
        int itemPrice = banner.UseItemTID > 0 ? banner.UseItemCount : 0;
        int diamondPrice = banner.UseCurrencyType == "ALL" ? banner.UseDiamondCount : 0;
        if (itemPrice < 0 || diamondPrice < 0) return ErrorCode.INVALID_TABLE_VALUE;
        long diamonds = (long)req.FreeDiamondAmount + req.CashDiamondAmount;

        if (itemPrice == 0 && diamondPrice == 0)
        {
            // 只有数值表里明确标了不收费的卡池（新手池）才能免费抽；
            // 其它卡池的价格被改成 0 多半是误操作，拒绝，免得变成无限免费抽。
            if (config.Value<string>("GachaUseCurrencyType") != "NONE")
            {
                _log.LogWarning("卡池 {GachaTID} 没有配置价格，但它不是免费卡池，拒绝抽卡", banner.GachaTID);
                return ErrorCode.INVALID_TABLE_VALUE;
            }
            return req.UseItemAmount == 0 && diamonds == 0 ? ErrorCode.SUCCEED : ErrorCode.INVALID_PARAM;
        }

        if (req.UseItemAmount > 0 && (itemPrice == 0 || req.UseItemAmount % itemPrice != 0)) return ErrorCode.INVALID_PARAM;
        if (diamonds > 0 && (diamondPrice == 0 || diamonds % diamondPrice != 0)) return ErrorCode.INVALID_PARAM;
        long paidPulls = (itemPrice > 0 ? req.UseItemAmount / itemPrice : 0) + (diamondPrice > 0 ? diamonds / diamondPrice : 0);
        if (paidPulls != req.GachaCount) return ErrorCode.INVALID_PARAM;

        if (req.UseItemAmount > 0) costs[banner.UseItemTID] = req.UseItemAmount;
        if (req.FreeDiamondAmount > 0) costs[FreeDiamond] = costs.GetValueOrDefault(FreeDiamond) + req.FreeDiamondAmount;
        if (req.CashDiamondAmount > 0) costs[PaidDiamond] = costs.GetValueOrDefault(PaidDiamond) + req.CashDiamondAmount;
        return ErrorCode.SUCCEED;
    }

    /// <summary>
    /// 读入卡池的奖池、概率和发放配置，并确认每个可能抽到的结果都发得出去
    /// （包括重复角色折算的碎片和附赠道具），保证扣费之后不会出现发不出的奖品。
    /// 配置有问题时返回 (null, 错误码)，原因写日志。
    /// </summary>
    private async Task<(Setup, ErrorCode)> LoadSetupAsync(int gachaTid, JObject config, CancellationToken ct)
    {
        (Setup, ErrorCode) Reject(ErrorCode code, string reason)
        {
            _log.LogWarning("卡池 {GachaTID} 暂时不能抽：{Reason}", gachaTid, reason);
            return (null, code);
        }

        // ---- 奖池 ----
        if (!long.TryParse(config.Value<string>("RewardID"), out long rewardGroup) || rewardGroup <= 0)
        {
            return Reject(ErrorCode.INVALID_TABLE_VALUE, "TGacha.RewardID 不是有效的奖池组");
        }
        var rewardRows = await _gm.GetTableRowsAsync("TGachaReward", "GroupID", new[] { rewardGroup }, ct);
        if (rewardRows.Count == 0) return Reject(ErrorCode.NOT_FIND_GACHA_REWARD, $"奖池组 {rewardGroup} 不在 TGachaReward 中");

        foreach (var row in rewardRows)
        {
            bool isCharacter = row.Value<int>("CharacterID") > 0;
            bool isItem = row.Value<int>("ItemID") > 0;
            if (isCharacter == isItem) return Reject(ErrorCode.INVALID_TABLE_VALUE, $"奖品 {row.Value<string>("ID")} 既不是角色也不是道具，或两者都是");
            if (row.Value<int>("GetCount") != 1) return Reject(ErrorCode.INVALID_TABLE_VALUE, $"奖品 {row.Value<string>("ID")} 的 GetCount≠1，含义未确认");
        }

        var characterErrors = new Dictionary<int, string>();
        var characters = await _rewards.LoadCharactersAsync(
            rewardRows.Select(r => r.Value<int>("CharacterID")), characterErrors, ct);
        if (characterErrors.Count > 0) return Reject(ErrorCode.INVALID_TABLE_VALUE, characterErrors.Values.First());

        // ---- 附赠道具 / 重复折算 ----
        var setup = new Setup
        {
            Characters = characters,
            GivesDefaultItem = config.Value<int>("IsGetDefaultItem") == 1,
        };
        foreach (var row in await _gm.GetAllTableRowsAsync("TGachaExchange", ct))
        {
            GachaRewardKind kind;
            if (row.Value<int>("IsCharacter") == 1) kind = GachaRewardKind.Character;
            else if (row.Value<int>("IsMemoryPiece") == 1) kind = GachaRewardKind.MemoryPiece;
            else continue;
            setup.Exchanges[(kind, row.Value<int>("QualityTypeValue"))] = new Exchange(
                row.Value<int>("GetDefaultItem"),
                row.Value<long>("GetItemCount"),
                row.Value<int>("IsOverLapReward") == 1,
                row.Value<long>("OverLapRewardCount"),
                row.Value<long>("OverLapPickupRewardCount"));
        }

        // ---- 道具配置：奖池里的记忆碎片、角色碎片、附赠道具 ----
        var catalog = await _rewards.LoadItemsAsync(
            rewardRows.Select(r => r.Value<int>("ItemID"))
                .Concat(characters.Values.Select(c => c.PieceItemTid))
                .Concat(setup.Exchanges.Values.Select(e => e.DefaultItemTid)), ct);

        var entries = new List<GachaPoolEntry>();
        foreach (var row in rewardRows)
        {
            long rewardId = row.Value<long>("ID");
            bool isPickup = row.Value<int>("IsPickup") == 1;
            bool isSubPickup = row.Value<int>("IsSubPickup") == 1;
            int characterTid = row.Value<int>("CharacterID");
            if (characterTid > 0)
            {
                entries.Add(new GachaPoolEntry(
                    rewardId, GachaRewardKind.Character, characterTid, characters[characterTid].QualityValue, isPickup, isSubPickup));
                continue;
            }

            int itemTid = row.Value<int>("ItemID");
            if (!catalog.TryGet(itemTid, out var item, out string itemError)) return Reject(ErrorCode.FAILED_CREATE_ITEM, itemError);
            if (item.Kind != GrantKind.MemoryPiece) return Reject(ErrorCode.INVALID_TABLE_VALUE, $"奖品道具 {itemTid} 不是记忆碎片，抽卡只支持角色和记忆碎片");
            setup.MemoryPieces[itemTid] = item;
            entries.Add(new GachaPoolEntry(
                rewardId, GachaRewardKind.MemoryPiece, itemTid, item.QualityValue, isPickup, isSubPickup));
        }

        // ---- 概率 ----
        var once = new List<GachaRateSlot>();
        var tenth = new List<GachaRateSlot>();
        foreach (var rate in await _gm.GetGachaRateRowsAsync(gachaTid, ct))
        {
            GachaRewardKind kind;
            switch (rate.RewardType)
            {
                case "CHARACTER": kind = GachaRewardKind.Character; break;
                case "MEMORYPIECE": kind = GachaRewardKind.MemoryPiece; break;
                default: return Reject(ErrorCode.INVALID_TABLE_VALUE, $"概率表里有不认识的奖品种类 {rate.RewardType}");
            }
            var slot = new GachaRateSlot(kind, rate.QualityValue, rate.Rate, rate.PickUpRate);
            switch (rate.CountType)
            {
                case "ONCE": once.Add(slot); break;
                case "TENTH": tenth.Add(slot); break;
                default: return Reject(ErrorCode.INVALID_TABLE_VALUE, $"概率表里有不认识的抽数类型 {rate.CountType}");
            }
        }
        setup.Pool = GachaPool.Create(entries, once, tenth, out string poolError);
        if (setup.Pool == null) return Reject(ErrorCode.INVALID_TABLE_VALUE, poolError);

        // ---- 每个可能抽到的结果都要发得出去 ----
        foreach (var entry in setup.Pool.Entries)
        {
            setup.Exchanges.TryGetValue((entry.Kind, entry.Quality), out var exchange);

            if (entry.Kind == GachaRewardKind.Character)
            {
                // 抽到已有的角色时要折算成碎片
                int pieceTid = characters[entry.Tid].PieceItemTid;
                long pieceCount = exchange == null ? 0 : entry.IsUp ? exchange.OverlapPickupCount : exchange.OverlapCount;
                if (exchange == null || !exchange.HasOverlapReward || pieceCount <= 0 || pieceTid <= 0)
                {
                    return Reject(ErrorCode.INVALID_TABLE_VALUE, $"角色 {entry.Tid}（品质 {entry.Quality}）重复获得时没有可折算的碎片");
                }
                string error = AddStack(setup, catalog, pieceTid);
                if (error != null) return Reject(ErrorCode.FAILED_CREATE_ITEM, error);
            }

            if (setup.GivesDefaultItem && exchange != null && exchange.DefaultItemCount > 0)
            {
                string error = AddStack(setup, catalog, exchange.DefaultItemTid);
                if (error != null) return Reject(ErrorCode.FAILED_CREATE_ITEM, error);
            }
        }
        return (setup, ErrorCode.SUCCEED);
    }

    /// <summary>登记一个要按数量发的道具；它发不了（或不是加数量的道具）时返回原因。</summary>
    private static string AddStack(Setup setup, GrantCatalog catalog, int itemTid)
    {
        if (setup.Stacks.ContainsKey(itemTid)) return null;
        if (!catalog.TryGet(itemTid, out var item, out string error)) return error;
        if (item.Kind != GrantKind.Stack) return $"道具 {itemTid} 不是按数量发放的道具";
        setup.Stacks[itemTid] = item;
        return null;
    }

    /// <summary>
    /// 抽卡结果明细（客户端用它排结果画面）。
    ///
    /// ⚠ 排法是推定，没有官服抓包对照。依据只有客户端的类型定义：明细有 ItemTID / CharTID / Amount 和
    /// IsDefaultItem / IsCharPieceExchangeItem 两个标记；客户端的结果项同时记着“角色”和“折算道具 ID”。
    /// 现在的排法：
    ///   - key 0 ~ n-1：按抽出的顺序每抽一条。角色填 CharTID，记忆碎片填 ItemTID，数量 1；
    ///     重复角色在同一条里再填上折算的碎片（ItemTID + Amount）并标 IsCharPieceExchangeItem；
    ///   - 之后每个附赠道具一条，标 IsDefaultItem。
    /// 接上真实客户端后如果结果画面不对，只需要改这里。
    /// </summary>
    private static Dictionary<int, GachaRewardDetail> BuildRewardDetails(List<Pull> pulls)
    {
        var map = new Dictionary<int, GachaRewardDetail>();
        foreach (var pull in pulls)
        {
            var detail = new GachaRewardDetail { Amount = 1 };
            if (pull.Entry.Kind == GachaRewardKind.Character)
            {
                detail.CharTID = (uint)pull.Entry.Tid;
                if (pull.PieceCount > 0)
                {
                    detail.ItemTID = (uint)pull.PieceItemTid;
                    detail.Amount = (int)pull.PieceCount;
                    detail.IsCharPieceExchangeItem = true;
                }
            }
            else
            {
                detail.ItemTID = (uint)pull.Entry.Tid;
            }
            map[map.Count] = detail;
        }
        foreach (var pull in pulls.Where(p => p.DefaultItemCount > 0))
        {
            map[map.Count] = new GachaRewardDetail
            {
                ItemTID = (uint)pull.DefaultItemTid,
                Amount = (int)pull.DefaultItemCount,
                IsDefaultItem = true,
            };
        }
        return map;
    }
}
