using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Server.Services;
using StarSailors.Shared.Enums;

namespace StarSailors.Tests;

/// <summary>
/// 问题 2 验收测试：游戏服读取 GM 后台写入的封号 / 维护标记。
///   - 封号：GM 置 account.IsBlocked 并写 ban_record → 游戏服登录返回 BLOCKED_ACCESS_USER。
///   - 维护：GM 写 gm_server_setting(Key='maintenance') → GmBridge 读到维护激活。
/// 用独立测试库；GM 表用原始 SQL 建（模拟 GM 后台已建表）。
/// </summary>
public static class Problem2Tests
{
    public static async Task<int> RunAsync()
    {
        string conn = Environment.GetEnvironmentVariable("STARSAILORS_DB_GMTEST")
            ?? "Host=127.0.0.1;Port=5432;Database=starsailors_gmtest;Username=postgres;Password=postgres";

        int failures = 0;
        void Check(bool cond, string msg)
        {
            Console.WriteLine((cond ? "[PASS] " : "[FAIL] ") + msg);
            if (!cond) failures++;
        }

        var options = new DbContextOptionsBuilder<GameDbContext>().UseNpgsql(conn).Options;

        // --- 干净 schema + 模拟 GM 已建的 GM 表 ---
        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
            db.Database.EnsureCreated();
        }
        await CreateGmTablesAsync(conn);

        var opt = new GameServerOptions();

        // ========== 封号 ==========
        // 被封账号
        using (var db = new GameDbContext(options))
        {
            db.Accounts.Add(new Account { AccountUID = 1001, DID = "banned", Token = "tok-banned", IsBlocked = true });
            db.Accounts.Add(new Account { AccountUID = 1002, DID = "normal", Token = "tok-normal", IsBlocked = false });
            db.SaveChanges();
        }
        // 永久封禁记录（EndAt=null）
        await ExecAsync(conn,
            "INSERT INTO ban_record (\"Id\",\"UserUID\",\"AccountUID\",\"PlayerName\",\"Reason\",\"StartAt\",\"EndAt\",\"IsLifted\",\"ExpiryHandled\",\"CreatedBy\",\"CreatedAt\") " +
            "VALUES (1, 0, 1001, 'x', '测试封禁', now(), NULL, false, false, 'gm', now())");

        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var ids = new IdGenerator();
            ids.Initialize(db);
            var players = new PlayerService(db, ids, opt, gm, new RewardService(db, ids, gm, NullLogger<RewardService>.Instance));

            Check(await gm.IsAccountBannedAsync(1001), "GmBridge 判定被封账号 1001 为封禁中");
            Check(!await gm.IsAccountBannedAsync(1002), "GmBridge 判定正常账号 1002 未封禁");

            var bannedRes = await players.GuestLoginAsync("tok-banned", 2);
            Check(bannedRes.ErrorCode == ErrorCode.BLOCKED_ACCESS_USER,
                $"被封账号登录返回 BLOCKED_ACCESS_USER（实际 {bannedRes.ErrorCode}）");

            var okRes = await players.GuestLoginAsync("tok-normal", 2);
            Check(okRes.ErrorCode == ErrorCode.SUCCEED, $"正常账号登录返回 SUCCEED（实际 {okRes.ErrorCode}）");
        }

        // 到期封禁：IsBlocked=true 但 ban_record 已到期 → 不再拦截
        using (var db = new GameDbContext(options))
        {
            db.Accounts.Add(new Account { AccountUID = 1003, DID = "expired", Token = "tok-expired", IsBlocked = true });
            db.SaveChanges();
        }
        await ExecAsync(conn,
            "INSERT INTO ban_record (\"Id\",\"UserUID\",\"AccountUID\",\"PlayerName\",\"Reason\",\"StartAt\",\"EndAt\",\"IsLifted\",\"ExpiryHandled\",\"CreatedBy\",\"CreatedAt\") " +
            "VALUES (2, 0, 1003, 'x', '已到期', now() - interval '2 day', now() - interval '1 day', false, false, 'gm', now())");
        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            Check(!await gm.IsAccountBannedAsync(1003), "到期封禁(ban_record 已过期)不再判定为封禁中");
        }

        // ========== 维护模式 ==========
        // 开启维护
        await UpsertMaintenanceAsync(conn,
            "{\"Enabled\":true,\"StartAt\":null,\"EndAt\":null,\"Message\":{\"ZhCN\":\"服务器维护中\",\"EnUS\":\"Under maintenance\"},\"ActionType\":2}");
        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var m = await gm.GetMaintenanceAsync();
            Check(m.IsActive, "开启维护后 GmBridge 读到 IsActive=true");
            Check(m.ActionType == 2, $"维护 ActionType=2（实际 {m.ActionType}）");
            Check(m.Message.ZhCN == "服务器维护中", $"维护文案 ZhCN 正确（实际 '{m.Message.ZhCN}'）");
        }

        // 关闭维护
        await UpsertMaintenanceAsync(conn, "{\"Enabled\":false}");
        using (var db = new GameDbContext(options))
        {
            var gm = new GmBridge(db, NullLogger<GmBridge>.Instance);
            var m = await gm.GetMaintenanceAsync();
            Check(!m.IsActive, "关闭维护后 GmBridge 读到 IsActive=false");
        }

        // 清理
        using (var db = new GameDbContext(options))
        {
            db.Database.EnsureDeleted();
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "==== 问题2 全部通过 ====" : $"==== 问题2 失败 {failures} 项 ====");
        return failures;
    }

    private static async Task CreateGmTablesAsync(string conn)
    {
        await ExecAsync(conn,
            "CREATE TABLE IF NOT EXISTS ban_record (" +
            "\"Id\" bigint PRIMARY KEY, \"UserUID\" bigint NOT NULL, \"AccountUID\" bigint NOT NULL, " +
            "\"PlayerName\" text, \"Reason\" text, \"StartAt\" timestamptz NOT NULL, \"EndAt\" timestamptz, " +
            "\"IsLifted\" boolean NOT NULL, \"ExpiryHandled\" boolean NOT NULL, \"CreatedBy\" text, \"CreatedAt\" timestamptz NOT NULL, " +
            "\"LiftedBy\" text, \"LiftedAt\" timestamptz, \"LiftReason\" text)");
        await ExecAsync(conn,
            "CREATE TABLE IF NOT EXISTS gm_server_setting (" +
            "\"Key\" text PRIMARY KEY, \"Value\" text NOT NULL, \"UpdatedBy\" text, \"UpdatedAt\" timestamptz NOT NULL DEFAULT now())");
    }

    private static async Task UpsertMaintenanceAsync(string conn, string json)
    {
        await using var c = new NpgsqlConnection(conn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText =
            "INSERT INTO gm_server_setting (\"Key\",\"Value\",\"UpdatedAt\") VALUES ('maintenance', @v, now()) " +
            "ON CONFLICT (\"Key\") DO UPDATE SET \"Value\" = EXCLUDED.\"Value\"";
        cmd.Parameters.AddWithValue("v", json);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task ExecAsync(string conn, string sql)
    {
        await using var c = new NpgsqlConnection(conn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
}
