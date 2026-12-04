using System.Text;
using System.Text.Json.Serialization;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

// 日志里有中文：不管控制台代码页是什么，统一按 UTF-8 输出（否则重定向到文件时中文会变成问号）
Console.OutputEncoding = Encoding.UTF8;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- 配置
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.Configure<GmOptions>(builder.Configuration.GetSection("Gm"));
builder.Services.Configure<GameOptions>(builder.Configuration.GetSection("Game"));
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));

var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (Encoding.UTF8.GetByteCount(jwtOptions.Key ?? "") < 32)
{
    throw new InvalidOperationException(
        "配置项 Jwt:Key 未设置或长度不足 32 字节。请通过环境变量 Jwt__Key（或 appsettings.Production.json）提供一个随机的签名密钥。");
}

var connectionString = builder.Configuration.GetConnectionString("GameDb");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("缺少配置项 ConnectionStrings:GameDb（应与游戏服务器使用同一个 PostgreSQL 库）。");
}

// ---------------------------------------------------------------- 服务
builder.Services.AddDbContext<GmDbContext>(options => options.UseNpgsql(connectionString));

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<GameCatalog>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<OperationLogger>();
builder.Services.AddScoped<MaintenanceService>();

builder.Services.AddSingleton<SystemMetricsService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<SystemMetricsService>());
builder.Services.AddHostedService<BanExpiryService>();

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        // 前端把 64 位 ID 当字符串传，这里允许从字符串读数字
        options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.AllowReadingFromString;
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        // 参数校验失败统一返回 { message }，与业务错误的格式一致
        options.InvalidModelStateResponseFactory = context =>
        {
            var error = context.ModelState
                .Where(entry => entry.Value is { Errors.Count: > 0 })
                .Select(entry => new { Field = entry.Key, Message = entry.Value!.Errors[0].ErrorMessage })
                .FirstOrDefault();

            // 我们自己写的校验提示是中文；框架生成的绑定错误（类型不对、JSON 非法等）是英文，换成通用提示
            var isOwnMessage = error is not null && error.Message.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF);
            var message = isOwnMessage
                ? error!.Message
                : string.IsNullOrEmpty(error?.Field) ? "请求参数格式不正确" : $"请求参数格式不正确：{error!.Field}";
            return new BadRequestObjectResult(new { message });
        };
    });

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // 保留 sub / name / role 原始 claim 名
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
            RoleClaimType = "role",
        };
        options.Events = new JwtBearerEvents
        {
            // 每次请求都核对账号现状：被禁用、被删除、改过密码或角色的账号，旧 token 立即失效
            OnTokenValidated = async context =>
            {
                var principal = context.Principal!;
                var db = context.HttpContext.RequestServices.GetRequiredService<GmDbContext>();
                var account = await db.GmAccounts.AsNoTracking()
                    .Where(a => a.Id == principal.GetGmId())
                    .Select(a => new { a.IsEnabled, a.SecurityStamp, a.Role })
                    .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                var stamp = principal.FindFirst(ClaimsPrincipalExtensions.StampClaim)?.Value;
                if (account is null || !account.IsEnabled || account.SecurityStamp != stamp || account.Role != principal.GetGmRole())
                {
                    context.Fail("登录已失效");
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new { message = "登录已失效，请重新登录" });
                }
            },
            OnForbidden = async context =>
            {
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { message = "当前账号没有权限执行该操作（只读账号不能修改数据）" });
                }
            },
        };
    });
builder.Services.AddAuthorization();

var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));
}

// 部署在 Nginx 等反向代理后面时，从 X-Forwarded-For 取真实客户端 IP（默认只信任本机代理）
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();

// ---------------------------------------------------------------- 数据库初始化
await DbInitializer.InitializeAsync(app.Services);

// ---------------------------------------------------------------- 管线
app.UseForwardedHeaders();
app.UseMiddleware<ApiExceptionMiddleware>();

// 可选：把前端 `npm run build` 的产物放到 backend/wwwroot，由本服务一并托管
var webRoot = app.Environment.WebRootPath;
var hasFrontend = !string.IsNullOrEmpty(webRoot) && File.Exists(Path.Combine(webRoot, "index.html"));
if (hasFrontend)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

if (corsOrigins.Length > 0)
{
    app.UseCors();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Map("/api/{**path}", () => Results.NotFound(new { message = "接口不存在" }));
if (hasFrontend)
{
    app.MapFallbackToFile("index.html");
}

app.Run();
