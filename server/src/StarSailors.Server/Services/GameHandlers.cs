using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StarSailors.Server.Controllers;
using StarSailors.Shared.Enums;
using StarSailors.Shared.Models;
using StarSailors.Shared.Packets.Req;
using StarSailors.Shared.Packets.Res;

namespace StarSailors.Server.Services;

/// <summary>
/// 注册核心接口的业务处理器到 <see cref="PacketDispatcher"/>。
/// 未注册的接口（约 200 个）由基类统一返回空 TRes（ErrorCode=0）。
/// </summary>
public static class GameHandlers
{
    public static void Register(PacketDispatcher d)
    {
        // Character/Login · Account/Login — 游客登录
        d.Register<LoginAccountReq>(async (ctx, req) =>
        {
            var players = ctx.RequestServices.GetRequiredService<PlayerService>();
            return await players.GuestLoginAsync(req.Token, (int)req.Platform);
        });

        // Character/LoadChar · Account/LoadUserData — 全量存档
        d.Register<LoadUserDataReq>((ctx, req) => LoadUserDataAsync(ctx, req.SUID));

        // Character/CreateChar — 选主角 + 起名，建好后返回存档
        d.Register<CreateUserReq>(async (ctx, req) =>
        {
            var players = ctx.RequestServices.GetRequiredService<PlayerService>();
            var code = await players.CreateUserAsync(req, ctx.RequestAborted);
            if (code != ErrorCode.SUCCEED) return new LoadUserDataRes { ErrorCode = code };
            return await LoadUserDataAsync(ctx, req.SUID);
        });

        // Common/KeepAlive — 心跳
        d.Register<KeepAliveReq>((ctx, req) =>
            Task.FromResult<object>(new KeepAliveRes
            {
                ErrorCode = ErrorCode.SUCCEED,
                CurrentTicks = DateTime.UtcNow.Ticks,
            }));

        // Character/AppGuardValify — 反作弊校验直接通过
        d.Register<CheckAppGuardReq>((ctx, req) =>
            Task.FromResult<object>(new CheckAppGuardRes
            {
                ErrorCode = ErrorCode.SUCCEED,
                AppGuardStatus = 1,
            }));

        // Character/Logout
        d.Register<LogoutAccountReq>((ctx, req) =>
            Task.FromResult<object>(new LogoutAccountRes { ErrorCode = ErrorCode.SUCCEED }));

        // Gacha/GachaRate — 从 GM 配置表(gm_gacha_rate)读取卡池概率，而非硬编码；无配置时返回空列表
        d.Register<GachaRateReq>(async (ctx, req) =>
        {
            var gm = ctx.RequestServices.GetRequiredService<GmBridge>();
            var (once, tenth) = await gm.GetGachaRatesAsync(req?.GachaID ?? 0);
            return new GachaRateRes
            {
                ErrorCode = ErrorCode.SUCCEED,
                OnceGachaRateList = once,
                TenthGachaRateList = tenth,
            };
        });

        // Gacha/Use — 抽卡（卡池开关/价格读 gm_gacha_banner，概率读 gm_gacha_rate，奖池读数值表）
        d.Register<GachaUseReq>(async (ctx, req) =>
        {
            long uid = await CurrentUserUidAsync(ctx);
            if (uid == 0) return new GachaUseRes { ErrorCode = ErrorCode.NOT_FIND_USER };
            var gacha = ctx.RequestServices.GetRequiredService<GachaService>();
            return await gacha.UseAsync(uid, req, ctx.RequestAborted);
        });

        // Gacha/PointUse — 用卡池点数兑换角色 / 记忆碎片
        d.Register<GachaPointUseReq>(async (ctx, req) =>
        {
            long uid = await CurrentUserUidAsync(ctx);
            if (uid == 0) return new GachaPointUseRes { ErrorCode = ErrorCode.NOT_FIND_USER };
            var gacha = ctx.RequestServices.GetRequiredService<GachaService>();
            return await gacha.UsePointAsync(uid, req, ctx.RequestAborted);
        });

        // Shop/ProductPurchase — 游戏内货币购买（商品配置读 gm_shop_product）
        d.Register<ShopProductPurchaseReq>(async (ctx, req) =>
        {
            long uid = await CurrentUserUidAsync(ctx);
            if (uid == 0) return new ShopProductPurchaseRes { ErrorCode = ErrorCode.NOT_FIND_USER };
            var shop = ctx.RequestServices.GetRequiredService<ShopService>();
            return await shop.PurchaseAsync(uid, req?.ProductPurchaseList, ctx.RequestAborted);
        });

        // DataSync/ShopInfoRefresh — 重新下发购买计数与重置时间
        d.Register<DataSyncShopInfoRefreshReq>(async (ctx, req) =>
        {
            long uid = await CurrentUserUidAsync(ctx);
            if (uid == 0) return new DataSyncShopInfoRefreshRes { ErrorCode = ErrorCode.NOT_FIND_USER };
            var shop = ctx.RequestServices.GetRequiredService<ShopService>();
            var now = DateTime.UtcNow;
            return new DataSyncShopInfoRefreshRes
            {
                ErrorCode = ErrorCode.SUCCEED,
                ShopBundle = await shop.BuildShopBundleAsync(uid, ctx.RequestAborted),
                CurrentTicks = now.Ticks,
                NextShopDailyResetTicks = ResetSchedule.NextDaily(now).Ticks,
                NextShopWeeklyResetTicks = ResetSchedule.NextWeekly(now).Ticks,
                NextShopMonthlyResetTicks = ResetSchedule.NextMonthly(now).Ticks,
            };
        });

        // Version/Check — 版本校验
        d.Register<VersionReq>((ctx, req) =>
        {
            var opt = ctx.RequestServices.GetRequiredService<GameServerOptions>();
            return Task.FromResult<object>(new VersionRes
            {
                ErrorCode = ErrorCode.SUCCEED,
                Version = new StarSailors.Shared.Models.Version
                {
                    Platform = req?.Platform ?? EAppPlatformType.GOOGLE,
                    AppVersionName = opt.AppVersionName,
                    TableVersionCode = opt.TableVersionCode,
                    DetailInfo = new VersionDetail(),
                },
            });
        });
    }

    private static async Task<object> LoadUserDataAsync(HttpContext ctx, string suid)
    {
        var players = ctx.RequestServices.GetRequiredService<PlayerService>();
        var res = await players.BuildLoadUserDataBySuidAsync(suid);
        if (res.ErrorCode == ErrorCode.SUCCEED)
        {
            var shop = ctx.RequestServices.GetRequiredService<ShopService>();
            res.ShopBundle = await shop.BuildShopBundleAsync((long)res.UserData.UserUID, ctx.RequestAborted);
            var gacha = ctx.RequestServices.GetRequiredService<GachaService>();
            res.GachaMap = await gacha.BuildGachaMapAsync((long)res.UserData.UserUID, ctx.RequestAborted);
        }
        return res;
    }

    /// <summary>
    /// 当前请求属于哪个玩家。
    /// ⚠ 登录之后的请求包里不带 SUID，客户端真实的会话标识方式尚未抓到（没有登录后的真实流量样本），
    /// 目前沿用 <see cref="PlayerService.ResolveUserUidBySuidAsync"/> 的联调回退：取最近登录的玩家。
    /// 单人联调没问题；多人同时在线时会把请求记到别人头上，上线前必须换成真实的会话识别。
    /// 所有“需要知道是谁”的处理器都走这里，将来只改这一处。
    /// </summary>
    private static Task<long> CurrentUserUidAsync(HttpContext ctx)
        => ctx.RequestServices.GetRequiredService<PlayerService>().ResolveUserUidBySuidAsync(null);
}
