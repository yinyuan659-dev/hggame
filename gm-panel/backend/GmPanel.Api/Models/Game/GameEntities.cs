using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GmPanel.Api.Models.Game;

// =====================================================================================
// 游戏服务器的数据表（与 E:\gameqifei\server\src\StarSailors.Database\Entities\Entities.cs 保持一致）。
//
// 这些表归游戏服务器所有，GM 后台只是按相同的表名、列名、类型去读写同一个 PostgreSQL 库。
// 类名与属性名刻意与游戏服的实体完全相同：游戏服工程稳定后，可以删掉本文件，
// 改为 ProjectReference 引用 StarSailors.Database 并把命名空间换成 StarSailors.Database.Entities。
//
// 注意：
//  - 游戏服工程关闭了可空引用类型，所以它的 string 列在库里是可空的，这里对应声明为 string?。
//  - 如果游戏服改了实体，这里要同步改；启动时的结构检查（DbInitializer）会把缺失的表/列打到日志里。
// =====================================================================================

/// <summary>账号表：平台鉴权与登录态。</summary>
[Table("account")]
public class Account
{
    [Key]
    public long AccountUID { get; set; }

    /// <summary>设备/游客标识。</summary>
    public string? DID { get; set; } = "";

    /// <summary>登录凭据。GM 后台不读取、不返回该字段。</summary>
    public string? Token { get; set; } = "";

    /// <summary>EAppPlatformType：1 APPLE / 2 GOOGLE / 3 APPLE_TEST / 4 PC_WINDOWS。</summary>
    public int Platform { get; set; }

    public string? EncryptKey { get; set; } = "";
    public string? EncryptIv { get; set; } = "";
    public string? AppGuardUCID { get; set; } = "";

    /// <summary>账号是否被封禁。GM 封号/解封/到期时维护该标记，游戏服登录时据此返回 BLOCKED_ACCESS_USER。</summary>
    public bool IsBlocked { get; set; }

    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime LastLoginTime { get; set; } = DateTime.UtcNow;
}

/// <summary>玩家表：一个账号在某服的角色档。</summary>
[Table("game_user")]
public class User
{
    [Key]
    public long UserUID { get; set; }

    public long AccountUID { get; set; }

    /// <summary>服务器唯一 ID（SUID）。</summary>
    public long SUID { get; set; }

    public long ServerUID { get; set; }

    public string? Name { get; set; } = "";
    public int Level { get; set; } = 1;
    public long Exp { get; set; }

    public long Gold { get; set; }

    /// <summary>免费钻石（后台里的“钻石”）。</summary>
    public long Diamond { get; set; }

    /// <summary>付费钻石。GM 后台只读展示，不提供修改。</summary>
    public long Cash { get; set; }

    public int Lang { get; set; }
    public int Sound { get; set; }
    public int Country { get; set; }
    public int GameOptionFlags { get; set; }

    public long GuildUID { get; set; }

    public int CurStamina { get; set; } = 120;
    public int MaxStamina { get; set; } = 120;
    public DateTime StaminaUpdateTime { get; set; } = DateTime.UtcNow;

    public string? TutorialJson { get; set; } = "{}";

    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime LastLoginTime { get; set; } = DateTime.UtcNow;
}

/// <summary>玩家角色实例。</summary>
[Table("player_character")]
public class PlayerCharacter
{
    [Key]
    public long CharacterUID { get; set; }

    public long UserUID { get; set; }

    public int TID { get; set; }
    public int Level { get; set; } = 1;
    public long Exp { get; set; }
    public int QualityValue { get; set; }
    public long RelationshipExp { get; set; }
    public bool Favorite { get; set; }
    public int CostumeID { get; set; }

    public string? SkillListJson { get; set; } = "[]";
    public string? EquipSlotMapJson { get; set; } = "{}";
    public string? EquipArtifactSlotMapJson { get; set; } = "{}";
}

/// <summary>背包道具 / 装备 / 碎片等统一存储。</summary>
[Table("inventory")]
public class InventoryItem
{
    [Key]
    public long ItemUID { get; set; }

    public long UserUID { get; set; }

    public int TID { get; set; }

    /// <summary>条目大类：ITEM / EQUIPMENT / MEMORYPIECE / ARTIFACT / PET。</summary>
    public string? Kind { get; set; } = InventoryKinds.Item;

    public long Amount { get; set; }
    public int Level { get; set; }
    public long Exp { get; set; }
    public long EquipCharUID { get; set; }
    public bool IsLock { get; set; }

    /// <summary>过期时间（.NET DateTime.Ticks，UTC），0 表示永久。</summary>
    public long EndTicks { get; set; }

    public string? ExtraJson { get; set; } = "{}";
}

public static class InventoryKinds
{
    public const string Item = "ITEM";
    public const string Equipment = "EQUIPMENT";
    public const string MemoryPiece = "MEMORYPIECE";
    public const string Artifact = "ARTIFACT";
    public const string Pet = "PET";

    public static readonly string[] All = { Item, Equipment, MemoryPiece, Artifact, Pet };
}

/// <summary>关卡进度。</summary>
[Table("stage_progress")]
public class StageProgress
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }

    public int StageTID { get; set; }

    /// <summary>TStageType 枚举值。</summary>
    public int StageType { get; set; }

    public int ClearRank { get; set; }
    public int PlayCnt { get; set; }
    public int ClearCnt { get; set; }
    public int BestTurn { get; set; }
    public int RewardFlags { get; set; }
    public DateTime UpdateTime { get; set; } = DateTime.UtcNow;
}

/// <summary>玩家邮箱里的邮件。</summary>
[Table("mail")]
public class MailEntity
{
    [Key]
    public long MailUID { get; set; }

    public long UserUID { get; set; }

    public int MailTID { get; set; }
    public string? Title { get; set; } = "";
    public string? Message { get; set; } = "";
    public string? LinkURL { get; set; } = "";

    /// <summary>附件奖励列表：RewardItem[] 的 JSON（{ItemUID, ItemTID, Amount, IsMail}）。</summary>
    public string? RewardListJson { get; set; } = "[]";

    /// <summary>EMailSender：1 = SYSTEM。</summary>
    public int Sender { get; set; }

    public bool IsRead { get; set; }
    public bool IsDelete { get; set; }
    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime ExpireTime { get; set; } = DateTime.UtcNow.AddDays(30);
}

/// <summary>任务 / 成就进度。GM 后台目前不读写，仅用于在空库上按相同结构建表。</summary>
[Table("quest")]
public class QuestProgress
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }

    public int QuestTID { get; set; }

    /// <summary>DAILY / WEEKLY / MAIN / ACHIEVEMENT。</summary>
    public string? Category { get; set; } = "DAILY";

    public int Progress { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsRewarded { get; set; }
    public DateTime UpdateTime { get; set; } = DateTime.UtcNow;
}

/// <summary>抽卡历史 / 保底计数。</summary>
[Table("gacha_history")]
public class GachaHistory
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }

    public int GachaTID { get; set; }
    public int RewardTID { get; set; }
    public int RewardQuality { get; set; }
    public int PityCount { get; set; }
    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
}
