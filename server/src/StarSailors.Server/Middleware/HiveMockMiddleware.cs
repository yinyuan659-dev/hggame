using Newtonsoft.Json;
using StarSailors.Server.Services;

namespace StarSailors.Server.Middleware;

/// <summary>
/// Hive SDK 平台 Mock：在同一服务器上处理 Hive 相关请求。
/// - provision/*   → 成功（含维护/协议/初始化）
/// - auth/*        → Guest 登录 token
/// - promotion/*   → 空活动列表
/// - timezone      → CN / Asia/Shanghai
/// - notification / analytics / aas / 其它已知平台路径 → 成功
/// 未匹配的路径交由后续中间件（游戏信封 / CDN / 兜底）处理。
/// </summary>
public sealed class HiveMockMiddleware
{
    private readonly RequestDelegate _next;
    private readonly GameServerOptions _opt;

    public HiveMockMiddleware(RequestDelegate next, GameServerOptions opt)
    {
        _next = next;
        _opt = opt;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = (ctx.Request.Path.Value ?? "").ToLowerInvariant();

        // request_logger 镜像格式：/mirror/{host}，按原始 host 判定。
        if (path.StartsWith("/mirror/"))
        {
            var host = path.Substring("/mirror/".Length);
            if (await HandleByHostAsync(ctx, host)) return;
        }

        if (path.StartsWith("/provision"))
        {
            await WriteJsonAsync(ctx, ProvisionResponse());
            return;
        }
        if (path.StartsWith("/auth") || path == "/idp")
        {
            await WriteJsonAsync(ctx, AuthResponse());
            return;
        }
        if (path.StartsWith("/promotion"))
        {
            await WriteJsonAsync(ctx, PromotionResponse());
            return;
        }
        if (path.StartsWith("/timezone") || path.Contains("getcountrycodebyip"))
        {
            await WriteJsonAsync(ctx, TimezoneResponse());
            return;
        }
        if (path.StartsWith("/notification") || path.StartsWith("/analytics") || path.StartsWith("/aas"))
        {
            await WriteJsonAsync(ctx, new { resultCode = 0, result = "ok" });
            return;
        }

        await _next(ctx);
    }

    private async Task<bool> HandleByHostAsync(HttpContext ctx, string host)
    {
        if (host.Contains("provision")) { await WriteJsonAsync(ctx, ProvisionResponse()); return true; }
        if (host.Contains("auth")) { await WriteJsonAsync(ctx, AuthResponse()); return true; }
        if (host.Contains("promotion")) { await WriteJsonAsync(ctx, PromotionResponse()); return true; }
        if (host.Contains("timezone")) { await WriteJsonAsync(ctx, TimezoneResponse()); return true; }
        if (host.Contains("notification") || host.Contains("analytics") || host.Contains("aas"))
        {
            await WriteJsonAsync(ctx, new { resultCode = 0, result = "ok" });
            return true;
        }
        // sailor-live-game / sailor-fn 等交给后续中间件
        return false;
    }

    private object ProvisionResponse() => new
    {
        resultCode = 0,
        result = "ok",
        is_maintenance = false,
        is_update = false,
        is_show = false,
        maintenance = (object)null,
        agreement = new { needAgreement = false },
    };

    private object AuthResponse() => new
    {
        resultCode = 0,
        result = "ok",
        did = Guid.NewGuid().ToString("N"),
        vid = Guid.NewGuid().ToString("N"),
        access_token = Guid.NewGuid().ToString("N"),
        player_id = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        player_token = Guid.NewGuid().ToString("N"),
        login_type = "guest",
        is_auto_sign_in = true,
    };

    private object PromotionResponse() => new
    {
        resultCode = 0,
        result = "ok",
        promotion = Array.Empty<object>(),
        news = Array.Empty<object>(),
        banners = Array.Empty<object>(),
    };

    private object TimezoneResponse() => new
    {
        resultCode = 0,
        country = _opt.Timezone.CountryCode,
        country_code = _opt.Timezone.CountryCode,
        timezone = _opt.Timezone.Timezone,
    };

    private static async Task WriteJsonAsync(HttpContext ctx, object obj)
    {
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        var json = JsonConvert.SerializeObject(obj);
        await ctx.Response.WriteAsync(json);
    }
}
