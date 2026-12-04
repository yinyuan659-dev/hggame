using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;

namespace GmPanel.Api.Services;

/// <summary>
/// 记录 GM 操作日志。只把日志实体加入当前 DbContext，不单独提交：
/// 由调用方的 SaveChangesAsync 与业务修改一起落库，保证“改了数据就一定有日志”。
/// </summary>
public sealed class OperationLogger
{
    private readonly GmDbContext _db;
    private readonly IHttpContextAccessor _accessor;

    public OperationLogger(GmDbContext db, IHttpContextAccessor accessor)
    {
        _db = db;
        _accessor = accessor;
    }

    /// <param name="module">LogModules 中的模块名</param>
    /// <param name="action">动作代码，如 ModifyCurrency</param>
    /// <param name="summary">给人看的一句话描述</param>
    /// <param name="targetType">操作对象类型，如 Player</param>
    /// <param name="targetId">操作对象 ID</param>
    /// <param name="detail">结构化详情，序列化为 JSON 保存</param>
    /// <param name="actor">显式指定操作人（登录接口此时还没有登录态）</param>
    public void Log(
        string module,
        string action,
        string summary,
        string? targetType = null,
        string? targetId = null,
        object? detail = null,
        GmAccount? actor = null)
    {
        var context = _accessor.HttpContext;
        var user = context?.User;

        _db.GmOperationLogs.Add(new GmOperationLog
        {
            GmAccountId = actor?.Id ?? user?.GetGmId() ?? 0,
            GmUsername = actor?.Username ?? user?.GetGmUsername() ?? "",
            Module = module,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Summary = summary,
            Detail = detail is null ? null : JsonText.Serialize(detail),
            Ip = context?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = DateTime.UtcNow,
        });
    }
}
