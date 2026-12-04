namespace GmPanel.Api.Infrastructure;

/// <summary>配置节 Jwt。</summary>
public sealed class JwtOptions
{
    /// <summary>HMAC-SHA256 签名密钥，至少 32 字节。生产环境通过环境变量 Jwt__Key 提供。</summary>
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "gm-panel";
    public string Audience { get; set; } = "gm-panel";
    public int ExpireHours { get; set; } = 12;
}

/// <summary>配置节 Gm。</summary>
public sealed class GmOptions
{
    public InitialAdminOptions InitialAdmin { get; set; } = new();
}

public sealed class InitialAdminOptions
{
    public string Username { get; set; } = "admin";

    /// <summary>首次启动（gm_account 为空）时创建的超级管理员密码；留空则随机生成并打印到启动日志。</summary>
    public string Password { get; set; } = "";
}

/// <summary>配置节 Database。</summary>
public sealed class DatabaseOptions
{
    /// <summary>启动时自动创建缺失的 GM 表。</summary>
    public bool CreateGmTablesIfMissing { get; set; } = true;

    /// <summary>
    /// 游戏表缺失时由 GM 后台按相同结构创建（并在库不存在时建库）。
    /// 生产环境保持 false：游戏表应由游戏服务器创建，GM 后台发现缺表会拒绝启动并给出提示。
    /// </summary>
    public bool CreateGameTablesIfMissing { get; set; }

    /// <summary>玩家表为空时写入一批演示数据（仅用于本地体验界面，切勿在正式库开启）。</summary>
    public bool SeedDemoData { get; set; }

    /// <summary>
    /// 生产环境发现游戏表缺失时，是否轮询等待游戏服务器完成迁移建表，而不是立即拒绝启动。
    /// 这样消除启动顺序依赖：GM 后台可以先于游戏服启动，等游戏服 Migrate 建好表后自动继续。
    /// </summary>
    public bool WaitForGameTables { get; set; } = true;

    /// <summary>等待游戏表的最长秒数（超时后才报错退出）。</summary>
    public int WaitForGameTablesTimeoutSeconds { get; set; } = 120;

    /// <summary>每次轮询检查游戏表的间隔秒数。</summary>
    public int WaitForGameTablesPollSeconds { get; set; } = 3;
}

/// <summary>配置节 Game：与游戏服务器约定一致的参数。</summary>
public sealed class GameOptions
{
    /// <summary>多少分钟内有心跳算在线。</summary>
    public int OnlineWindowMinutes { get; set; } = 5;

    /// <summary>运营时区相对 UTC 的小时数，用于统计“今日”。</summary>
    public double UtcOffsetHours { get; set; } = 8;

    public CurrencyTidOptions CurrencyTids { get; set; } = new();
    public UidSegmentOptions UidSegments { get; set; } = new();
}

/// <summary>货币对应的道具 TID（客户端 Shared.Packet.ConstTid）。邮件附件里的货币按这些 TID 写成 RewardItem。</summary>
public sealed class CurrencyTidOptions
{
    /// <summary>ITEM_CURRENCY_GOLD。</summary>
    public int Gold { get; set; } = 1001;

    /// <summary>ITEM_CURRENCY_DIA（免费钻石）。</summary>
    public int Gem { get; set; } = 2001;

    /// <summary>ITEM_STAMINA。</summary>
    public int Stamina { get; set; } = 1;
}

/// <summary>
/// GM 直接给玩家加角色/道具时，为新实例分配 UID 的 GM 专用号段（在号段内取“已用最大值 + 1”）。
///
/// 游戏服的 IdGenerator 用内存计数器分配实例 UID：角色从 TeamPresetConst.CHAR_START_UID（721000000000000000）
/// 向上，道具从 CHAR_START_UID + 4 亿向上，各自占 1 亿个号。GM 后台与游戏服是两个进程，无法共用计数器，
/// 所以默认取各自号段的最后 10%（+9000 万 ~ +1 亿），游戏服从起点分配，实际不会相撞；
/// UID 仍落在客户端校验的 CHAR_START_UID ~ CHAR_END_UID 之内。
/// 如果游戏服调整了号段划分，这里要同步修改。
/// </summary>
public sealed class UidSegmentOptions
{
    public long CharacterStart { get; set; } = 721_000_000_090_000_000L;
    public long CharacterEnd { get; set; } = 721_000_000_099_999_999L;
    public long ItemStart { get; set; } = 721_000_000_490_000_000L;
    public long ItemEnd { get; set; } = 721_000_000_499_999_999L;
}
