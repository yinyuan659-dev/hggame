using GmPanel.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Services;

/// <summary>
/// 限时封禁到期后把 account.IsBlocked 复位。
/// 游戏服只需要看 account.IsBlocked 这一个布尔值，封禁时长由 GM 后台负责。
/// 只处理由 GM 封禁记录引起的封禁：别的途径置上的 IsBlocked 不会被这里清掉。
/// </summary>
public sealed class BanExpiryService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BanExpiryService> _logger;
    private bool _lastRunFailed;

    public BanExpiryService(IServiceScopeFactory scopeFactory, ILogger<BanExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try
                {
                    var released = await ProcessExpiredAsync(stoppingToken);
                    if (released > 0)
                    {
                        _logger.LogInformation("封禁到期：已自动解除 {Count} 个账号的封禁标记", released);
                    }
                    if (_lastRunFailed)
                    {
                        _lastRunFailed = false;
                        _logger.LogInformation("封禁到期检查已恢复正常");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // 数据库暂时不可用等：下个周期重试。到期的封禁在恢复前会继续生效，所以要让运维看得见。
                    if (!_lastRunFailed)
                    {
                        _lastRunFailed = true;
                        _logger.LogError(ex, "封禁到期检查失败，恢复前到期的封禁不会自动解除；将每 {Seconds} 秒重试", Interval.TotalSeconds);
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // 应用正在停止
        }
    }

    /// <summary>处理所有已到期但尚未处理的封禁记录，返回被解除封禁标记的账号数。</summary>
    public async Task<int> ProcessExpiredAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GmDbContext>();
        var now = DateTime.UtcNow;

        var expired = await db.BanRecords
            .Where(b => !b.IsLifted && !b.ExpiryHandled && b.EndAt != null && b.EndAt <= now)
            .ToListAsync(ct);
        if (expired.Count == 0) return 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var released = 0;
        foreach (var accountUid in expired.Select(b => b.AccountUID).Distinct())
        {
            released += await BanHelper.UnblockIfNoActiveBanAsync(db, accountUid, now, ct);
        }
        foreach (var record in expired)
        {
            record.ExpiryHandled = true;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return released;
    }
}

public static class BanHelper
{
    /// <summary>
    /// 账号已没有任何生效中的封禁记录时，把 account.IsBlocked 置回 false。返回受影响的账号数（0 或 1）。
    /// 调用方应处于事务中，且“当前这条记录已不再生效”的修改要么已提交给数据库，要么本身就是到期记录。
    /// </summary>
    public static Task<int> UnblockIfNoActiveBanAsync(GmDbContext db, long accountUid, DateTime utcNow, CancellationToken ct)
    {
        return db.Accounts
            .Where(a => a.AccountUID == accountUid && a.IsBlocked)
            .Where(a => !db.BanRecords.Any(b =>
                b.AccountUID == accountUid && !b.IsLifted && (b.EndAt == null || b.EndAt > utcNow)))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsBlocked, false), ct);
    }
}
