using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StarSailors.Server.Services;
using StarSailors.Shared.Proto;

namespace StarSailors.Server.Middleware;

/// <summary>
/// 主游戏服协议信封中间件：
/// 1. 解包：请求体若为 Protobuf <see cref="JsonPacket"/> 信封，取出 PacketID 与内层 JSON；
///    否则（如引导接口的纯 JSON <c>{}</c>）原样作为内层 JSON。随后把请求体替换为内层 JSON 供控制器读取。
/// 2. 封包：缓冲控制器写出的 JSON 响应 → 包回 <see cref="JsonPacket"/>（回填 PacketID）→ 以 Protobuf 字节返回。
/// 3. 兜底：未实现的 /{Controller}/{Action}（404）统一返回 <c>{"ErrorCode":0}</c> 的信封。
/// 例外：<c>/Character/ServerInfo</c> 为引导接口，直接返回裸 Protobuf <see cref="ServerInfo"/>（不走信封）。
/// </summary>
public sealed class ProtobufEnvelopeMiddleware
{
    private const string PacketIdKey = "__PacketID";
    private static readonly Regex GameRoute = new(@"^/[A-Za-z][A-Za-z0-9]*/[A-Za-z][A-Za-z0-9]*$", RegexOptions.Compiled);

    private static readonly string[] SkipPrefixes =
    {
        "/sailor/", "/mirror/", "/provision", "/auth", "/promotion", "/notification",
        "/timezone", "/analytics", "/aas", "/public/", "/healthz",
    };

    private readonly RequestDelegate _next;
    private readonly GameServerOptions _opt;
    private readonly ILogger<ProtobufEnvelopeMiddleware> _logger;

    public ProtobufEnvelopeMiddleware(RequestDelegate next, GameServerOptions opt,
        ILogger<ProtobufEnvelopeMiddleware> logger)
    {
        _next = next;
        _opt = opt;
        _logger = logger;
    }

    public static int GetPacketId(HttpContext ctx)
        => ctx.Items.TryGetValue(PacketIdKey, out var v) && v is int i ? i : 0;

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";

        if (!IsGameRoute(ctx, path))
        {
            await _next(ctx);
            return;
        }

        // 引导接口：返回裸 Protobuf ServerInfo。
        if (path.Equals("/Character/ServerInfo", StringComparison.OrdinalIgnoreCase))
        {
            await WriteServerInfoAsync(ctx);
            return;
        }

        // ---------- 解包 ----------
        int packetId = 0;
        var rawBody = await ReadAllBytesAsync(ctx.Request.Body);
        byte[] innerJson;
        if (rawBody.Length > 0 && JsonPacket.TryParse(rawBody, out var packet))
        {
            packetId = packet.PacketID;
            innerJson = packet.BytesData != null && packet.BytesData.Length > 0
                ? packet.BytesData
                : Encoding.UTF8.GetBytes("{}");
        }
        else
        {
            // 非信封（纯 JSON）或空体
            innerJson = rawBody.Length > 0 ? rawBody : Encoding.UTF8.GetBytes("{}");
        }

        ctx.Request.Body = new MemoryStream(innerJson);
        ctx.Request.ContentLength = innerJson.Length;
        ctx.Request.ContentType = "application/json";
        ctx.Items[PacketIdKey] = packetId;

        // ---------- 缓冲响应 ----------
        var originalBody = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;

        try
        {
            await _next(ctx);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "处理 {Path} 时发生异常", path);
            buffer.SetLength(0);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
        }
        finally
        {
            ctx.Response.Body = originalBody;
        }

        buffer.Position = 0;
        byte[] innerResponse = buffer.ToArray();

        if (ctx.Response.StatusCode == StatusCodes.Status404NotFound || innerResponse.Length == 0)
        {
            innerResponse = Encoding.UTF8.GetBytes("{\"ErrorCode\":0}");
            ctx.Response.StatusCode = StatusCodes.Status200OK;
        }

        // ---------- 封包 ----------
        var outPacket = new JsonPacket { PacketID = packetId, BytesData = innerResponse };
        var outBytes = outPacket.ToByteArray();

        ctx.Response.ContentType = "application/octet-stream";
        ctx.Response.ContentLength = outBytes.Length;
        await ctx.Response.Body.WriteAsync(outBytes, 0, outBytes.Length);
    }

    private async Task WriteServerInfoAsync(HttpContext ctx)
    {
        // 读取 GM 维护配置：维护中则在裸 ServerInfo 里置 IsOutOfService/IsBlock，客户端据此进入维护态。
        MaintenanceInfo maint = MaintenanceInfo.None;
        try
        {
            var gm = ctx.RequestServices.GetService<GmBridge>();
            if (gm != null) maint = await gm.GetMaintenanceAsync(ctx.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取维护配置失败，按未维护返回 ServerInfo");
        }

        var info = new ServerInfo
        {
            ServerType = (int)Shared.Enums.ServerType.Game,
            ServerUID = (int)_opt.ServerUID,
            Ip = _opt.PublicIp,
            Port = _opt.GamePort,
            GameServerUID = (int)_opt.GameServerUID,
            ChatServerUID = (int)_opt.ChatServerUID,
            CurUserCnt = 1,
            MaxUserCnt = _opt.MaxUserCnt,
            ChatServerChannel = _opt.ChatServerChannel,
            IsBlock = maint.IsActive ? 1 : 0,
            NextUpdateTimeTicks = (maint.IsActive && maint.EndAt.HasValue)
                ? maint.EndAt.Value.ToUniversalTime().Ticks
                : DateTime.UtcNow.AddDays(1).Ticks,
            IsOutOfService = maint.IsActive ? 1 : 0,
            ActionType = maint.IsActive ? maint.ActionType : 0,
            ForceAction = 0,
        };
        var bytes = info.ToByteArray();
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/octet-stream";
        ctx.Response.ContentLength = bytes.Length;
        await ctx.Response.Body.WriteAsync(bytes, 0, bytes.Length);
    }

    private static bool IsGameRoute(HttpContext ctx, string path)
    {
        if (!HttpMethods.IsPost(ctx.Request.Method)) return false;
        if (string.IsNullOrEmpty(path)) return false;
        foreach (var p in SkipPrefixes)
        {
            if (path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return GameRoute.IsMatch(path);
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return ms.ToArray();
    }
}
