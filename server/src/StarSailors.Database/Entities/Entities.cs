using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace StarSailors.Database.Entities;

/// <summary>账号表：平台鉴权与登录态。</summary>
[Table("account")]
public class Account
{
    [Key]
    public long AccountUID { get; set; }

    /// <summary>设备/游客标识。</summary>
    public string DID { get; set; } = "";

    /// <summary>Hive / 游客 token（登录凭据）。</summary>
    public string Token { get; set; } = "";

    public int Platform { get; set; }

    public string EncryptKey { get; set; } = "";
    public string EncryptIv { get; set; } = "";
    public string AppGuardUCID { get; set; } = "";

    public bool IsBlocked { get; set; }
    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime LastLoginTime { get; set; } = DateTime.UtcNow;

    public List<User> Users { get; set; } = new();
}

/// <summary>玩家表：一个账号在某服的角色档。</summary>
[Table("game_user")]
public class User
{
    [Key]
    public long UserUID { get; set; }

    public long AccountUID { get; set; }
    [ForeignKey(nameof(AccountUID))]
    public Account Account { get; set; }

    /// <summary>服务器唯一 ID（SUID）。</summary>
    public long SUID { get; set; }

    public long ServerUID { get; set; }

    public string Name { get; set; } = "";

    /// <summary>
    /// 是否已经建过角色（选了主角、起了名字）。登录时只建玩家档，建角色由客户端的 Character/CreateChar 完成；
    /// 没建角色的玩家不能读存档，也不能做任何业务操作。
    /// </summary>
    public bool IsCreated { get; set; }

    public int Level { get; set; } = 1;
    public long Exp { get; set; }

    public long Gold { get; set; }
    public long Diamond { get; set; }
    public long Cash { get; set; }

    public int Lang { get; set; }
    public int Sound { get; set; }
    public int Country { get; set; }
    public int GameOptionFlags { get; set; }

    public long GuildUID { get; set; }

    /// <summary>当前体力。</summary>
    public int CurStamina { get; set; } = 120;
    public int MaxStamina { get; set; } = 120;
    public DateTime StaminaUpdateTime { get; set; } = DateTime.UtcNow;

    /// <summary>新手引导进度（JSON）。</summary>
    public string TutorialJson { get; set; } = "{}";

    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime LastLoginTime { get; set; } = DateTime.UtcNow;

    public List<PlayerCharacter> Characters { get; set; } = new();
    public List<InventoryItem> Inventory { get; set; } = new();
    public List<StageProgress> Stages { get; set; } = new();
    public List<MailEntity> Mails { get; set; } = new();
    public List<QuestProgress> Quests { get; set; } = new();
    public List<GachaHistory> GachaHistories { get; set; } = new();
}

/// <summary>玩家角色实例。</summary>
[Table("player_character")]
public class PlayerCharacter
{
    [Key]
    public long CharacterUID { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int TID { get; set; }
    public int Level { get; set; } = 1;
    public long Exp { get; set; }
    public int QualityValue { get; set; }
    public long RelationshipExp { get; set; }
    public bool Favorite { get; set; }
    public int CostumeID { get; set; }

    /// <summary>技能/装备槽等复杂结构序列化为 JSON。</summary>
    public string SkillListJson { get; set; } = "[]";
    public string EquipSlotMapJson { get; set; } = "{}";
    public string EquipArtifactSlotMapJson { get; set; } = "{}";
}

/// <summary>背包道具 / 装备 / 碎片等统一存储。</summary>
[Table("inventory")]
public class InventoryItem
{
    [Key]
    public long ItemUID { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int TID { get; set; }

    /// <summary>条目大类：ITEM / EQUIPMENT / MEMORYPIECE / ARTIFACT / PET。</summary>
    public string Kind { get; set; } = "ITEM";

    public long Amount { get; set; }
    public int Level { get; set; }
    public long Exp { get; set; }
    public long EquipCharUID { get; set; }
    public bool IsLock { get; set; }
    public long EndTicks { get; set; }

    /// <summary>装备/碎片/神器的扩展属性（JSON）。</summary>
    public string ExtraJson { get; set; } = "{}";
}

/// <summary>关卡进度。</summary>
[Table("stage_progress")]
public class StageProgress
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int StageTID { get; set; }
    public int StageType { get; set; }
    public int ClearRank { get; set; }
    public int PlayCnt { get; set; }
    public int ClearCnt { get; set; }
    public int BestTurn { get; set; }
    public int RewardFlags { get; set; }
    public DateTime UpdateTime { get; set; } = DateTime.UtcNow;
}

/// <summary>邮件。</summary>
[Table("mail")]
public class MailEntity
{
    [Key]
    public long MailUID { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int MailTID { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string LinkURL { get; set; } = "";

    /// <summary>附件奖励列表（JSON）。</summary>
    public string RewardListJson { get; set; } = "[]";

    public int Sender { get; set; }
    public bool IsRead { get; set; }
    public bool IsDelete { get; set; }
    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
    public DateTime ExpireTime { get; set; } = DateTime.UtcNow.AddDays(30);
}

/// <summary>任务 / 成就进度。</summary>
[Table("quest")]
public class QuestProgress
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int QuestTID { get; set; }

    /// <summary>DAILY / WEEKLY / MAIN / ACHIEVEMENT。</summary>
    public string Category { get; set; } = "DAILY";

    public int Progress { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsRewarded { get; set; }
    public DateTime UpdateTime { get; set; } = DateTime.UtcNow;
}

/// <summary>商店购买计数：每个玩家每个商品一行，用于限购校验。</summary>
[Table("shop_purchase")]
public class ShopPurchase
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int ProductTID { get; set; }
    public int ShopTID { get; set; }

    /// <summary>当前重置周期内的购买次数。周期是否已过由 LastBuyTime 与商店的 ResetType 判定，读取时再归零。</summary>
    public int BuyCount { get; set; }

    /// <summary>累计购买次数（不随周期重置）。</summary>
    public int TotalBuyCount { get; set; }

    public DateTime LastBuyTime { get; set; } = DateTime.UtcNow;
}

/// <summary>玩家在每个卡池上的累计状态：每个玩家每个卡池一行。</summary>
[Table("gacha_state")]
public class GachaState
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int GachaTID { get; set; }

    /// <summary>可用来兑换保底奖励的点数（每抽 +1，兑换时扣）。</summary>
    public int Point { get; set; }

    /// <summary>在这个卡池累计抽了多少次（用于次数上限）。</summary>
    public int Count { get; set; }

    /// <summary>用点数兑换过几次角色 / 几次记忆碎片。</summary>
    public int ExchangeCharacterCount { get; set; }
    public int ExchangeMemoryPieceCount { get; set; }

    public DateTime UpdateTime { get; set; } = DateTime.UtcNow;
}

/// <summary>抽卡历史 / 保底计数。</summary>
[Table("gacha_history")]
public class GachaHistory
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    [ForeignKey(nameof(UserUID))]
    public User User { get; set; }

    public int GachaTID { get; set; }
    public int RewardTID { get; set; }
    public int RewardQuality { get; set; }
    public int PityCount { get; set; }
    public DateTime CreateTime { get; set; } = DateTime.UtcNow;
}
