using Newtonsoft.Json;
using StarSailors.Server.Services;

namespace StarSailors.Server.Middleware;

/// <summary>
/// CDN 静态文件处理：
/// - /sailor/serverinfo/serverinfo.json → 返回本服配置（指向自建 Game/Chat 服）。
/// - /sailor/tabledata/* 与 /sailor/serverdata/* → 优先本地文件（CdnLocalRoot），缺失则反代上游 CDN。
/// - 其它 /sailor/* → 同上本地优先 + 反代兜底。
/// </summary>
public sealed class CdnMiddleware
{
    private readonly RequestDelegate _next;
    private readonly GameServerOptions _opt;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<CdnMiddleware> _logger;

    public CdnMiddleware(RequestDelegate next, GameServerOptions opt, IHttpClientFactory httpFactory,
        IWebHostEnvironment env, ILogger<CdnMiddleware> logger)
    {
        _next = next;
        _opt = opt;
        _httpFactory = httpFactory;
        _env = env;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (!path.StartsWith("/sailor/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(ctx);
            return;
        }

        // 本服 serverinfo：动态生成，指向自建服务器。
        if (path.EndsWith("/serverinfo/serverinfo.json", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/sailor/serverinfo/serverinfo.json", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx, BuildServerInfo());
            return;
        }

        // 其它静态：本地优先。
        var localPath = ResolveLocalPath(path);
        if (localPath != null && File.Exists(localPath))
        {
            var contentType = GuessContentType(localPath);
            ctx.Response.ContentType = contentType;
            await ctx.Response.SendFileAsync(localPath);
            return;
        }

        // 反代上游。
        if (await TryProxyUpstreamAsync(ctx, path)) return;

        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    private object BuildServerInfo() => new
    {
        LiveVersion = new
        {
            Android = _opt.AppVersionName,
            iOS = _opt.AppVersionName,
            PC = _opt.AppVersionName,
        },
        LiveServerInfo = new
        {
            BuildType = "Live",
            ServerURL = _opt.PublicIp,
            ServerPort = _opt.GamePort,
            ChattingServerURL = _opt.ChatServerIp,
            ChattingServerPort = _opt.ChatServerPort,
        },
        ReviewServerInfo = new
        {
            BuildType = "Review",
            ServerURL = _opt.PublicIp,
            ServerPort = _opt.GamePort,
            ChattingServerURL = _opt.ChatServerIp,
            ChattingServerPort = _opt.ChatServerPort,
        },
        ServerInfo = new
        {
            Android = new { },
            iOS = new { },
            PC = new { },
        },
    };

    private string ResolveLocalPath(string path)
    {
        // /sailor/xxx → {ContentRoot}/{CdnLocalRoot}/sailor/xxx
        var rel = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        var root = Path.IsPathRooted(_opt.CdnLocalRoot)
            ? _opt.CdnLocalRoot
            : Path.Combine(_env.ContentRootPath, _opt.CdnLocalRoot);
        var full = Path.GetFullPath(Path.Combine(root, rel));
        // 防目录穿越
        var rootFull = Path.GetFullPath(root);
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private async Task<bool> TryProxyUpstreamAsync(HttpContext ctx, string path)
    {
        if (string.IsNullOrEmpty(_opt.CdnUpstream)) return false;
        try
        {
            var url = _opt.CdnUpstream.TrimEnd('/') + path + ctx.Request.QueryString;
            var client = _httpFactory.CreateClient("cdn");
            using var upstream = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            ctx.Response.StatusCode = (int)upstream.StatusCode;
            if (upstream.Content.Headers.ContentType != null)
                ctx.Response.ContentType = upstream.Content.Headers.ContentType.ToString();
            await upstream.Content.CopyToAsync(ctx.Response.Body);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CDN 反代失败: {Path}", path);
            return false;
        }
    }

    private static string GuessContentType(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        return ext switch
        {
            ".json" => "application/json; charset=utf-8",
            ".hash" => "text/plain; charset=utf-8",
            ".txt" => "text/plain; charset=utf-8",
            ".bundle" => "application/octet-stream",
            _ => "application/octet-stream",
        };
    }

    private static async Task WriteJsonAsync(HttpContext ctx, object obj)
    {
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonConvert.SerializeObject(obj, Formatting.Indented));
    }
}
