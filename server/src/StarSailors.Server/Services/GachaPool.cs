using System;
using System.Collections.Generic;
using System.Linq;

namespace StarSailors.Server.Services;

public enum GachaRewardKind
{
    Character,
    MemoryPiece,
}

/// <summary>奖池里的一个奖品（TGachaReward 的一行，品质取自 TCharacter / TItem）。</summary>
public sealed record GachaPoolEntry(
    long RewardId, GachaRewardKind Kind, int Tid, int Quality, bool IsPickup, bool IsSubPickup)
{
    /// <summary>是不是 UP 奖品（主 UP 或副 UP）。</summary>
    public bool IsUp => IsPickup || IsSubPickup;
}

/// <summary>一档概率：抽到某种奖品的某个品质的概率，以及抽到后是 UP 奖品的概率（都是万分比）。</summary>
public readonly record struct GachaRateSlot(GachaRewardKind Kind, int Quality, int Rate, int PickUpRate);

/// <summary>
/// 一个卡池的掷骰规则，不碰数据库。
///
/// 每一抽分两步：
///   1. 按概率表选出“奖品种类 + 品质”这一档（各档概率合计 10000）；
///   2. 在奖池里这一档的奖品中选一个：这一档有 UP 概率且奖池里有 UP 奖品时，先按 UP 概率决定出不出 UP，
///      出则在 UP 奖品里等概率取，不出则在非 UP 奖品里等概率取；没有 UP 时全部奖品等概率。
///
/// 十连的最后一抽是保底位，用 TENTH 概率表（常驻池的 TENTH 表里没有最低品质，新手池的 TENTH 表是
/// 100% 最高品质角色），其余九抽用 ONCE 表。
///
/// ⚠ 第 2 步里“不出 UP 时不会再抽到 UP 奖品”是推定：数值表只给了 UP 概率 5000，没说剩下的 5000
/// 包不包含 UP 奖品本身。按现在的做法，UP 奖品在它那一档里的占比正好是 50%。
/// </summary>
public sealed class GachaPool
{
    public const int RateTotal = 10000;
    public const int TenCount = 10;

    private sealed record Slot(int Rate, int PickUpRate, GachaPoolEntry[] Ups, GachaPoolEntry[] Others);

    private readonly Slot[] _once;
    private readonly Slot[] _tenth;

    private GachaPool(Slot[] once, Slot[] tenth)
    {
        _once = once;
        _tenth = tenth;
        Entries = once.Concat(tenth).SelectMany(s => s.Ups.Concat(s.Others)).Distinct().ToList();
    }

    /// <summary>能被抽到的全部奖品（概率为 0 的档里的奖品不算）。</summary>
    public IReadOnlyList<GachaPoolEntry> Entries { get; }

    /// <summary>有没有十连保底位的概率表；没有就不能十连。</summary>
    public bool SupportsTen => _tenth.Length > 0;

    /// <summary>
    /// 校验并建立掷骰规则。配置有问题时返回 null，原因在 <paramref name="error"/> 里：
    /// 概率合计不是 10000、某一档有概率但奖池里没有对应的奖品。
    /// </summary>
    public static GachaPool Create(
        IReadOnlyCollection<GachaPoolEntry> entries,
        IReadOnlyCollection<GachaRateSlot> once,
        IReadOnlyCollection<GachaRateSlot> tenth,
        out string error)
    {
        var onceSlots = BuildSlots("ONCE", entries, once, out error);
        if (onceSlots == null) return null;
        if (onceSlots.Length == 0)
        {
            error = "没有 ONCE 概率";
            return null;
        }

        var tenthSlots = BuildSlots("TENTH", entries, tenth, out error);
        if (tenthSlots == null) return null;

        return new GachaPool(onceSlots, tenthSlots);
    }

    private static Slot[] BuildSlots(
        string name, IReadOnlyCollection<GachaPoolEntry> entries, IReadOnlyCollection<GachaRateSlot> rates, out string error)
    {
        error = null;
        var slots = new List<Slot>();
        long total = 0;
        foreach (var rate in rates)
        {
            if (rate.Rate < 0 || rate.PickUpRate < 0 || rate.PickUpRate > RateTotal)
            {
                error = $"{name} 概率里 {rate.Kind} 品质 {rate.Quality} 的数值越界";
                return null;
            }
            total += rate.Rate;
            if (rate.Rate == 0) continue;

            var inSlot = entries.Where(e => e.Kind == rate.Kind && e.Quality == rate.Quality).ToList();
            if (inSlot.Count == 0)
            {
                error = $"{name} 概率里 {rate.Kind} 品质 {rate.Quality} 有 {rate.Rate} 的概率，但奖池里没有这样的奖品";
                return null;
            }
            slots.Add(new Slot(
                rate.Rate,
                rate.PickUpRate,
                inSlot.Where(e => e.IsUp).ToArray(),
                inSlot.Where(e => !e.IsUp).ToArray()));
        }
        if (rates.Count > 0 && total != RateTotal)
        {
            error = $"{name} 概率合计是 {total}，不是 {RateTotal}";
            return null;
        }
        return slots.ToArray();
    }

    /// <summary>抽 <paramref name="count"/> 次（1 或 10）。十连的最后一抽走保底位。</summary>
    public List<GachaPoolEntry> Roll(int count, Random rng)
    {
        if (count != 1 && count != TenCount) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == TenCount && !SupportsTen) throw new InvalidOperationException("这个卡池没有十连概率");

        var results = new List<GachaPoolEntry>(count);
        for (int i = 0; i < count; i++)
        {
            bool guaranteeSlot = count == TenCount && i == count - 1;
            results.Add(RollOne(guaranteeSlot ? _tenth : _once, rng));
        }
        return results;
    }

    private static GachaPoolEntry RollOne(Slot[] slots, Random rng)
    {
        int roll = rng.Next(RateTotal);
        var slot = slots[^1];
        foreach (var candidate in slots)
        {
            roll -= candidate.Rate;
            if (roll < 0)
            {
                slot = candidate;
                break;
            }
        }

        GachaPoolEntry[] from;
        if (slot.Ups.Length == 0) from = slot.Others;
        else if (slot.Others.Length == 0) from = slot.Ups;
        else if (slot.PickUpRate == 0) from = slot.Ups.Concat(slot.Others).ToArray(); // 这一档没设 UP 概率：一视同仁
        else from = rng.Next(RateTotal) < slot.PickUpRate ? slot.Ups : slot.Others;
        return from[rng.Next(from.Length)];
    }
}
