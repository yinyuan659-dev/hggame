using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using StarSailors.Database;
using StarSailors.Database.Entities;
using StarSailors.Server.Services;

// ---------------------------------------------------------------------------
// 问题 1 验收测试：UID 生成器重启后不与库内既有行撞主键。
//
//   1) 用生成器 A 建几个角色/道具（Initialize 于空库 → 从段起点开始）
//   2) 丢弃 A，新建生成器 B 并 Initialize（模拟进程“重启”，从 DB 读 max）
//   3) 再建角色/道具，断言新 UID 严格大于旧 UID 且全程无重复
//
// 用独立测试库，避免污染正式数据。可用环境变量 STARSAILORS_DB_TEST 覆盖连接串。
// ---------------------------------------------------------------------------

string conn = Environment.GetEnvironmentVariable("STARSAILORS_DB_TEST")
    ?? "Host=127.0.0.1;Port=5432;Database=starsailors_uidtest;Username=postgres;Password=postgres";

var options = new DbContextOptionsBuilder<GameDbContext>().UseNpgsql(conn).Options;

int failures = 0;
void Check(bool cond, string msg)
{
    Console.WriteLine((cond ? "[PASS] " : "[FAIL] ") + msg);
    if (!cond) failures++;
}

// --- 准备干净的 schema + 一个账号/玩家（角色/道具有外键依赖）---
using (var db = new GameDbContext(options))
{
    db.Database.EnsureDeleted();
    db.Database.EnsureCreated();
    db.Accounts.Add(new Account { AccountUID = 1, DID = "test", Token = "test" });
    db.Users.Add(new User { UserUID = 1, AccountUID = 1, Name = "Tester" });
    db.SaveChanges();
}

var allCharUids = new List<long>();
var allItemUids = new List<long>();

// ===== 阶段 1：生成器 A（空库）=====
var genA = new IdGenerator();
using (var db = new GameDbContext(options))
{
    genA.Initialize(db);
    for (int i = 0; i < 5; i++)
    {
        long cuid = genA.NextCharUid();
        long iuid = genA.NextItemUid();
        allCharUids.Add(cuid);
        allItemUids.Add(iuid);
        db.Characters.Add(new PlayerCharacter { CharacterUID = cuid, UserUID = 1, TID = 11010 });
        db.Inventory.Add(new InventoryItem { ItemUID = iuid, UserUID = 1, TID = 1001, Kind = "ITEM", Amount = 1 });
    }
    db.SaveChanges();
}

long phase1MaxChar = allCharUids.Max();
long phase1MaxItem = allItemUids.Max();
Console.WriteLine($"阶段1 角色 UID: {string.Join(",", allCharUids)}");
Console.WriteLine($"阶段1 道具 UID: {string.Join(",", allItemUids)}");

// ===== 阶段 2：模拟重启 —— 全新生成器 B，Initialize 从 DB 恢复 =====
var genB = new IdGenerator();
var phase2CharUids = new List<long>();
var phase2ItemUids = new List<long>();
using (var db = new GameDbContext(options))
{
    genB.Initialize(db);
    for (int i = 0; i < 5; i++)
    {
        long cuid = genB.NextCharUid();
        long iuid = genB.NextItemUid();
        phase2CharUids.Add(cuid);
        phase2ItemUids.Add(iuid);
        db.Characters.Add(new PlayerCharacter { CharacterUID = cuid, UserUID = 1, TID = 11010 });
        db.Inventory.Add(new InventoryItem { ItemUID = iuid, UserUID = 1, TID = 1001, Kind = "ITEM", Amount = 1 });
    }
    // 若有主键冲突，这里会抛异常（即旧 bug 的表现）。
    db.SaveChanges();
}

allCharUids.AddRange(phase2CharUids);
allItemUids.AddRange(phase2ItemUids);
Console.WriteLine($"阶段2 角色 UID: {string.Join(",", phase2CharUids)}");
Console.WriteLine($"阶段2 道具 UID: {string.Join(",", phase2ItemUids)}");

// ===== 断言 =====
Check(phase2CharUids.Min() > phase1MaxChar, $"重启后新角色 UID({phase2CharUids.Min()}) > 重启前最大({phase1MaxChar})");
Check(phase2ItemUids.Min() > phase1MaxItem, $"重启后新道具 UID({phase2ItemUids.Min()}) > 重启前最大({phase1MaxItem})");
Check(allCharUids.Count == allCharUids.Distinct().Count(), "所有角色 UID 无重复");
Check(allItemUids.Count == allItemUids.Distinct().Count(), "所有道具 UID 无重复");

// 二次重启也应继续递增
var genC = new IdGenerator();
using (var db = new GameDbContext(options))
{
    genC.Initialize(db);
    long next = genC.NextCharUid();
    Check(next > allCharUids.Max(), $"再次重启后 UID({next}) > 当前库内最大({allCharUids.Max()})");
}

// 清理测试库
using (var db = new GameDbContext(options))
{
    db.Database.EnsureDeleted();
}

Console.WriteLine();
Console.WriteLine(failures == 0 ? "==== 问题1 全部通过 ====" : $"==== 问题1 失败 {failures} 项 ====");

// ===== 问题 2：封号 / 维护 标记读取 =====
Console.WriteLine();
Console.WriteLine("---- 问题2：游戏服读取 GM 封号/维护标记 ----");
int failures2 = await StarSailors.Tests.Problem2Tests.RunAsync();

// ===== 商店购买 =====
Console.WriteLine();
Console.WriteLine("---- 商店：Shop/ProductPurchase ----");
int failures3 = await StarSailors.Tests.ShopTests.RunAsync();

// ===== 建号 =====
Console.WriteLine();
Console.WriteLine("---- 建号：Character/Login → CreateChar → LoadChar ----");
int failures5 = await StarSailors.Tests.AccountTests.RunAsync();

// ===== 抽卡 =====
Console.WriteLine();
Console.WriteLine("---- 抽卡：Gacha/Use、Gacha/PointUse ----");
int failures4 = await StarSailors.Tests.GachaTests.RunAsync();

int total = failures + failures2 + failures3 + failures4 + failures5;
Console.WriteLine();
Console.WriteLine(total == 0 ? "==== 所有测试通过 ====" : $"==== 共失败 {total} 项 ====");
return total == 0 ? 0 : 1;
