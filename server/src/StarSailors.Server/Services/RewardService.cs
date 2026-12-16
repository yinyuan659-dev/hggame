using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Shared.Constants;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;

namespace StarSailors.Server.Services;

/// <summary>道具的发放方式。</summary>
public enum GrantKind
{
    /// <summary>加数量：金币/钻石/现金在 game_user 的列上，其余在 inventory（Kind=ITEM，每个 TID 一行）。</summary>
    Stack,
    /// <summary>记忆碎片实例。</summary>
    MemoryPiece,
    /// <summary>防具实例。</summary>
    Equipment,
    /// <summary>神器实例。</summary>
    Artifact,
}

/// <summary>带权重的候选值（权重之间只比大小，不要求总和）。</summary>
public readonly record struct Weighted(long Value, int Weight);

/// <summary>
/// 一个可发放道具的配置快照。发放前从数值表读好，事务里不再查配置。
/// </summary>
public sealed class GrantItem
{
    public int ItemTid { get; init; }
    public GrantKind Kind { get; init; }

    /// <summary>实例对应的配置行 ID：TMemoryPiece / TArmor / TArtifact 的 ID（客户端实例上的 TID 字段）。</summary>
    public long ConfigTid { get; init; }

    /// <summary>TItem.QualityValue：道具品质（记忆碎片是稀有度 3~5）。</summary>
    public int QualityValue { get; init; }

    /// <summary>TItem.IsDefaultLock：实例生成时是否默认上锁。</summary>
    public bool DefaultLock { get; init; }

    /// <summary>记忆碎片：未突破时就有的技能（TSkill ID）。</summary>
    public IReadOnlyList<long> SkillTids { get; init; } = Array.Empty<long>();

    /// <summary>防具：主属性候选（TArmorStat ID），生成时按权重取一个。</summary>
    public IReadOnlyList<Weighted> MainStats { get; init; } = Array.Empty<Weighted>();

    /// <summary>神器：每个技能（TSkill ID）及其等级候选，生成时各自按权重取等级。</summary>
    public IReadOnlyList<(long SkillTid, IReadOnlyList<Weighted> Levels)> ArtifactSkills { get; init; }
        = Array.Empty<(long, IReadOnlyList<Weighted>)>();
}

/// <summary>道具 TID → 发放配置；发不了的道具记原因。</summary>
public sealed class GrantCatalog
{
    private readonly Dictionary<int, GrantItem> _items = new();
    private readonly Dictionary<int, string> _errors = new();

    internal void Set(int tid, GrantItem item, string error)
    {
        if (item != null) _items[tid] = item;
        else _errors[tid] = error;
    }

    public bool TryGet(int tid, out GrantItem item, out string error)
    {
        error = null;
        if (_items.TryGetValue(tid, out item)) return true;
        error = _errors.GetValueOrDefault(tid) ?? $"道具 {tid} 不在 TItem 中";
        return false;
    }
}

/// <summary>一个可发放角色的配置快照（TCharacter + TSkill）。</summary>
public sealed class GrantCharacter
{
    public int Tid { get; init; }

    /// <summary>TCharacter.CharacterType：HERO（主角）/ COWORKER（伙伴）。</summary>
    public string CharacterType { get; init; } = "";

    /// <summary>TCharacter.QualityValue：角色的初始品质（伙伴是 GRADE 2/3，主角是 TIER 1~3，1 是初始职业）。</summary>
    public int QualityValue { get; init; }

    /// <summary>TCharacter.AcquireLevel：获得时的等级。</summary>
    public int Level { get; init; }

    /// <summary>TCharacter.CharacterPieceID：重复获得时折算成的角色碎片道具；0 = 没有。</summary>
    public int PieceItemTid { get; init; }

    /// <summary>初始品质下已解锁的技能（TSkill ID）。</summary>
    public IReadOnlyList<long> SkillTids { get; init; } = Array.Empty<long>();
}

/// <summary>奖励来源：一个道具，或一个奖励组（TReward.GroupID）。Key 由调用方定义（商店里是商品 ID）。</summary>
public readonly record struct RewardSource(int Key, bool IsRewardGroup, int Id, long Count);

/// <summary>一个奖励来源展开后的发放计划：若干次“抽取”，固定奖励的抽取只有一个选项。</summary>
public sealed class RewardPlan
{
    internal sealed record Option(GrantItem Item, long Count, int Weight);
    internal sealed record Draw(IReadOnlyList<Option> Options, long Times);

    internal List<Draw> Draws { get; } = new();

    /// <summary>把这份奖励发 <paramref name="units"/> 份的结果累加到 <paramref name="into"/>（随机部分在这里掷骰）。</summary>
    public void Roll(long units, Random rng, RolledRewards into)
    {
        foreach (var draw in Draws)
        {
            long times = draw.Times * units;
            if (draw.Options.Count == 1)
            {
                into.Add(draw.Options[0].Item, draw.Options[0].Count * times);
                continue;
            }
            var weights = draw.Options.Select(o => new Weighted(0, o.Weight)).ToList();
            for (long i = 0; i < times; i++)
            {
                var picked = draw.Options[RewardService.PickIndex(weights, rng)];
                into.Add(picked.Item, picked.Count);
            }
        }
    }
}

/// <summary>掷骰后的发放清单。</summary>
public sealed class RolledRewards
{
    /// <summary>加数量的道具：TID → 数量。</summary>
    public Dictionary<int, long> Stacks { get; } = new();

    /// <summary>要生成的实例：道具配置 → 个数。</summary>
    public Dictionary<GrantItem, long> Instances { get; } = new();

    internal void Add(GrantItem item, long count)
    {
        if (item.Kind == GrantKind.Stack)
        {
            Stacks[item.ItemTid] = Stacks.GetValueOrDefault(item.ItemTid) + count;
        }
        else
        {
            Instances[item] = Instances.GetValueOrDefault(item) + count;
        }
    }
}

/// <summary>
/// 奖励发放：把“道具 / 奖励组”展开成发放计划，并生成记忆碎片、防具、神器实例和角色。
/// 商店购买、抽卡在用；关卡掉落等发奖也应走这里。
///
/// 配置来源（gm_table_row）：TItem、TReward、TRewardPrize、TMemoryPiece、TArmor、TArmorStat、
/// TArtifact、TArtifactSkillLevel、TSkill、TCharacter。
///
/// 实例存在 inventory 表：Kind 区分种类，TID 是道具 ID，Level/Exp/IsLock/EquipCharUID 用同名列，
/// 其余字段（配置 TID、属性、技能）以客户端模型的属性名存在 ExtraJson 里，读出时直接填回模型。
///
/// ⚠ 实例的初始形态是根据数值表和客户端类型定义推出来的，没有官服抓包对照：
///   - 记忆碎片：1 级、未突破，带基础技能和属性技能（各 1 级）；突破技能（UnlockUncapValue>0）先不带。
///   - 防具：1 级，只有一条主属性（按 TArmorStat.ArmorStatChanceRate 在主属性组里取），没有副属性
///     （所有 TArmor.ArmorSubStatGID 都是 0，副属性只在 TArmorEnchant 的附魔里出现）。
///   - 神器：增益、减益技能各一个，等级按 TArtifactSkillLevel 的权重取。
///   - 角色：等级取 TCharacter.AcquireLevel，品质取 TCharacter.QualityValue，带当前品质已解锁的技能（各 1 级）。
/// 无法确定怎么发的奖励一律返回“不支持”，由调用方拒绝，不做猜测性的发放。
/// </summary>
public sealed class RewardService
{
    /// <summary>
    /// 每个玩家每种实例（记忆碎片 / 防具 / 神器）的持有上限。
    /// 官服的背包容量没有在数值表里找到，这是服务器自定的保护值，防止无限购买把存档撑爆。
    /// </summary>
    public const int MaxInstancesPerKind = 1000;

    /// <summary>随机奖励组买一份最多抽几次（防止配置错误导致超长循环）。</summary>
    private const int MaxRandomDrawsPerUnit = 100;

    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly GmBridge _gm;
    private readonly ILogger<RewardService> _log;

    public RewardService(GameDbContext db, IdGenerator ids, GmBridge gm, ILogger<RewardService> log)
    {
        _db = db;
        _ids = ids;
        _gm = gm;
        _log = log;
    }

    /// <summary>随机源。测试里可以换成固定种子。</summary>
    public Random Rng { get; set; } = Random.Shared;

    // ---------------- 展开成发放计划 ----------------

    /// <summary>
    /// 把每个奖励来源展开成发放计划（Key → 计划）。
    /// 只要有一个来源当前发不了（配置缺失、类型未实现），就返回 null，原因写日志。
    /// 随机奖励组里的每个候选奖品都必须能发，保证扣费之后不会出现发不出的结果。
    /// </summary>
    public async Task<Dictionary<int, RewardPlan>> PlanAsync(
        IReadOnlyCollection<RewardSource> sources, CancellationToken ct = default)
    {
        var groupIds = sources.Where(s => s.IsRewardGroup).Select(s => (long)s.Id).Distinct().ToList();
        var rewardRows = await _gm.GetTableRowsAsync("TReward", "GroupID", groupIds, ct);
        var prizeRows = await _gm.GetTableRowsAsync(
            "TRewardPrize", "GroupID", rewardRows.Select(r => r.Value<long>("RewardPrizeID")).Distinct().ToList(), ct);

        var itemIds = sources.Where(s => !s.IsRewardGroup).Select(s => (long)s.Id)
            .Concat(prizeRows.Select(p => p.Value<long>("ItemID")))
            .Where(id => id > 0).Distinct().ToList();
        var catalog = await LoadCatalogAsync(itemIds, ct);

        var plans = new Dictionary<int, RewardPlan>();
        foreach (var source in sources)
        {
            var plan = new RewardPlan();
            string error = source.Count <= 0 ? "奖励数量不是正数"
                : source.IsRewardGroup ? BuildGroupPlan(source, rewardRows, prizeRows, catalog, plan)
                : BuildItemPlan(source, catalog, plan);
            if (error != null)
            {
                _log.LogWarning("奖励来源 {Key}（{Type} {Id}）暂不支持发放：{Reason}",
                    source.Key, source.IsRewardGroup ? "奖励组" : "道具", source.Id, error);
                return null;
            }
            plans[source.Key] = plan;
        }
        return plans;
    }

    private static string BuildItemPlan(RewardSource source, GrantCatalog catalog, RewardPlan plan)
    {
        if (!catalog.TryGet(source.Id, out var item, out string error)) return error;
        plan.Draws.Add(new RewardPlan.Draw(new[] { new RewardPlan.Option(item, source.Count, RewardConst.RANDOM_RATE_MAX) }, 1));
        return null;
    }

    private static string BuildGroupPlan(
        RewardSource source, List<JObject> rewardRows, List<JObject> prizeRows, GrantCatalog catalog, RewardPlan plan)
    {
        var rewards = rewardRows.Where(r => r.Value<long>("GroupID") == source.Id).ToList();
        if (rewards.Count == 0) return $"奖励组 {source.Id} 不在 TReward 中";

        foreach (var reward in rewards)
        {
            long rewardId = reward.Value<long>("ID");
            // 奖励行本身按概率出现的情况（GetRate<10000）没见过明确规则，不处理
            if (reward.Value<int>("GetRate") != RewardConst.RANDOM_RATE_MAX) return $"奖励 {rewardId} 不是必得（GetRate≠10000）";

            long prizeGroup = reward.Value<long>("RewardPrizeID");
            long times = Math.Max(1, reward.Value<long>("Amount")) * source.Count;
            var options = new List<RewardPlan.Option>();
            foreach (var prize in prizeRows.Where(z => z.Value<long>("GroupID") == prizeGroup))
            {
                long prizeId = prize.Value<long>("ID");
                int weight = prize.Value<int>("GetRate");
                if (weight == 0) continue; // 权重 0 的奖品永远不出
                if (weight < 0 || prize.Value<long>("ItemID") <= 0 || prize.Value<long>("CharacterID") != 0
                    || prize.Value<long>("SummonID") != 0 || prize.Value<long>("GetCount") <= 0)
                {
                    return $"奖品 {prizeId} 不是道具（角色/召唤兽奖品尚未实现）";
                }
                if (!catalog.TryGet(prize.Value<int>("ItemID"), out var item, out string error)) return error;
                options.Add(new RewardPlan.Option(item, prize.Value<long>("GetCount"), weight));
            }
            if (options.Count == 0) return $"奖励 {rewardId} 的奖品组 {prizeGroup} 为空";

            switch (reward.Value<string>("RewardType"))
            {
                case "FIXED": // 奖品组里的每个奖品都给
                    if (options.Any(o => o.Weight != RewardConst.RANDOM_RATE_MAX)) return $"固定奖励 {rewardId} 里有按概率出的奖品";
                    foreach (var option in options)
                    {
                        plan.Draws.Add(new RewardPlan.Draw(new[] { option }, times));
                    }
                    break;

                case "FIXEDRANDOM": // 奖品组里按权重取一个（权重之和为 10000）
                    if (reward.Value<int>("SetCount") != 1) return $"随机奖励 {rewardId} 的 SetCount≠1，含义未知";
                    if (options.Sum(o => (long)o.Weight) != RewardConst.RANDOM_RATE_MAX) return $"随机奖励 {rewardId} 的奖品权重之和不是 10000";
                    if (times > MaxRandomDrawsPerUnit) return $"随机奖励 {rewardId} 单份抽取次数过多（{times}）";
                    plan.Draws.Add(new RewardPlan.Draw(options, times));
                    break;

                default:
                    return $"奖励类型 {reward.Value<string>("RewardType")} 尚未实现";
            }
        }
        return null;
    }

    // ---------------- 道具配置 ----------------

    /// <summary>
    /// 读入一批道具的发放配置。发不了的道具也在目录里，带着原因（<see cref="GrantCatalog.TryGet"/> 返回 false）。
    /// 给不走奖励组的发奖方用（抽卡的奖池是自己的表）。
    /// </summary>
    public Task<GrantCatalog> LoadItemsAsync(IEnumerable<int> itemTids, CancellationToken ct = default)
        => LoadCatalogAsync(itemTids.Where(t => t > 0).Select(t => (long)t).Distinct().ToList(), ct);

    private async Task<GrantCatalog> LoadCatalogAsync(List<long> itemIds, CancellationToken ct)
    {
        var items = await _gm.GetTableRowsAsync("TItem", "ID", itemIds, ct);

        List<long> RefIds(string itemType, string field) => items
            .Where(i => i.Value<string>("ItemType") == itemType)
            .Select(i => i.Value<long>(field)).Where(id => id > 0).Distinct().ToList();

        var memoryPieces = ById(await _gm.GetTableRowsAsync("TMemoryPiece", "ID", RefIds("MEMORYPIECE", "MemoryPieceID"), ct));
        var armors = ById(await _gm.GetTableRowsAsync("TArmor", "ID", RefIds("ARMOR", "ArmorID"), ct));
        var artifacts = ById(await _gm.GetTableRowsAsync("TArtifact", "ID", RefIds("ARTIFACT", "ArtifactID"), ct));

        var armorStats = await _gm.GetTableRowsAsync("TArmorStat", "GroupID",
            Distinct(armors.Values, "ArmorMainStatGID"), ct);
        var skills = await _gm.GetTableRowsAsync("TSkill", "GroupID",
            Distinct(memoryPieces.Values, "SkillGroupID", "StatSkillGroupID", "UncapSkillGroupID")
                .Concat(Distinct(artifacts.Values, "BuffSkillGroupID", "DebuffSkillGroupID")).Distinct().ToList(), ct);
        var levelRates = await _gm.GetTableRowsAsync("TArtifactSkillLevel", "GroupID",
            Distinct(artifacts.Values, "BuffSkillLevelRateGroupID", "DebuffSkillLevelRateGroupID"), ct);

        var catalog = new GrantCatalog();
        foreach (var item in items)
        {
            int tid = item.Value<int>("ID");
            string type = item.Value<string>("ItemType");
            string error = null;
            GrantItem grant = null;

            if (item.Value<long>("LimitedTime") != 0 || item.Value<long>("DurationTime") != 0)
            {
                error = $"道具 {tid}（{type}）有时效，过期规则尚未实现";
            }
            else
            {
                switch (type)
                {
                    case "MEMORYPIECE":
                        grant = BuildMemoryPiece(item, memoryPieces, skills, out error);
                        break;
                    case "ARMOR":
                        grant = BuildArmor(item, armors, armorStats, out error);
                        break;
                    case "ARTIFACT":
                        grant = BuildArtifact(item, artifacts, skills, levelRates, out error);
                        break;
                    case "ENTERANCEPOINT": // 体力：存在 game_user.CurStamina，不走背包
                    case "CASH":
                        error = $"道具 {tid}（{type}）不走背包发放";
                        break;
                    default:
                        // IsStack=1 的道具直接加数量。PIECE 里有 3 个 IsStack=0 的记忆碎片突破材料（商店限购 5 个），
                        // 也按“一行、数量累加”存；其它不可堆叠类型（称号、头像、装饰等收藏品）归属的存档结构不同，暂不发放。
                        if (item.Value<int>("IsStack") == 1 || type == "PIECE")
                        {
                            grant = new GrantItem { ItemTid = tid, Kind = GrantKind.Stack, QualityValue = item.Value<int>("QualityValue") };
                        }
                        else
                        {
                            error = $"道具 {tid}（{type}）不可堆叠，发放方式尚未实现";
                        }
                        break;
                }
            }
            catalog.Set(tid, grant, error);
        }
        return catalog;
    }

    private static GrantItem BuildMemoryPiece(
        JObject item, Dictionary<long, JObject> memoryPieces, List<JObject> skills, out string error)
    {
        int tid = item.Value<int>("ID");
        long configId = item.Value<long>("MemoryPieceID");
        if (!memoryPieces.TryGetValue(configId, out var config))
        {
            error = $"记忆碎片道具 {tid} 的配置 {configId} 不在 TMemoryPiece 中";
            return null;
        }

        var skillTids = new List<long>();
        foreach (string field in new[] { "SkillGroupID", "StatSkillGroupID", "UncapSkillGroupID" })
        {
            long group = config.Value<long>(field);
            if (group <= 0) continue; // 部分记忆碎片没有突破技能
            var skill = skills.FirstOrDefault(s => s.Value<long>("GroupID") == group);
            if (skill == null)
            {
                error = $"记忆碎片 {configId} 的技能组 {group} 不在 TSkill 中";
                return null;
            }
            if (skill.Value<int>("UnlockUncapValue") > 0) continue; // 突破到一定阶数才解锁
            skillTids.Add(skill.Value<long>("ID"));
        }

        error = null;
        return new GrantItem
        {
            ItemTid = tid,
            Kind = GrantKind.MemoryPiece,
            ConfigTid = configId,
            QualityValue = item.Value<int>("QualityValue"),
            DefaultLock = item.Value<int>("IsDefaultLock") == 1,
            SkillTids = skillTids,
        };
    }

    private static GrantItem BuildArmor(
        JObject item, Dictionary<long, JObject> armors, List<JObject> armorStats, out string error)
    {
        int tid = item.Value<int>("ID");
        long configId = item.Value<long>("ArmorID");
        if (!armors.TryGetValue(configId, out var config))
        {
            error = $"防具道具 {tid} 的配置 {configId} 不在 TArmor 中";
            return null;
        }
        if (config.Value<long>("ArmorSubStatGID") != 0)
        {
            error = $"防具 {configId} 自带副属性组，初始副属性的生成规则未知";
            return null;
        }

        long mainGroup = config.Value<long>("ArmorMainStatGID");
        var mainStats = armorStats
            .Where(s => s.Value<long>("GroupID") == mainGroup
                && s.Value<string>("ArmorStatPositionType") == "MAIN"
                && s.Value<int>("ArmorStatChanceRate") > 0)
            .Select(s => new Weighted(s.Value<long>("ID"), s.Value<int>("ArmorStatChanceRate")))
            .ToList();
        if (mainStats.Count == 0)
        {
            error = $"防具 {configId} 的主属性组 {mainGroup} 在 TArmorStat 中没有可用属性";
            return null;
        }

        error = null;
        return new GrantItem
        {
            ItemTid = tid,
            Kind = GrantKind.Equipment,
            ConfigTid = configId,
            QualityValue = item.Value<int>("QualityValue"),
            DefaultLock = item.Value<int>("IsDefaultLock") == 1,
            MainStats = mainStats,
        };
    }

    private static GrantItem BuildArtifact(
        JObject item, Dictionary<long, JObject> artifacts, List<JObject> skills, List<JObject> levelRates, out string error)
    {
        int tid = item.Value<int>("ID");
        long configId = item.Value<long>("ArtifactID");
        if (!artifacts.TryGetValue(configId, out var config))
        {
            error = $"神器道具 {tid} 的配置 {configId} 不在 TArtifact 中";
            return null;
        }

        var artifactSkills = new List<(long, IReadOnlyList<Weighted>)>();
        foreach (var (skillField, rateField) in new[]
        {
            ("BuffSkillGroupID", "BuffSkillLevelRateGroupID"),
            ("DebuffSkillGroupID", "DebuffSkillLevelRateGroupID"),
        })
        {
            long group = config.Value<long>(skillField);
            var skill = skills.FirstOrDefault(s => s.Value<long>("GroupID") == group);
            if (group <= 0 || skill == null)
            {
                error = $"神器 {configId} 的技能组 {group}（{skillField}）不在 TSkill 中";
                return null;
            }

            long rateGroup = config.Value<long>(rateField);
            var levels = levelRates
                .Where(r => r.Value<long>("GroupID") == rateGroup && r.Value<int>("SkillLevelRate") > 0)
                .Select(r => new Weighted(r.Value<long>("SkillLevel"), r.Value<int>("SkillLevelRate")))
                .ToList();
            long levelMax = skill.Value<long>("LevelMax");
            if (levels.Count == 0 || levels.Any(l => l.Value < 1 || l.Value > levelMax))
            {
                error = $"神器 {configId} 的技能等级概率组 {rateGroup} 为空或超出技能等级上限 {levelMax}";
                return null;
            }
            artifactSkills.Add((skill.Value<long>("ID"), levels));
        }

        error = null;
        return new GrantItem
        {
            ItemTid = tid,
            Kind = GrantKind.Artifact,
            ConfigTid = configId,
            QualityValue = item.Value<int>("QualityValue"),
            DefaultLock = item.Value<int>("IsDefaultLock") == 1,
            ArtifactSkills = artifactSkills,
        };
    }

    // ---------------- 角色配置 ----------------

    /// <summary>
    /// 读入一批角色的发放配置（角色 TID → 配置）。配置不全的角色不在结果里，原因写进 <paramref name="errors"/>。
    /// 初始技能取角色技能组里解锁条件已满足的那些：没有解锁条件的，以及解锁品质不高于角色初始品质的。
    /// </summary>
    public async Task<Dictionary<int, GrantCharacter>> LoadCharactersAsync(
        IEnumerable<int> characterTids, IDictionary<int, string> errors, CancellationToken ct = default)
    {
        var wanted = characterTids.Where(t => t > 0).Distinct().ToList();
        var rows = ById(await _gm.GetTableRowsAsync("TCharacter", "ID", wanted.Select(t => (long)t).ToList(), ct));
        var skills = await _gm.GetTableRowsAsync("TSkill", "GroupID", Distinct(rows.Values, "SkillGroupID"), ct);

        var result = new Dictionary<int, GrantCharacter>();
        foreach (int tid in wanted)
        {
            if (!rows.TryGetValue(tid, out var row))
            {
                errors[tid] = $"角色 {tid} 不在 TCharacter 中";
                continue;
            }

            long group = row.Value<long>("SkillGroupID");
            string qualityType = row.Value<string>("QualityType");
            int quality = row.Value<int>("QualityValue");
            var groupSkills = skills.Where(s => s.Value<long>("GroupID") == group).ToList();
            if (groupSkills.Count == 0)
            {
                errors[tid] = $"角色 {tid} 的技能组 {group} 不在 TSkill 中";
                continue;
            }

            result[tid] = new GrantCharacter
            {
                Tid = tid,
                CharacterType = row.Value<string>("CharacterType") ?? "",
                QualityValue = quality,
                Level = Math.Max(1, row.Value<int>("AcquireLevel")),
                PieceItemTid = row.Value<int>("CharacterPieceID"),
                SkillTids = groupSkills
                    .Where(s =>
                    {
                        string unlockType = s.Value<string>("UnlockQualityType");
                        if (string.IsNullOrEmpty(unlockType) || unlockType == "NONE") return true;
                        return unlockType == qualityType && s.Value<int>("UnlockQualityValue") <= quality;
                    })
                    .Select(s => s.Value<long>("ID"))
                    .ToList(),
            };
        }
        return result;
    }

    /// <summary>生成一个新角色并加入 DbContext（不保存，由调用方在同一事务里 SaveChanges）。</summary>
    public PlayerCharacter CreateCharacter(long userUid, GrantCharacter character)
    {
        var row = new PlayerCharacter
        {
            CharacterUID = _ids.NextCharUid(),
            UserUID = userUid,
            TID = character.Tid,
            Level = character.Level,
            QualityValue = character.QualityValue,
            SkillListJson = JsonConvert.SerializeObject(
                character.SkillTids.Select(t => new CharSkill { SkillTID = (uint)t, Level = 1 })),
        };
        _db.Characters.Add(row);
        return row;
    }

    private static Dictionary<long, JObject> ById(List<JObject> rows)
    {
        var map = new Dictionary<long, JObject>();
        foreach (var row in rows) map.TryAdd(row.Value<long>("ID"), row);
        return map;
    }

    private static List<long> Distinct(IEnumerable<JObject> rows, params string[] fields)
        => rows.SelectMany(r => fields.Select(f => r.Value<long>(f))).Where(id => id > 0).Distinct().ToList();

    /// <summary>按权重取一个下标。</summary>
    internal static int PickIndex(IReadOnlyList<Weighted> options, Random rng)
    {
        long total = 0;
        foreach (var o in options) total += o.Weight;
        long roll = rng.NextInt64(total);
        for (int i = 0; i < options.Count; i++)
        {
            roll -= options[i].Weight;
            if (roll < 0) return i;
        }
        return options.Count - 1;
    }

    // ---------------- 生成实例 ----------------

    /// <summary>
    /// 实例背包是否放得下。放不下时返回对应种类的错误码，否则 SUCCEED。
    /// 要在已锁住玩家行的事务里调用。
    /// </summary>
    public async Task<ErrorCode> CheckCapacityAsync(long userUid, RolledRewards rolled, CancellationToken ct = default)
    {
        var incoming = rolled.Instances
            .GroupBy(kv => kv.Key.Kind)
            .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
        if (incoming.Count == 0) return ErrorCode.SUCCEED;

        var kinds = incoming.Keys.Select(KindName).ToList();
        var owned = await _db.Inventory
            .Where(i => i.UserUID == userUid && kinds.Contains(i.Kind))
            .GroupBy(i => i.Kind)
            .Select(g => new { Kind = g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(x => x.Kind, x => x.Count, ct);

        foreach (var (kind, count) in incoming)
        {
            if (owned.GetValueOrDefault(KindName(kind)) + count <= MaxInstancesPerKind) continue;
            return kind switch
            {
                GrantKind.MemoryPiece => ErrorCode.NOT_ENOUGH_MEMORY_PIECE_EMPTY_AMOUNT,
                GrantKind.Equipment => ErrorCode.NOT_ENOUGH_EQUIPMENT_EMPTY_AMOUNT,
                _ => ErrorCode.NOT_ENOUGH_ARTIFACT_EMPTY_AMOUNT,
            };
        }
        return ErrorCode.SUCCEED;
    }

    /// <summary>
    /// 生成清单里的全部实例并加入 DbContext（不保存，由调用方在同一事务里 SaveChanges）。
    /// 调用前应先过 <see cref="CheckCapacityAsync"/>。
    /// </summary>
    public List<InventoryItem> CreateInstances(long userUid, RolledRewards rolled)
    {
        var rows = new List<InventoryItem>();
        foreach (var (item, count) in rolled.Instances)
        {
            for (long i = 0; i < count; i++)
            {
                var row = new InventoryItem
                {
                    UserUID = userUid,
                    TID = item.ItemTid,
                    Kind = KindName(item.Kind),
                    Amount = 1,
                    Level = 1,
                    IsLock = item.DefaultLock,
                };
                switch (item.Kind)
                {
                    case GrantKind.MemoryPiece:
                        row.ItemUID = _ids.NextMemoryPieceUid();
                        row.ExtraJson = JsonConvert.SerializeObject(new
                        {
                            TID = item.ConfigTid,
                            UncapValue = 0,
                            SkillList = item.SkillTids.Select(t => new MemoryPieceSkill { SkillTID = (uint)t, Level = 1 }),
                        });
                        break;

                    case GrantKind.Equipment:
                        row.ItemUID = _ids.NextEquipmentUid();
                        row.ExtraJson = JsonConvert.SerializeObject(new
                        {
                            TID = item.ConfigTid,
                            StatList = new[]
                            {
                                new Equipment_EquipmentStat
                                {
                                    TID = (uint)item.MainStats[PickIndex(item.MainStats, Rng)].Value,
                                    Fix = EEnchantFixType.OFF,
                                },
                            },
                        });
                        break;

                    case GrantKind.Artifact:
                        row.ItemUID = _ids.NextArtifactUid();
                        row.ExtraJson = JsonConvert.SerializeObject(new
                        {
                            TID = item.ConfigTid,
                            SkillList = item.ArtifactSkills.Select(s => new ArtifactSkill
                            {
                                SkillTID = (uint)s.SkillTid,
                                Level = (uint)s.Levels[PickIndex(s.Levels, Rng)].Value,
                            }),
                        });
                        break;

                    default:
                        throw new InvalidOperationException($"{item.Kind} 不是实例类道具");
                }
                _db.Inventory.Add(row);
                rows.Add(row);
            }
        }
        return rows;
    }

    private static string KindName(GrantKind kind) => kind switch
    {
        GrantKind.MemoryPiece => InventoryKind.MemoryPiece,
        GrantKind.Equipment => InventoryKind.Equipment,
        GrantKind.Artifact => InventoryKind.Artifact,
        _ => InventoryKind.Item,
    };

    // ---------------- inventory 行 → 客户端模型 ----------------

    /// <summary>把新生成的实例写进奖励包：每个实例一条 RewardItem（数量 1），实例本体放进对应的 Map。</summary>
    internal static void AddInstances(RewardBundle bundle, IEnumerable<InventoryItem> rows)
    {
        foreach (var row in rows)
        {
            bundle.Items.Add(new RewardItem { ItemUID = (ulong)row.ItemUID, ItemTID = (uint)row.TID, Amount = 1 });
            switch (row.Kind)
            {
                case InventoryKind.MemoryPiece: bundle.MemoryPieceMap[(ulong)row.ItemUID] = ToMemoryPiece(row); break;
                case InventoryKind.Equipment: bundle.EquipmentMap[(ulong)row.ItemUID] = ToEquipment(row); break;
                case InventoryKind.Artifact: bundle.ArtifactMap[(ulong)row.ItemUID] = ToArtifact(row); break;
            }
        }
    }

    /// <summary>把新角色写进奖励包。</summary>
    internal static void AddCharacters(RewardBundle bundle, IEnumerable<PlayerCharacter> rows)
    {
        foreach (var row in rows)
        {
            bundle.Characters.Add(new RewardCharacter { CharUID = (ulong)row.CharacterUID, CharTID = (uint)row.TID });
            bundle.CharacterMap[(ulong)row.CharacterUID] = ToCharacter(row);
            bundle.FirstGetCharacters.Add((uint)row.TID);
        }
    }

    public static Character ToCharacter(PlayerCharacter row)
    {
        var model = new Character
        {
            CharacterUID = (ulong)row.CharacterUID,
            TID = (uint)row.TID,
            Level = (ushort)row.Level,
            Exp = (uint)row.Exp,
            QualityValue = (uint)row.QualityValue,
            RelationshipExp = (uint)row.RelationshipExp,
            Favorite = (byte)(row.Favorite ? 1 : 0),
            CostumeID = (uint)row.CostumeID,
        };
        if (!string.IsNullOrWhiteSpace(row.SkillListJson))
        {
            model.SkillList = JsonConvert.DeserializeObject<List<CharSkill>>(row.SkillListJson) ?? new List<CharSkill>();
        }
        return model;
    }

    public static MemoryPiece ToMemoryPiece(InventoryItem row) => Populate(row, new MemoryPiece
    {
        MemoryPieceUID = (ulong)row.ItemUID,
        ItemTID = (uint)row.TID,
        Level = (ushort)row.Level,
        Exp = (uint)row.Exp,
        EquipCharUID = (ulong)row.EquipCharUID,
        IsLock = row.IsLock,
        Status = EMemoryPieceStatus.NORMAL,
    });

    public static Equipment ToEquipment(InventoryItem row) => Populate(row, new Equipment
    {
        EquipmentUID = (ulong)row.ItemUID,
        ItemTID = (uint)row.TID,
        Level = (ushort)row.Level,
        Exp = (uint)row.Exp,
        EquipCharUID = (ulong)row.EquipCharUID,
        IsLock = row.IsLock,
        Status = EEquipmentStatus.NORMAL,
    });

    public static Artifact ToArtifact(InventoryItem row) => Populate(row, new Artifact
    {
        ArtifactUID = (ulong)row.ItemUID,
        ItemTID = (uint)row.TID,
        Level = (ushort)row.Level,
        EquipCharUID = (ulong)row.EquipCharUID,
        IsLock = row.IsLock,
        Status = EArtifactStatus.NORMAL,
    });

    /// <summary>ExtraJson 里按客户端模型属性名存的字段（配置 TID、属性、技能等）填回模型。</summary>
    private static T Populate<T>(InventoryItem row, T model)
    {
        if (!string.IsNullOrWhiteSpace(row.ExtraJson))
        {
            JsonConvert.PopulateObject(row.ExtraJson, model);
        }
        return model;
    }
}
