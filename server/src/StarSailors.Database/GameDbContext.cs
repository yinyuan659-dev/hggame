using Microsoft.EntityFrameworkCore;
using StarSailors.Database.Entities;

namespace StarSailors.Database;

/// <summary>EF Core + PostgreSQL 游戏数据库上下文。</summary>
public class GameDbContext : DbContext
{
    public GameDbContext(DbContextOptions<GameDbContext> options) : base(options)
    {
    }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PlayerCharacter> Characters => Set<PlayerCharacter>();
    public DbSet<InventoryItem> Inventory => Set<InventoryItem>();
    public DbSet<StageProgress> StageProgresses => Set<StageProgress>();
    public DbSet<MailEntity> Mails => Set<MailEntity>();
    public DbSet<QuestProgress> Quests => Set<QuestProgress>();
    public DbSet<GachaHistory> GachaHistories => Set<GachaHistory>();
    public DbSet<ShopPurchase> ShopPurchases => Set<ShopPurchase>();
    public DbSet<GachaState> GachaStates => Set<GachaState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Account>(e =>
        {
            e.HasIndex(x => x.Token);
            e.HasIndex(x => x.DID);
        });

        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(x => x.AccountUID);
            e.HasIndex(x => x.SUID);
            e.HasOne(x => x.Account)
                .WithMany(a => a.Users)
                .HasForeignKey(x => x.AccountUID)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerCharacter>().HasIndex(x => x.UserUID);
        modelBuilder.Entity<InventoryItem>(e =>
        {
            e.HasIndex(x => x.UserUID);
            e.HasIndex(x => new { x.UserUID, x.Kind });
        });
        modelBuilder.Entity<StageProgress>().HasIndex(x => new { x.UserUID, x.StageTID }).IsUnique();
        modelBuilder.Entity<MailEntity>().HasIndex(x => x.UserUID);
        modelBuilder.Entity<QuestProgress>().HasIndex(x => x.UserUID);
        modelBuilder.Entity<GachaHistory>().HasIndex(x => x.UserUID);
        modelBuilder.Entity<ShopPurchase>().HasIndex(x => new { x.UserUID, x.ProductTID }).IsUnique();
        modelBuilder.Entity<GachaState>().HasIndex(x => new { x.UserUID, x.GachaTID }).IsUnique();
    }
}
