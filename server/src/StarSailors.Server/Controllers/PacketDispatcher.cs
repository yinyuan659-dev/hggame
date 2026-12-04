using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace StarSailors.Server.Controllers;

/// <summary>
/// 按请求包类型路由到业务处理器。生成的 partial 控制器通过
/// <c>Dispatch&lt;TReq, TRes&gt;()</c> 调用本分发器；未注册处理器的接口统一返回空 TRes（ErrorCode=0）。
/// 单例。处理器内部可从 <see cref="HttpContext.RequestServices"/> 解析作用域服务（如数据库、PlayerService）。
/// </summary>
public sealed class PacketDispatcher
{
    private readonly Dictionary<Type, Func<HttpContext, object, Task<object>>> _handlers = new();

    public void Register<TReq>(Func<HttpContext, TReq, Task<object>> handler)
        => _handlers[typeof(TReq)] = (ctx, req) => handler(ctx, (TReq)req);

    public bool TryGetHandler(Type reqType, out Func<HttpContext, object, Task<object>> handler)
        => _handlers.TryGetValue(reqType, out handler);
}
