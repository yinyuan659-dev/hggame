using GmPanel.Api.Models.Game;
using GmPanel.Api.Models.Gm;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Data;

/// <summary>
/// GM 后台的数据库上下文：同一个 PostgreSQL 库里的游戏表（归游戏服所有）+ GM 自有表。
/// </summary>
public class GmDbContext : DbContext
{
    public GmDbContext(DbContextOptions<GmDbContext> options) : base(options)
    {
    }

    // ----- 游戏服的表 -----
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PlayerCharacter> Characters => Set<PlayerCharacter>();
    public DbSet<InventoryItem> Inventory => Set<InventoryItem>();
    public DbSet<StageProgress> StageProgresses => Set<StageProgress>();
    public DbSet<MailEntity> Mails => Set<MailEntity>();
    public DbSet<QuestProgress> Quests => Set<QuestProgress>();
    public DbSet<GachaHistory> GachaHistories => Set<GachaHistory>();

    // ----- GM 自有表 -----
    public DbSet<GmAccount> GmAccounts => Set<GmAccount>();
    public DbSet<GmOperationLog> GmOperationLogs => Set<GmOperationLog>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<BanRecord> BanRecords => Set<BanRecord>();
    public DbSet<GmMail> GmMails => Set<GmMail>();
    public DbSet<MailTemplate> MailTemplates => Set<MailTemplate>();
    public DbSet<GameConstEntry> GameConsts => Set<GameConstEntry>();
    public DbSet<GachaBanner> GachaBanners => Set<GachaBanner>();
    public DbSet<GachaRate> GachaRates => Set<GachaRate>();
    public DbSet<ShopProduct> ShopProducts => Set<ShopProduct>();
    public DbSet<GameTableRow> GameTableRows => Set<GameTableRow>();
    public DbSet<ServerSetting> ServerSettings => Set<ServerSetting>();
    public DbSet<GameLog> GameLogs => Set<GameLog>();
    public DbSet<PlayerPresence> PlayerPresences => Set<PlayerPresence>();

    /// <summary>归游戏服所有的实体类型（建表开关、结构检查按这个区分）。</summary>
    public static readonly IReadOnlySet<Type> GameEntityTypes = new HashSet<Type>
    {
        typeof(Account), typeof(User), typeof(PlayerCharacter), typeof(InventoryItem),
        typeof(StageProgress), typeof(MailEntity), typeof(QuestProgress), typeof(GachaHistory),
    };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ---------- 游戏表：索引、外键与 StarSailors.Database.GameDbContext 保持一致 ----------
        modelBuilder.Entity<Account>(e =>
        {
            e.HasIndex(x => x.Token);
            e.HasIndex(x => x.DID);
        });

        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(x => x.AccountUID);
            e.HasIndex(x => x.SUID);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerCharacter>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InventoryItem>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasIndex(x => new { x.UserUID, x.Kind });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StageProgress>(e =>
        {
            e.HasIndex(x => new { x.UserUID, x.StageTID }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MailEntity>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QuestProgress>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GachaHistory>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserUID).OnDelete(DeleteBehavior.Cascade);
        });

        // ---------- GM 表 ----------
        // GM 表不对游戏表建外键：游戏服删号/合服时不应被后台的记录卡住，日志类数据也需要在玩家删除后保留。
        modelBuilder.Entity<GmAccount>().HasIndex(x => x.Username).IsUnique();

        modelBuilder.Entity<GmOperationLog>(e =>
        {
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => new { x.Module, x.CreatedAt });
            e.HasIndex(x => new { x.TargetType, x.TargetId });
        });

        modelBuilder.Entity<Announcement>().HasIndex(x => new { x.IsPublished, x.StartAt });

        modelBuilder.Entity<BanRecord>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasIndex(x => x.AccountUID);
            e.HasIndex(x => new { x.IsLifted, x.EndAt });
        });

        modelBuilder.Entity<GmMail>().HasIndex(x => x.CreatedAt);
        modelBuilder.Entity<MailTemplate>().HasIndex(x => x.Name).IsUnique();

        modelBuilder.Entity<GachaRate>().HasIndex(x => x.GachaTID);
        modelBuilder.Entity<ShopProduct>().HasIndex(x => x.ShopID);
        modelBuilder.Entity<GameTableRow>().HasIndex(x => new { x.TableName, x.Id });

        modelBuilder.Entity<GameLog>(e =>
        {
            e.HasIndex(x => x.CreateTime);
            e.HasIndex(x => new { x.UserUID, x.CreateTime });
            e.HasIndex(x => new { x.LogType, x.CreateTime });
        });

        modelBuilder.Entity<PlayerPresence>().HasIndex(x => x.LastActiveTime);
    }
}
