using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GmPanel.Api.Controllers;

public sealed record DashboardOverviewDto(
    int OnlinePlayers,
    /// <summary>Heartbeat：按游戏服上报的心跳统计；LastLogin：游戏服尚未上报心跳，按最近登录时间估算。</summary>
    string OnlineSource,
    int OnlineWindowMinutes,
    int TodayRegistrations,
    int TotalRegistrations,
    /// <summary>今日登录过的玩家数（取自 game_user.LastLoginTime，始终可用）。</summary>
    int TodayLoginPlayers,
    /// <summary>游戏服是否写入过登录日志；为 false 时 TodayLogins / TotalLogins 没有数据来源。</summary>
    bool LoginLogAvailable,
    int TodayLogins,
    int TotalLogins,
    int ActiveBans,
    bool MaintenanceActive,
    DateTime ServerTime);

public sealed record ServerStatusDto(
    double? CpuUsagePercent,
    int CpuCores,
    long MemoryTotalBytes,
    long MemoryUsedBytes,
    double? MemoryUsagePercent,
    long ProcessMemoryBytes,
    long UptimeSeconds,
    DateTime StartedAt,
    string MachineName,
    string OsDescription,
    string RuntimeVersion,
    string Environment,
    bool DatabaseOk,
    long? DatabaseLatencyMs,
    DateTime ServerTime);

public sealed record TrendPointDto(string Date, int Registrations, int Logins, int ActivePlayers);

public sealed record OperationLogDto(
    long Id,
    string GmUsername,
    string Module,
    string Action,
    string? TargetType,
    string? TargetId,
    string Summary,
    string? Detail,
    string? Ip,
    DateTime CreatedAt)
{
    public static OperationLogDto From(GmOperationLog log) => new(
        log.Id, log.GmUsername, log.Module, log.Action, log.TargetType, log.TargetId, log.Summary, log.Detail, log.Ip, log.CreatedAt);
}

/// <summary>仪表盘数据。</summary>
[Route("api/dashboard")]
public sealed class DashboardController : ApiControllerBase
{
    private readonly GmDbContext _db;
    private readonly GameOptions _game;
    private readonly SystemMetricsService _metrics;
    private readonly MaintenanceService _maintenance;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<DashboardController> _logger;

    public DashboardController(
        GmDbContext db,
        IOptions<GameOptions> game,
        SystemMetricsService metrics,
        MaintenanceService maintenance,
        IHostEnvironment environment,
        ILogger<DashboardController> logger)
    {
        _db = db;
        _game = game.Value;
        _metrics = metrics;
        _maintenance = maintenance;
        _environment = environment;
        _logger = logger;
    }

    [HttpGet("overview")]
    public async Task<DashboardOverviewDto> Overview(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var todayStart = QueryHelpers.TodayStartUtc(now, _game.UtcOffsetHours);
        var window = Math.Max(1, _game.OnlineWindowMinutes);
        var onlineSince = now.AddMinutes(-window);

        // 在线人数：游戏服上报过心跳就以心跳为准；否则退回按“最近登录时间”估算，并在响应里标明来源
        var hasHeartbeat = await _db.PlayerPresences.AnyAsync(ct);
        var online = hasHeartbeat
            ? await _db.PlayerPresences.CountAsync(p => p.LastActiveTime >= onlineSince, ct)
            : await _db.Users.CountAsync(u => u.LastLoginTime >= onlineSince, ct);

        var loginLogs = _db.GameLogs.Where(l => l.LogType == GameLogTypes.Login);
        var loginLogAvailable = await loginLogs.AnyAsync(ct);

        return new DashboardOverviewDto(
            OnlinePlayers: online,
            OnlineSource: hasHeartbeat ? "Heartbeat" : "LastLogin",
            OnlineWindowMinutes: window,
            TodayRegistrations: await _db.Users.CountAsync(u => u.CreateTime >= todayStart, ct),
            TotalRegistrations: await _db.Users.CountAsync(ct),
            TodayLoginPlayers: await _db.Users.CountAsync(u => u.LastLoginTime >= todayStart, ct),
            LoginLogAvailable: loginLogAvailable,
            TodayLogins: loginLogAvailable ? await loginLogs.CountAsync(l => l.CreateTime >= todayStart, ct) : 0,
            TotalLogins: loginLogAvailable ? await loginLogs.CountAsync(ct) : 0,
            ActiveBans: await _db.BanRecords.CountAsync(b => !b.IsLifted && (b.EndAt == null || b.EndAt > now), ct),
            MaintenanceActive: await _maintenance.IsActiveAsync(ct),
            ServerTime: now);
    }

    [HttpGet("server-status")]
    public async Task<ServerStatusDto> ServerStatus(CancellationToken ct)
    {
        var snapshot = _metrics.Current;
        var (databaseOk, latency) = await ProbeDatabaseAsync(ct);
        var now = DateTime.UtcNow;

        using var process = Process.GetCurrentProcess();
        return new ServerStatusDto(
            snapshot.CpuUsagePercent,
            Environment.ProcessorCount,
            snapshot.MemoryTotalBytes,
            snapshot.MemoryUsedBytes,
            snapshot.MemoryUsagePercent,
            process.WorkingSet64,
            (long)(now - _metrics.ProcessStartTimeUtc).TotalSeconds,
            _metrics.ProcessStartTimeUtc,
            Environment.MachineName,
            RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription,
            _environment.EnvironmentName,
            databaseOk,
            latency,
            now);
    }

    /// <summary>最近 N 天每天的注册数、登录次数、活跃玩家数（后两项来自游戏服写入的登录日志）。</summary>
    [HttpGet("trend")]
    public async Task<List<TrendPointDto>> Trend([FromQuery, Range(1, 60, ErrorMessage = "天数必须在 1 到 60 之间")] int days = 7, CancellationToken ct = default)
    {
        var todayStart = QueryHelpers.TodayStartUtc(DateTime.UtcNow, _game.UtcOffsetHours);
        var result = new List<TrendPointDto>(days);

        for (var i = days - 1; i >= 0; i--)
        {
            var from = todayStart.AddDays(-i);
            var to = from.AddDays(1);

            var registrations = await _db.Users.CountAsync(u => u.CreateTime >= from && u.CreateTime < to, ct);
            var logins = _db.GameLogs.Where(l => l.LogType == GameLogTypes.Login && l.CreateTime >= from && l.CreateTime < to);
            var loginCount = await logins.CountAsync(ct);
            var activePlayers = loginCount == 0 ? 0 : await logins.Select(l => l.UserUID).Distinct().CountAsync(ct);

            var localDate = from.AddHours(_game.UtcOffsetHours);
            result.Add(new TrendPointDto(localDate.ToString("yyyy-MM-dd"), registrations, loginCount, activePlayers));
        }
        return result;
    }

    [HttpGet("recent-logs")]
    public async Task<List<OperationLogDto>> RecentLogs([FromQuery, Range(1, 50, ErrorMessage = "条数必须在 1 到 50 之间")] int count = 10, CancellationToken ct = default)
    {
        var logs = await _db.GmOperationLogs.AsNoTracking()
            .OrderByDescending(l => l.Id)
            .Take(count)
            .ToListAsync(ct);
        return logs.Select(OperationLogDto.From).ToList();
    }

    /// <summary>数据库探活。探活失败不抛错：结果通过 DatabaseOk=false 告诉前端，状态面板照常返回其余指标。</summary>
    private async Task<(bool Ok, long? LatencyMs)> ProbeDatabaseAsync(CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await _db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
            return (true, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "数据库探活失败");
            return (false, null);
        }
    }
}
