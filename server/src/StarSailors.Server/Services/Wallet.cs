using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Shared.Constants;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;

namespace StarSailors.Server.Services;

/// <summary>
/// 玩家的道具余额读写：金币/钻石/现金在 game_user 的列上，其余可堆叠道具在 inventory（Kind=ITEM，每个 TID 一行）。
/// 只改内存里的实体，由调用方在事务里 SaveChanges。调用前应已锁住玩家行。
/// </summary>
internal sealed class Wallet
{
    private const int Gold = (int)ConstTid.ITEM_CURRENCY_GOLD;
    private const int Diamond = (int)ConstTid.ITEM_CURRENCY_DIA;
    private const int Cash = (int)ConstTid.ITEM_CURRENCY_CASH;

    private readonly GameDbContext _db;
    private readonly IdGenerator _ids;
    private readonly User _user;
    private readonly Dictionary<int, InventoryItem> _rows;

    private Wallet(GameDbContext db, IdGenerator ids, User user, Dictionary<int, InventoryItem> rows)
    {
        _db = db;
        _ids = ids;
        _user = user;
        _rows = rows;
    }

    /// <summary>读入 <paramref name="tids"/> 里各道具的当前余额（之后只能读写这些道具）。</summary>
    public static async Task<Wallet> LoadAsync(
        GameDbContext db, IdGenerator ids, User user, IEnumerable<int> tids, CancellationToken ct)
    {
        var inventoryTids = tids.Where(t => !IsUserColumn(t)).Distinct().ToList();
        var rows = new Dictionary<int, InventoryItem>();
        if (inventoryTids.Count > 0)
        {
            var found = await db.Inventory
                .Where(i => i.UserUID == user.UserUID && i.Kind == InventoryKind.Item && inventoryTids.Contains(i.TID))
                .OrderBy(i => i.ItemUID)
                .ToListAsync(ct);
            foreach (var row in found) rows.TryAdd(row.TID, row);
        }
        return new Wallet(db, ids, user, rows);
    }

    private static bool IsUserColumn(int tid) => tid == Gold || tid == Diamond || tid == Cash;

    public long Get(int tid) => tid switch
    {
        Gold => _user.Gold,
        Diamond => _user.Diamond,
        Cash => _user.Cash,
        _ => _rows.TryGetValue(tid, out var row) ? row.Amount : 0,
    };

    public void Add(int tid, long delta)
    {
        switch (tid)
        {
            case Gold: _user.Gold += delta; return;
            case Diamond: _user.Diamond += delta; return;
            case Cash: _user.Cash += delta; return;
        }

        if (!_rows.TryGetValue(tid, out var row))
        {
            row = new InventoryItem
            {
                ItemUID = _ids.NextItemUid(),
                UserUID = _user.UserUID,
                TID = tid,
                Kind = InventoryKind.Item,
            };
            _db.Inventory.Add(row);
            _rows[tid] = row;
        }
        row.Amount += delta;
    }

    /// <summary>变动后的余额，客户端 Item 形式。</summary>
    public Item ToModel(int tid)
        => IsUserColumn(tid)
            ? PlayerService.CurrencyItem((uint)tid, Get(tid))
            : PlayerService.InventoryItemModel(_rows[tid]);

    /// <summary>
    /// 校验（不改任何东西）：余额够付 <paramref name="costs"/>，且收到 <paramref name="gains"/> 后数量不超过客户端的 int 上限。
    /// </summary>
    public ErrorCode Check(IReadOnlyDictionary<int, long> costs, IReadOnlyDictionary<int, long> gains)
    {
        foreach (var (tid, amount) in costs)
        {
            if (Get(tid) < amount) return ErrorCode.NOT_ENOUGH_ITEM_AMOUNT;
        }
        foreach (var (tid, amount) in gains)
        {
            // 客户端的道具数量是 int
            if (Get(tid) - costs.GetValueOrDefault(tid) + amount > int.MaxValue)
            {
                return ErrorCode.NOT_ENOUGH_INVENTORY_EMPTY_AMOUNT;
            }
        }
        return ErrorCode.SUCCEED;
    }

    /// <summary>落账：扣 <paramref name="costs"/>、加 <paramref name="gains"/>。调用前应先过 <see cref="Check"/>。</summary>
    public void Apply(IReadOnlyDictionary<int, long> costs, IReadOnlyDictionary<int, long> gains)
    {
        foreach (var (tid, amount) in costs) Add(tid, -amount);
        foreach (var (tid, amount) in gains) Add(tid, amount);
    }

    /// <summary>把消耗写进客户端的消耗包（数量 + 变动后的余额）。</summary>
    public void WriteConsume(ConsumeBundle bundle, IReadOnlyDictionary<int, long> costs)
    {
        foreach (var (tid, amount) in costs)
        {
            var item = ToModel(tid);
            bundle.Items.Add(new ConsumeItem { ItemUID = item.ItemUID, ItemTID = item.TID, Amount = ClampToInt(amount) });
            bundle.ItemMap[item.ItemUID] = item;
        }
    }

    /// <summary>把获得的可堆叠道具写进客户端的奖励包（数量 + 变动后的余额）。</summary>
    public void WriteReward(RewardBundle bundle, IReadOnlyDictionary<int, long> gains)
    {
        foreach (var (tid, amount) in gains)
        {
            var item = ToModel(tid);
            bundle.Items.Add(new RewardItem { ItemUID = item.ItemUID, ItemTID = item.TID, Amount = ClampToInt(amount) });
            bundle.ItemMap[item.ItemUID] = item;
        }
    }

    private static int ClampToInt(long value) => (int)System.Math.Min(value, int.MaxValue);
}
