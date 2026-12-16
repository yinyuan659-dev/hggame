using System;
using StarSailors.Shared.Enums;

namespace StarSailors.Server.Services;

/// <summary>
/// 日 / 周 / 月重置时间点（UTC 0 点；周以周一为界，月以 1 号为界）。
/// 下发给客户端的 Next*ResetTicks 与服务器判定“周期是否已过”必须用同一套时间点，所以集中在这里。
/// </summary>
public static class ResetSchedule
{
    public static DateTime NextDaily(DateTime now)
        => new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);

    public static DateTime NextWeekly(DateTime now)
    {
        int daysUntilMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0) daysUntilMonday = 7;
        return new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(daysUntilMonday);
    }

    public static DateTime NextMonthly(DateTime now)
        => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);

    /// <summary>当前周期的起点；不重置的类型返回 <see cref="DateTime.MinValue"/>（永远算同一周期）。</summary>
    public static DateTime PeriodStart(TResetType type, DateTime now) => type switch
    {
        TResetType.DAILY => NextDaily(now).AddDays(-1),
        TResetType.WEEKLY => NextWeekly(now).AddDays(-7),
        TResetType.MONTHLY => NextMonthly(now).AddMonths(-1),
        _ => DateTime.MinValue,
    };
}
