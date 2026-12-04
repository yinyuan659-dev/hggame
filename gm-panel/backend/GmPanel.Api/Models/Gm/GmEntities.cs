using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GmPanel.Api.Models.Gm;

// =====================================================================================
// GM 后台自己的表。命名风格沿用游戏服：表名 snake_case，列名与属性同名。
// 标注“游戏服读取 / 游戏服写入”的表是 GM 后台与游戏服之间的约定，
// 需要游戏服按约定接入后对应功能才会在游戏内生效。
// =====================================================================================

/// <summary>GM 账号。</summary>
[Table("gm_account")]
public class GmAccount
{
    [Key]
    public int Id { get; set; }

    [MaxLength(32)]
    public string Username { get; set; } = "";

    /// <summary>PBKDF2 哈希，格式见 PasswordHasher。</summary>
    public string PasswordHash { get; set; } = "";

    [MaxLength(32)]
    public string DisplayName { get; set; } = "";

    /// <summary>SuperAdmin / Admin / Operator。</summary>
    [MaxLength(16)]
    public string Role { get; set; } = "";

    public bool IsEnabled { get; set; } = true;

    /// <summary>改密码、改角色、禁用时更换；JWT 里带着它，不一致的旧 token 立即失效。</summary>
    [MaxLength(32)]
    public string SecurityStamp { get; set; } = "";

    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }

    [MaxLength(64)]
    public string? LastLoginIp { get; set; }
}

/// <summary>GM 操作日志：谁在什么时间做了什么。</summary>
[Table("gm_operation_log")]
public class GmOperationLog
{
    [Key]
    public long Id { get; set; }

    public int GmAccountId { get; set; }

    [MaxLength(32)]
    public string GmUsername { get; set; } = "";

    /// <summary>功能模块，见 LogModules。</summary>
    [MaxLength(32)]
    public string Module { get; set; } = "";

    [MaxLength(64)]
    public string Action { get; set; } = "";

    [MaxLength(32)]
    public string? TargetType { get; set; }

    [MaxLength(64)]
    public string? TargetId { get; set; }

    /// <summary>给人看的一句话描述。</summary>
    public string Summary { get; set; } = "";

    /// <summary>结构化详情（JSON 文本）。</summary>
    public string? Detail { get; set; }

    [MaxLength(64)]
    public string? Ip { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>公告（游戏服读取：IsPublished 且当前时间落在 [StartAt, EndAt) 内的才下发）。</summary>
[Table("announcement")]
public class Announcement
{
    [Key]
    public long Id { get; set; }

    /// <summary>Notice / Event / Update。</summary>
    [MaxLength(16)]
    public string Type { get; set; } = "Notice";

    /// <summary>8 语标题：{"KoKR":"","EnUS":"","JaJP":"","ZhCN":"","ZhTW":"","IdID":"","ViVN":"","ThTH":""}。</summary>
    public string TitleJson { get; set; } = "{}";

    /// <summary>8 语正文，结构同 TitleJson。</summary>
    public string ContentJson { get; set; } = "{}";

    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public bool IsPublished { get; set; }

    /// <summary>置顶权重，越大越靠前。</summary>
    public int Priority { get; set; }

    [MaxLength(32)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// 封禁记录。生效中的封禁 = 未解封且（永久或未到期）。
/// 对游戏服生效的开关是 account.IsBlocked，由 GM 后台在封禁 / 解封 / 到期时维护。
/// </summary>
[Table("ban_record")]
public class BanRecord
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }
    public long AccountUID { get; set; }

    /// <summary>封禁时的昵称快照。</summary>
    public string PlayerName { get; set; } = "";

    public string Reason { get; set; } = "";

    public DateTime StartAt { get; set; }

    /// <summary>null = 永久。</summary>
    public DateTime? EndAt { get; set; }

    public bool IsLifted { get; set; }

    /// <summary>到期后是否已处理过（把 account.IsBlocked 复位）。</summary>
    public bool ExpiryHandled { get; set; }

    [MaxLength(32)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAt { get; set; }

    [MaxLength(32)]
    public string? LiftedBy { get; set; }

    public DateTime? LiftedAt { get; set; }
    public string? LiftReason { get; set; }
}

/// <summary>GM 邮件发送记录（实际邮件写入游戏服的 mail 表）。</summary>
[Table("gm_mail")]
public class GmMail
{
    [Key]
    public long Id { get; set; }

    /// <summary>All（群发）/ Players（指定玩家）。</summary>
    [MaxLength(16)]
    public string TargetType { get; set; } = "";

    /// <summary>指定玩家时的 UserUID 列表（JSON 数组）；群发时为 []。</summary>
    public string TargetUserUidsJson { get; set; } = "[]";

    public string Title { get; set; } = "";
    public string Content { get; set; } = "";

    /// <summary>GM 侧附件定义（MailAttachment[] 的 JSON）。</summary>
    public string AttachmentsJson { get; set; } = "[]";

    public DateTime ExpireAt { get; set; }
    public int SentCount { get; set; }

    [MaxLength(32)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAt { get; set; }
}

/// <summary>邮件模板。</summary>
[Table("gm_mail_template")]
public class MailTemplate
{
    [Key]
    public int Id { get; set; }

    [MaxLength(50)]
    public string Name { get; set; } = "";

    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string AttachmentsJson { get; set; } = "[]";
    public int ExpireDays { get; set; } = 30;

    [MaxLength(32)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>游戏常量 TGameConst 的可改副本（游戏服读取）。Key 为 TGameConstType 枚举名。</summary>
[Table("gm_game_const")]
public class GameConstEntry
{
    [Key]
    [MaxLength(64)]
    public string Key { get; set; } = "";

    public long Value1 { get; set; }
    public long Value2 { get; set; }
    public long Value3 { get; set; }

    public string Description { get; set; } = "";

    [MaxLength(32)]
    public string? UpdatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

/// <summary>卡池配置（游戏服读取）。</summary>
[Table("gm_gacha_banner")]
public class GachaBanner
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int GachaTID { get; set; }

    [MaxLength(60)]
    public string Name { get; set; } = "";

    /// <summary>TGachaType：NORMAL / PICKUP / STEP / ALWAYS / ROTATION。</summary>
    [MaxLength(16)]
    public string GachaType { get; set; } = "NORMAL";

    /// <summary>TGachaUseCurrencyType：ITEM / ALL。</summary>
    [MaxLength(16)]
    public string UseCurrencyType { get; set; } = "ALL";

    public int UseItemTID { get; set; }
    public int UseItemCount { get; set; }
    public int UseDiamondCount { get; set; }
    public int PityGachaPoint { get; set; }
    public int MaxGachaCount { get; set; }

    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public bool IsEnabled { get; set; }
    public int SortOrder { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>卡池概率项（游戏服读取）。同一卡池同一 CountType 下 Rate 合计 = 10000。</summary>
[Table("gm_gacha_rate")]
public class GachaRate
{
    [Key]
    public long Id { get; set; }

    public int GachaTID { get; set; }

    /// <summary>ONCE / TENTH。</summary>
    [MaxLength(8)]
    public string CountType { get; set; } = "ONCE";

    /// <summary>TGachaRewardType：CHARACTER / MEMORYPIECE。</summary>
    [MaxLength(16)]
    public string RewardType { get; set; } = "CHARACTER";

    /// <summary>品质 1-5。</summary>
    public int QualityValue { get; set; }

    /// <summary>抽到该类型该品质的概率，万分比。</summary>
    public int Rate { get; set; }

    /// <summary>该品质内出 UP 目标的占比，万分比。</summary>
    public int PickUpRate { get; set; }
}

/// <summary>商店商品（游戏服读取）。只覆盖游戏内货币购买，不含任何现金支付字段。</summary>
[Table("gm_shop_product")]
public class ShopProduct
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int ProductID { get; set; }

    public int ShopID { get; set; }

    [MaxLength(60)]
    public string Name { get; set; } = "";

    /// <summary>TProductType：ITEM / REWARD / CHARACTERCOSTUME。</summary>
    [MaxLength(24)]
    public string ProductType { get; set; } = "ITEM";

    public int RewardID { get; set; }
    public int RewardCount { get; set; }
    public int PriceItemID { get; set; }
    public int PriceItemCount { get; set; }

    /// <summary>限购次数，0 = 不限。</summary>
    public int ProductCount { get; set; }

    public bool IsSoldOut { get; set; }
    public bool IsDiscount { get; set; }
    public int DiscountRate { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool IsBonus { get; set; }
    public int BonusAmount { get; set; }
    public int DisplayOrder { get; set; }
    public bool EnablePurchase { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>导入的数值表行数据（247 张 T* 表共用）。</summary>
[Table("gm_table_row")]
public class GameTableRow
{
    [Key]
    public long Id { get; set; }

    [MaxLength(64)]
    public string TableName { get; set; } = "";

    /// <summary>该行首列的值（通常是 ID），便于定位。</summary>
    [MaxLength(128)]
    public string RowKey { get; set; } = "";

    /// <summary>整行内容（JSON 对象文本）。</summary>
    public string Data { get; set; } = "{}";
}

/// <summary>服务器级设置（游戏服读取）。目前只有 Key = "maintenance"，Value 为 MaintenanceConfig 的 JSON。</summary>
[Table("gm_server_setting")]
public class ServerSetting
{
    [Key]
    [MaxLength(64)]
    public string Key { get; set; } = "";

    public string Value { get; set; } = "{}";

    [MaxLength(32)]
    public string? UpdatedBy { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>游戏行为日志（游戏服写入，GM 后台只读）：登录 / 登出 / 交易等。</summary>
[Table("game_log")]
public class GameLog
{
    [Key]
    public long Id { get; set; }

    public long UserUID { get; set; }

    /// <summary>见 GameLogTypes：REGISTER / LOGIN / LOGOUT / GACHA / SHOP / STAGE / ITEM / CURRENCY / MAIL ...</summary>
    [MaxLength(32)]
    public string LogType { get; set; } = "";

    /// <summary>详情（JSON 文本）。</summary>
    public string? Detail { get; set; }

    [MaxLength(64)]
    public string? Ip { get; set; }

    public DateTime CreateTime { get; set; }
}

/// <summary>玩家在线心跳（游戏服写入：登录和 Common/KeepAlive 时 upsert）。</summary>
[Table("player_presence")]
public class PlayerPresence
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long UserUID { get; set; }

    public DateTime LastActiveTime { get; set; }
}

public static class LogModules
{
    public const string Auth = "Auth";
    public const string Player = "Player";
    public const string Ban = "Ban";
    public const string Mail = "Mail";
    public const string GameConfig = "GameConfig";
    public const string Gacha = "Gacha";
    public const string Shop = "Shop";
    public const string Announcement = "Announcement";
    public const string Maintenance = "Maintenance";
    public const string System = "System";

    public static readonly string[] All =
    {
        Auth, Player, Ban, Mail, GameConfig, Gacha, Shop, Announcement, Maintenance, System,
    };
}

public static class GameLogTypes
{
    public const string Login = "LOGIN";

    public static readonly string[] All =
    {
        "REGISTER", Login, "LOGOUT", "GACHA", "SHOP", "STAGE", "ITEM", "CURRENCY", "MAIL", "CHARACTER", "GUILD",
    };
}
