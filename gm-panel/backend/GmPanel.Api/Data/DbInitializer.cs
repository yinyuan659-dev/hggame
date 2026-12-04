using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace GmPanel.Api.Data;

/// <summary>
/// 启动时的数据库准备工作：
///  1. 确认能连上库；
///  2. 只创建“缺失的表”（不能用 EnsureCreated：库里已有游戏表时它什么都不做）；
///  3. 对比实体映射与库里的实际列，把不一致打到日志；
///  4. 写入首个超级管理员和 TGameConst 的常量键。
/// </summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<GmDbContext>();
        var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("GmPanel.Database");

        await EnsureDatabaseAsync(db, options, logger, ct);
        await EnsureTablesAsync(db, options, logger, ct);
        await SeedInitialAdminAsync(db, provider.GetRequiredService<IOptions<GmOptions>>().Value, logger, ct);
        await SeedGameConstKeysAsync(db, provider.GetRequiredService<GameCatalog>(), ct);

        if (options.SeedDemoData)
        {
            await DemoDataSeeder.SeedAsync(db, provider.GetRequiredService<IOptions<GameOptions>>().Value, logger, ct);
        }
    }

    private static async Task EnsureDatabaseAsync(GmDbContext db, DatabaseOptions options, ILogger logger, CancellationToken ct)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();

        async Task<bool> ExistsAsync()
        {
            try
            {
                return await creator.ExistsAsync(ct);
            }
            catch (Exception ex)
            {
                // 连不上 PostgreSQL 服务本身（库不存在不会走到这里，ExistsAsync 对缺库返回 false）。
                // 等待模式下把连接失败也当作“还没就绪”，继续轮询。
                if (options.WaitForGameTables && !options.CreateGameTablesIfMissing)
                {
                    logger.LogWarning("暂时无法连接 PostgreSQL，将重试：{Message}", ex.Message);
                    return false;
                }
                throw new InvalidOperationException(
                    "无法连接 PostgreSQL。请检查配置项 ConnectionStrings:GameDb（应与游戏服务器使用同一个库）以及数据库服务是否已启动。", ex);
            }
        }

        if (await ExistsAsync()) return;

        // 本地开发：允许 GM 后台自行建库。
        if (options.CreateGameTablesIfMissing)
        {
            await creator.CreateAsync(ct);
            return;
        }

        // 生产：数据库归游戏服务器所有。等待模式下轮询等待游戏服建库，否则友好报错。
        if (!options.WaitForGameTables)
        {
            throw new InvalidOperationException(
                "连接串指向的数据库不存在。GM 后台复用游戏服务器的数据库，请先启动游戏服务器完成建库建表；" +
                "仅本地开发时可设置 Database:CreateGameTablesIfMissing=true，由 GM 后台按相同结构建库建表。");
        }

        logger.LogWarning("数据库尚不存在，等待游戏服务器完成建库（最长 {Timeout}s，每 {Poll}s 检查一次）……",
            options.WaitForGameTablesTimeoutSeconds, options.WaitForGameTablesPollSeconds);

        var deadline = DateTime.UtcNow.AddSeconds(options.WaitForGameTablesTimeoutSeconds);
        var pollDelay = TimeSpan.FromSeconds(Math.Max(1, options.WaitForGameTablesPollSeconds));
        while (true)
        {
            await Task.Delay(pollDelay, ct);
            if (await ExistsAsync())
            {
                logger.LogInformation("检测到数据库已就绪，继续初始化。");
                return;
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new InvalidOperationException(
                    $"等待 {options.WaitForGameTablesTimeoutSeconds}s 后数据库仍不存在。请确认游戏服务器已启动并完成 EF Core 迁移建库，" +
                    "或在本地开发时设置 Database:CreateGameTablesIfMissing=true。");
            }
        }
    }

    private static async Task EnsureTablesAsync(GmDbContext db, DatabaseOptions options, ILogger logger, CancellationToken ct)
    {
        var designModel = db.GetService<IDesignTimeModel>().Model;
        var relationalModel = designModel.GetRelationalModel();

        var gameTables = GmDbContext.GameEntityTypes
            .Select(type => designModel.FindEntityType(type)?.GetTableName())
            .Where(name => name is not null)
            .Select(name => name!)
            .ToHashSet(StringComparer.Ordinal);

        // 生产模式下若游戏表缺失，先轮询等待游戏服务器完成建表（消除启动顺序依赖）。
        var existing = await WaitForGameTablesAsync(db, options, logger, gameTables, ct);

        var missing = relationalModel.Tables.Select(t => t.Name).Where(name => !existing.ContainsKey(name)).ToList();
        var missingGame = missing.Where(gameTables.Contains).ToList();
        var missingGm = missing.Where(name => !gameTables.Contains(name)).ToList();

        if (missingGame.Count > 0 && !options.CreateGameTablesIfMissing)
        {
            throw new InvalidOperationException(
                $"数据库中缺少游戏表：{string.Join(", ", missingGame)}。这些表归游戏服务器所有，请先启动游戏服务器完成建表" +
                "（游戏服已改用 EF Core Migrations，启动时自动 Migrate 建表）；" +
                "或保持 Database:WaitForGameTables=true 让 GM 后台等待游戏服建表；" +
                "仅本地开发时可设置 Database:CreateGameTablesIfMissing=true，由 GM 后台按相同结构创建。");
        }
        if (missingGm.Count > 0 && !options.CreateGmTablesIfMissing)
        {
            throw new InvalidOperationException(
                $"数据库中缺少 GM 后台的表：{string.Join(", ", missingGm)}。请设置 Database:CreateGmTablesIfMissing=true 让后台自动创建。");
        }

        if (missing.Count > 0)
        {
            var toCreate = missing.ToHashSet(StringComparer.Ordinal);
            // 与 EnsureCreated 内部相同的做法：让 EF 生成“从无到有”的全部建表操作，再只保留缺失表相关的那部分
            var operations = db.GetService<IMigrationsModelDiffer>()
                .GetDifferences(null, relationalModel)
                .Where(op => op switch
                {
                    CreateTableOperation create => toCreate.Contains(create.Name),
                    CreateIndexOperation index => toCreate.Contains(index.Table),
                    AddForeignKeyOperation foreignKey => toCreate.Contains(foreignKey.Table),
                    _ => false,
                })
                .ToList();

            var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations, designModel);
            await db.GetService<IMigrationCommandExecutor>()
                .ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>(), ct);

            if (missingGame.Count > 0)
            {
                logger.LogWarning("已按 GM 后台的实体映射创建游戏表：{Tables}（开发模式开关 Database:CreateGameTablesIfMissing）", string.Join(", ", missingGame));
            }
            if (missingGm.Count > 0)
            {
                logger.LogInformation("已创建 GM 后台表：{Tables}", string.Join(", ", missingGm));
            }
        }

        ReportColumnDrift(relationalModel, existing, gameTables, logger);
    }

    /// <summary>
    /// 等待游戏表就绪：生产模式（未开 CreateGameTablesIfMissing，且开了 WaitForGameTables）下，
    /// 轮询数据库直到全部游戏表出现或超时。返回最新的“表→列”快照供后续建表/漂移检查使用。
    /// </summary>
    private static async Task<Dictionary<string, HashSet<string>>> WaitForGameTablesAsync(
        GmDbContext db, DatabaseOptions options, ILogger logger, HashSet<string> gameTables, CancellationToken ct)
    {
        var existing = await ReadExistingColumnsAsync(db, ct);

        bool shouldWait = options.WaitForGameTables && !options.CreateGameTablesIfMissing;
        if (!shouldWait) return existing;

        bool AllGamePresent(Dictionary<string, HashSet<string>> cols)
            => gameTables.All(cols.ContainsKey);

        if (AllGamePresent(existing)) return existing;

        logger.LogWarning("检测到游戏表尚未就绪，等待游戏服务器完成迁移建表（最长 {Timeout}s，每 {Poll}s 检查一次）……",
            options.WaitForGameTablesTimeoutSeconds, options.WaitForGameTablesPollSeconds);

        var deadline = DateTime.UtcNow.AddSeconds(options.WaitForGameTablesTimeoutSeconds);
        var pollDelay = TimeSpan.FromSeconds(Math.Max(1, options.WaitForGameTablesPollSeconds));
        while (true)
        {
            await Task.Delay(pollDelay, ct);
            existing = await ReadExistingColumnsAsync(db, ct);
            if (AllGamePresent(existing))
            {
                logger.LogInformation("检测到全部游戏表已就绪，继续初始化。");
                return existing;
            }
            if (DateTime.UtcNow >= deadline)
            {
                var stillMissing = gameTables.Where(t => !existing.ContainsKey(t)).ToList();
                logger.LogError("等待 {Timeout}s 后仍缺少游戏表：{Tables}", options.WaitForGameTablesTimeoutSeconds, string.Join(", ", stillMissing));
                return existing; // 交回给后续逻辑抛出带表名的友好错误
            }
        }
    }

    /// <summary>库里已存在、但缺少实体映射所需列的表：逐条告警（访问到这些列的接口会报错）。</summary>
    private static void ReportColumnDrift(
        IRelationalModel relationalModel,
        Dictionary<string, HashSet<string>> existing,
        HashSet<string> gameTables,
        ILogger logger)
    {
        foreach (var table in relationalModel.Tables)
        {
            if (!existing.TryGetValue(table.Name, out var actualColumns)) continue; // 本次刚创建的表，必然一致

            var missingColumns = table.Columns.Select(c => c.Name).Where(c => !actualColumns.Contains(c)).ToList();
            if (missingColumns.Count == 0) continue;

            if (gameTables.Contains(table.Name))
            {
                logger.LogWarning(
                    "游戏表 {Table} 缺少列 {Columns}：GM 后台的实体映射（Models/Game/GameEntities.cs）与游戏服不一致，读写这张表的功能会报错，请同步实体定义",
                    table.Name, string.Join(", ", missingColumns));
            }
            else
            {
                logger.LogWarning(
                    "GM 表 {Table} 缺少列 {Columns}：表是旧版本创建的。请手动 ALTER TABLE 补列，或在确认数据可丢弃后删掉该表让后台重建",
                    table.Name, string.Join(", ", missingColumns));
            }
        }
    }

    private static async Task<Dictionary<string, HashSet<string>>> ReadExistingColumnsAsync(GmDbContext db, CancellationToken ct)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = current_schema()";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var table = reader.GetString(0);
                if (!result.TryGetValue(table, out var columns))
                {
                    result[table] = columns = new HashSet<string>(StringComparer.Ordinal);
                }
                columns.Add(reader.GetString(1));
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
        return result;
    }

    private static async Task SeedInitialAdminAsync(GmDbContext db, GmOptions options, ILogger logger, CancellationToken ct)
    {
        if (await db.GmAccounts.AnyAsync(ct)) return;

        var username = string.IsNullOrWhiteSpace(options.InitialAdmin.Username) ? "admin" : options.InitialAdmin.Username.Trim();
        var password = options.InitialAdmin.Password;
        var generated = string.IsNullOrEmpty(password);
        if (generated)
        {
            password = PasswordHasher.GenerateRandomPassword();
        }
        else if (PasswordHasher.ValidateStrength(password) is { } problem)
        {
            throw new InvalidOperationException($"配置项 Gm:InitialAdmin:Password 不符合密码规则：{problem}");
        }

        db.GmAccounts.Add(new GmAccount
        {
            Username = username,
            DisplayName = "超级管理员",
            PasswordHash = PasswordHasher.Hash(password),
            Role = Roles.SuperAdmin,
            IsEnabled = true,
            SecurityStamp = PasswordHasher.NewSecurityStamp(),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        if (generated)
        {
            logger.LogWarning(
                "已创建初始超级管理员。账号：{Username}  密码：{Password}  （随机生成，仅此一次显示，请登录后立即修改）",
                username, password);
        }
        else
        {
            logger.LogInformation("已创建初始超级管理员 {Username}（密码取自配置 Gm:InitialAdmin:Password，请登录后修改）", username);
        }
    }

    /// <summary>保证 gm_game_const 里有全部 TGameConstType 键（新键以 0 值补齐，已有的不动）。</summary>
    private static async Task SeedGameConstKeysAsync(GmDbContext db, GameCatalog catalog, CancellationToken ct)
    {
        var existing = (await db.GameConsts.Select(c => c.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var missing = catalog.GameConstKeys.Where(key => !existing.Contains(key)).ToList();
        if (missing.Count == 0) return;

        db.GameConsts.AddRange(missing.Select(key => new GameConstEntry { Key = key }));
        await db.SaveChangesAsync(ct);
    }
}
