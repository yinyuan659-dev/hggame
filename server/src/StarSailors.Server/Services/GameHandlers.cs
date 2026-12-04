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
        d.Register<LoadUserDataReq>(async (ctx, req) =>
        {
            var players = ctx.RequestServices.GetRequiredService<PlayerService>();
            return await players.BuildLoadUserDataBySuidAsync(req.SUID);
        });

        // Character/CreateChar — 建号后返回存档
        d.Register<CreateUserReq>(async (ctx, req) =>
        {
            var players = ctx.RequestServices.GetRequiredService<PlayerService>();
            return await players.BuildLoadUserDataBySuidAsync(req.SUID);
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
}
