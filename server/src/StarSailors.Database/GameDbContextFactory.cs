using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StarSailors.Database;

/// <summary>
/// 设计时工厂：供 `dotnet ef migrations` 使用。
/// 运行时服务端通过 DI 注入实际连接串，这里仅给迁移命令提供可用上下文。
/// 可通过环境变量 STARSAILORS_DB 覆盖默认连接串。
/// </summary>
public class GameDbContextFactory : IDesignTimeDbContextFactory<GameDbContext>
{
    public GameDbContext CreateDbContext(string[] args)
    {
        var conn = Environment.GetEnvironmentVariable("STARSAILORS_DB")
                   ?? "Host=localhost;Port=5432;Database=starsailors;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<GameDbContext>()
            .UseNpgsql(conn)
            .Options;

        return new GameDbContext(options);
    }
}
