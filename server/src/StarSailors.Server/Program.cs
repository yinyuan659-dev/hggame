using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using StarSailors.Database;
using StarSailors.Server.Controllers;
using StarSailors.Server.Middleware;
using StarSailors.Server.Services;

var builder = WebApplication.CreateBuilder(args);

// ---------------- 配置 ----------------
var gameOptions = new GameServerOptions();
builder.Configuration.GetSection("GameServer").Bind(gameOptions);
builder.Services.AddSingleton(gameOptions);

// ---------------- 数据库 ----------------
var connString = builder.Configuration.GetConnectionString("GameDb")
                 ?? "Host=127.0.0.1;Port=5432;Database=starsailors;Username=postgres;Password=postgres";
builder.Services.AddDbContext<GameDbContext>(opt => opt.UseNpgsql(connString));

// ---------------- 服务 ----------------
builder.Services.AddSingleton<IdGenerator>();
builder.Services.AddScoped<PlayerService>();
builder.Services.AddScoped<GmBridge>();
builder.Services.AddScoped<RewardService>();
builder.Services.AddScoped<ShopService>();
builder.Services.AddScoped<GachaService>();
builder.Services.AddHttpClient("cdn");

// 包分发器（单例）：注册核心接口处理器，其余接口由控制器基类返回空 TRes。
var dispatcher = new PacketDispatcher();
GameHandlers.Register(dispatcher);
builder.Services.AddSingleton(dispatcher);

// ---------------- MVC + Newtonsoft ----------------
builder.Services.AddControllers()
    .AddNewtonsoftJson(o =>
    {
        // 载荷使用 Newtonsoft（与客户端一致）。保持 PascalCase 字段名（与元数据精确一致），不转 camelCase。
        o.SerializerSettings.ContractResolver = new Newtonsoft.Json.Serialization.DefaultContractResolver();
        o.SerializerSettings.NullValueHandling = NullValueHandling.Ignore;
        o.SerializerSettings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore;
    });

builder.Services.AddLogging();

var app = builder.Build();

// ---------------- 数据库初始化 ----------------
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        // 用 EF Core Migrations 建表/升级（代替 EnsureCreated），统一建表职责、消除启动顺序依赖。
        await db.Database.MigrateAsync();
        logger.LogInformation("数据库迁移已应用，表结构就绪");

        // 从数据库恢复各实例号段计数器，避免重启后与既有行撞主键。
        var ids = scope.ServiceProvider.GetRequiredService<IdGenerator>();
        ids.Initialize(db);
        logger.LogInformation("UID 号段计数器已从数据库初始化");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "数据库初始化失败（服务器仍将启动，接口在无 DB 时可能降级）");
    }
}

// ---------------- 中间件管线 ----------------
app.UseRouting();

// 1) CDN 静态文件 / 反代
app.UseMiddleware<CdnMiddleware>();
// 2) Hive 平台 Mock
app.UseMiddleware<HiveMockMiddleware>();
// 3) 主游戏协议信封（解包/封包 + 兜底）
app.UseMiddleware<ProtobufEnvelopeMiddleware>();

app.MapControllers();

// 健康检查
app.MapGet("/healthz", () => Results.Ok(new { status = "ok", ts = DateTime.UtcNow }));

// 未知路径 → 200 OK（Hive SDK 兼容要求）
app.MapFallback(async ctx =>
{
    ctx.Response.StatusCode = StatusCodes.Status200OK;
    ctx.Response.ContentType = "application/json; charset=utf-8";
    await ctx.Response.WriteAsync("{}");
});

app.Run();
