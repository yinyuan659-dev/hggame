using System;
using System.Linq;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using StarSailors.Database;
using StarSailors.Shared.Constants;

namespace StarSailors.Server.Services;

/// <summary>
/// UID 分配器。账号/玩家使用时间递增的雪花式 ID；角色/宠物/碎片/装备等实例 UID
/// 必须落在 <see cref="TeamPresetConst"/> 指定的分段内（客户端据此校验实例合法性）。
/// 单例，线程安全。
///
/// 重启安全：各实例号段计数器在进程启动时通过 <see cref="Initialize"/> 从数据库读取
/// 对应号段内已存在的最大 UID，并从 max+1 继续分配，避免重启后与库内既有行撞主键。
/// </summary>
public sealed class IdGenerator
{
    private static readonly DateTime Epoch = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private long _globalSeq;
    private long _lastGlobalMs;
    private readonly object _lock = new();

    // 各号段起始值（取自 TeamPresetConst；碎片/装备/神器/道具/抽卡在角色段内用偏移错开）。
    // 这些是“段起点”，首个分配的 UID 为 起点+1（与原实现一致）。
    private const long CharStart = unchecked((long)TeamPresetConst.CHAR_START_UID);
    private const long CharEnd = unchecked((long)TeamPresetConst.CHAR_END_UID);
    private const long PetStart = unchecked((long)TeamPresetConst.PET_START_UID);
    private const long PetEnd = unchecked((long)TeamPresetConst.PET_END_UID);
    private const long MemoryPieceStart = unchecked((long)TeamPresetConst.MEMORY_PIECE_START_UID) + 100_000_000L;
    private const long EquipmentStart = unchecked((long)TeamPresetConst.EQUIPMENT_START_UID) + 200_000_000L;
    private const long ArtifactStart = unchecked((long)TeamPresetConst.CHAR_START_UID) + 300_000_000L;
    private const long ItemStart = unchecked((long)TeamPresetConst.CHAR_START_UID) + 400_000_000L;
    private const long GachaStart = unchecked((long)TeamPresetConst.CHAR_START_UID) + 500_000_000L;

    // 角色与各资产的实例 UID 段当前计数器。
    private long _charUid = CharStart;
    private long _petUid = PetStart;
    private long _memoryPieceUid = MemoryPieceStart;
    private long _equipmentUid = EquipmentStart;
    private long _artifactUid = ArtifactStart;
    private long _itemUid = ItemStart;

    /// <summary>
    /// 启动时调用：从数据库读取各号段内已存在的最大 UID，把计数器推进到 max，
    /// 保证重启后下一次分配为 max+1，不与既有行冲突。空库则保持段起点不变。
    /// 幂等：可重复调用（例如测试里模拟“重启”）。
    /// </summary>
    public void Initialize(GameDbContext db)
    {
        if (db == null) throw new ArgumentNullException(nameof(db));

        lock (_lock)
        {
            // 角色：player_character 表，取号段范围内最大 CharacterUID。
            _charUid = SeedFrom(
                db.Characters
                  .Where(c => c.CharacterUID >= CharStart && c.CharacterUID <= CharEnd)
                  .Select(c => (long?)c.CharacterUID)
                  .Max(),
                CharStart);

            // 其余资产按 inventory.Kind 区分，各自落在对应偏移号段内。
            _petUid = SeedFromInventory(db, InventoryKind.Pet, PetStart, PetEnd);
            _memoryPieceUid = SeedFromInventory(db, InventoryKind.MemoryPiece, MemoryPieceStart, EquipmentStart - 1);
            _equipmentUid = SeedFromInventory(db, InventoryKind.Equipment, EquipmentStart, ArtifactStart - 1);
            _artifactUid = SeedFromInventory(db, InventoryKind.Artifact, ArtifactStart, ItemStart - 1);
            _itemUid = SeedFromInventory(db, InventoryKind.Item, ItemStart, GachaStart - 1);
        }
    }

    private static long SeedFromInventory(GameDbContext db, string kind, long start, long end)
    {
        var max = db.Inventory
            .Where(i => i.Kind == kind && i.ItemUID >= start && i.ItemUID <= end)
            .Select(i => (long?)i.ItemUID)
            .Max();
        return SeedFrom(max, start);
    }

    /// <summary>有记录则用 max（下一个即 max+1），无记录则回到段起点。</summary>
    private static long SeedFrom(long? dbMax, long start)
        => dbMax.HasValue ? Math.Max(start, dbMax.Value) : start;

    /// <summary>生成全局唯一 ID（账号/玩家/SUID 等）。单调递增。</summary>
    public long NextGlobalId()
    {
        lock (_lock)
        {
            long ms = (long)(DateTime.UtcNow - Epoch).TotalMilliseconds;
            if (ms <= _lastGlobalMs) ms = _lastGlobalMs; // 时钟回拨保护
            long seq = ++_globalSeq & 0xFFF; // 每毫秒 4096
            if (ms > _lastGlobalMs)
            {
                _lastGlobalMs = ms;
            }
            return (ms << 12) | seq;
        }
    }

    public long NextCharUid() => Interlocked.Increment(ref _charUid);
    public long NextPetUid() => Interlocked.Increment(ref _petUid);
    public long NextMemoryPieceUid() => Interlocked.Increment(ref _memoryPieceUid);
    public long NextEquipmentUid() => Interlocked.Increment(ref _equipmentUid);
    public long NextArtifactUid() => Interlocked.Increment(ref _artifactUid);
    public long NextItemUid() => Interlocked.Increment(ref _itemUid);

    /// <summary>
    /// 卡池在客户端存档里的 UID：号段起点 + 卡池 TID，不占计数器。
    /// 每个玩家每个卡池只有一份状态，玩家只看得到自己的存档，所以不需要跨玩家唯一。
    /// </summary>
    public static long GachaUid(int gachaTid) => GachaStart + gachaTid;
}

/// <summary>inventory.Kind 取值（与 <see cref="StarSailors.Database.Entities.InventoryItem.Kind"/> 一致）。</summary>
internal static class InventoryKind
{
    public const string Item = "ITEM";
    public const string Equipment = "EQUIPMENT";
    public const string MemoryPiece = "MEMORYPIECE";
    public const string Artifact = "ARTIFACT";
    public const string Pet = "PET";
}
