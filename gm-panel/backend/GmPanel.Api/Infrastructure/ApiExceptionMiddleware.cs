using System.Data.Common;
using Npgsql;

namespace GmPanel.Api.Infrastructure;

/// <summary>
/// 统一错误出口：所有失败都返回 { "message": "..." }，前端直接把 message 展示给操作者。
/// </summary>
public sealed class ApiExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ApiExceptionMiddleware> _logger;

    public ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ApiException ex)
        {
            await WriteAsync(context, ex.StatusCode, ex.Message);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // 客户端主动断开（切页、取消请求），不是服务端错误，无需响应也无需记录
        }
        catch (Exception ex)
        {
            var (status, message) = Classify(ex);
            _logger.LogError(ex, "请求处理失败：{Method} {Path} -> {Status}", context.Request.Method, context.Request.Path, status);
            if (context.Response.HasStarted)
            {
                // 响应已经开始发送，无法再改写成错误 JSON；抛出让服务器中断连接
                throw;
            }
            await WriteAsync(context, status, message);
        }
    }

    /// <summary>把数据库相关异常翻译成操作者能看懂的提示；其余归为 500。</summary>
    private static (int Status, string Message) Classify(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case PostgresException pg when pg.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn:
                    return (StatusCodes.Status500InternalServerError,
                        $"数据库结构与后台不一致（{pg.MessageText}）。请确认游戏服务器已建表，并检查 GM 后台启动日志中的结构检查结果。");
                case PostgresException pg:
                    return (StatusCodes.Status500InternalServerError, $"数据库执行出错（{pg.SqlState}）：{pg.MessageText}");
                case NpgsqlException:
                case DbException:
                case TimeoutException:
                    return (StatusCodes.Status503ServiceUnavailable, "无法连接数据库，请检查 PostgreSQL 是否可用以及连接串配置");
            }
        }
        return (StatusCodes.Status500InternalServerError, "服务器内部错误，请查看 GM 后台服务端日志");
    }

    private static Task WriteAsync(HttpContext context, int status, string message)
    {
        if (context.Response.HasStarted) return Task.CompletedTask;
        context.Response.Clear();
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { message });
    }
}
