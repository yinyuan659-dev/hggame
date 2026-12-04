using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;

namespace StarSailors.Server.Controllers;

/// <summary>
/// 生成控制器的公共基类。路由 <c>POST /{Controller}/{Action}</c>。
/// 请求信封的解包/响应封包由 <c>ProtobufEnvelopeMiddleware</c> 完成，这里按普通 JSON 收发 *Req/*Res。
/// </summary>
[ApiController]
public abstract class GameControllerBase : ControllerBase
{
    private readonly PacketDispatcher _dispatcher;

    protected GameControllerBase(PacketDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>读取内层 JSON 请求 → 调用已注册处理器 → 返回 TRes（未注册则返回空 TRes）。</summary>
    protected async Task<IActionResult> Dispatch<TReq, TRes>()
        where TReq : new()
        where TRes : new()
    {
        TReq req = await ReadRequestAsync<TReq>();

        object res = null;
        if (_dispatcher.TryGetHandler(typeof(TReq), out var handler))
        {
            res = await handler(HttpContext, req);
        }

        res ??= new TRes();
        return new JsonResult(res);
    }

    private async Task<TReq> ReadRequestAsync<TReq>() where TReq : new()
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var json = await reader.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(json)) return new TReq();
        try
        {
            return JsonConvert.DeserializeObject<TReq>(json) ?? new TReq();
        }
        catch (JsonException)
        {
            return new TReq();
        }
    }
}
