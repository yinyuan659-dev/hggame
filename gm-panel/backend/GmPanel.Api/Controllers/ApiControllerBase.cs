using GmPanel.Api.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GmPanel.Api.Controllers;

/// <summary>
/// 所有 GM 接口的基类：默认要求已登录。
/// 读接口三种角色都可访问；写接口另外标注 [Authorize(Roles = Roles.Writers)]（SuperAdmin / Admin）。
/// </summary>
[ApiController]
[Authorize]
public abstract class ApiControllerBase : ControllerBase
{
    protected string GmUsername => User.GetGmUsername();
}
