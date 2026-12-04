using System.ComponentModel.DataAnnotations;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

public sealed class LoginRequest
{
    [Required(ErrorMessage = "请输入账号")]
    public string Username { get; set; } = "";

    [Required(ErrorMessage = "请输入密码")]
    public string Password { get; set; } = "";
}

public sealed record GmUserDto(int Id, string Username, string DisplayName, string Role);

public sealed record LoginResponse(string Token, DateTime ExpiresAt, GmUserDto User);

public sealed class ChangePasswordRequest
{
    [Required(ErrorMessage = "请输入当前密码")]
    public string OldPassword { get; set; } = "";

    [Required(ErrorMessage = "请输入新密码")]
    public string NewPassword { get; set; } = "";
}

public sealed record GmAccountDto(
    int Id,
    string Username,
    string DisplayName,
    string Role,
    bool IsEnabled,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    string? LastLoginIp);

public sealed class CreateGmAccountRequest
{
    [Required(ErrorMessage = "请输入登录账号")]
    [RegularExpression("^[A-Za-z0-9_]{3,32}$", ErrorMessage = "账号为 3-32 位字母、数字或下划线")]
    public string Username { get; set; } = "";

    [Required(ErrorMessage = "请输入初始密码")]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "请输入显示名称")]
    [StringLength(32, ErrorMessage = "显示名称最多 32 个字符")]
    public string DisplayName { get; set; } = "";

    [Required(ErrorMessage = "请选择角色")]
    public string Role { get; set; } = "";
}

public sealed class UpdateGmAccountRequest
{
    [Required(ErrorMessage = "请输入显示名称")]
    [StringLength(32, ErrorMessage = "显示名称最多 32 个字符")]
    public string DisplayName { get; set; } = "";

    [Required(ErrorMessage = "请选择角色")]
    public string Role { get; set; } = "";

    public bool IsEnabled { get; set; } = true;
}

public sealed class ResetPasswordRequest
{
    [Required(ErrorMessage = "请输入新密码")]
    public string NewPassword { get; set; } = "";
}

/// <summary>GM 登录认证与 GM 账号管理。</summary>
[Route("api/auth")]
public sealed class AuthController : ApiControllerBase
{
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly GmDbContext _db;
    private readonly TokenService _tokens;
    private readonly OperationLogger _log;

    public AuthController(GmDbContext db, TokenService tokens, OperationLogger log)
    {
        _db = db;
        _tokens = tokens;
        _log = log;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<LoginResponse> Login(LoginRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim();
        var account = await _db.GmAccounts.FirstOrDefaultAsync(a => a.Username == username, ct);
        var now = DateTime.UtcNow;

        if (account is null)
        {
            PasswordHasher.DummyVerify(request.Password);
            throw ApiException.Unauthorized("账号或密码错误");
        }

        if (account.LockedUntil is { } lockedUntil && lockedUntil > now)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((lockedUntil - now).TotalMinutes));
            throw new ApiException(StatusCodes.Status429TooManyRequests, $"密码错误次数过多，账号已临时锁定，请 {minutes} 分钟后再试");
        }

        if (!PasswordHasher.Verify(request.Password, account.PasswordHash))
        {
            account.FailedLoginCount++;
            var locked = account.FailedLoginCount >= MaxFailedLogins;
            if (locked)
            {
                account.FailedLoginCount = 0;
                account.LockedUntil = now.Add(LockDuration);
                _log.Log(LogModules.Auth, "LoginLocked", $"账号 {account.Username} 连续 {MaxFailedLogins} 次密码错误，已锁定 {LockDuration.TotalMinutes:0} 分钟",
                    "GmAccount", account.Id.ToString(), actor: account);
            }
            await _db.SaveChangesAsync(ct);
            throw ApiException.Unauthorized(locked
                ? $"密码错误次数过多，账号已锁定 {LockDuration.TotalMinutes:0} 分钟"
                : "账号或密码错误");
        }

        if (!account.IsEnabled)
        {
            throw ApiException.Forbidden("该账号已被禁用，请联系超级管理员");
        }

        account.FailedLoginCount = 0;
        account.LockedUntil = null;
        account.LastLoginAt = now;
        account.LastLoginIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        _log.Log(LogModules.Auth, "Login", $"{account.Username} 登录后台", "GmAccount", account.Id.ToString(), actor: account);
        await _db.SaveChangesAsync(ct);

        var (token, expiresAt) = _tokens.CreateToken(account);
        return new LoginResponse(token, expiresAt, ToUserDto(account));
    }

    [HttpGet("me")]
    public async Task<GmUserDto> Me(CancellationToken ct)
    {
        var account = await _db.GmAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == User.GetGmId(), ct)
            ?? throw ApiException.Unauthorized("登录已失效，请重新登录");
        return ToUserDto(account);
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var account = await _db.GmAccounts.FirstOrDefaultAsync(a => a.Id == User.GetGmId(), ct)
            ?? throw ApiException.Unauthorized("登录已失效，请重新登录");

        if (!PasswordHasher.Verify(request.OldPassword, account.PasswordHash))
        {
            throw ApiException.BadRequest("当前密码不正确");
        }
        if (PasswordHasher.ValidateStrength(request.NewPassword) is { } problem)
        {
            throw ApiException.BadRequest(problem);
        }
        if (request.NewPassword == request.OldPassword)
        {
            throw ApiException.BadRequest("新密码不能与当前密码相同");
        }

        account.PasswordHash = PasswordHasher.Hash(request.NewPassword);
        account.SecurityStamp = PasswordHasher.NewSecurityStamp(); // 让所有旧 token 失效
        _log.Log(LogModules.Auth, "ChangePassword", $"{account.Username} 修改了自己的密码", "GmAccount", account.Id.ToString());
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ------------------------------------------------------------ GM 账号管理（仅超级管理员）

    [HttpGet("accounts")]
    [Authorize(Roles = Roles.SuperAdmin)]
    public async Task<List<GmAccountDto>> ListAccounts(CancellationToken ct)
    {
        var accounts = await _db.GmAccounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct);
        return accounts.Select(ToAccountDto).ToList();
    }

    [HttpPost("accounts")]
    [Authorize(Roles = Roles.SuperAdmin)]
    public async Task<GmAccountDto> CreateAccount(CreateGmAccountRequest request, CancellationToken ct)
    {
        ValidateRole(request.Role);
        if (PasswordHasher.ValidateStrength(request.Password) is { } problem)
        {
            throw ApiException.BadRequest(problem);
        }
        var displayName = RequireDisplayName(request.DisplayName);
        if (await _db.GmAccounts.AnyAsync(a => a.Username == request.Username, ct))
        {
            throw ApiException.Conflict($"账号 {request.Username} 已存在");
        }

        var account = new GmAccount
        {
            Username = request.Username,
            DisplayName = displayName,
            PasswordHash = PasswordHasher.Hash(request.Password),
            Role = request.Role,
            IsEnabled = true,
            SecurityStamp = PasswordHasher.NewSecurityStamp(),
            CreatedAt = DateTime.UtcNow,
        };
        _db.GmAccounts.Add(account);
        _log.Log(LogModules.System, "CreateGmAccount", $"创建 GM 账号 {account.Username}（{account.Role}）", "GmAccount",
            detail: new { account.Username, account.DisplayName, account.Role });
        await _db.SaveChangesAsync(ct);
        return ToAccountDto(account);
    }

    [HttpPut("accounts/{id:int}")]
    [Authorize(Roles = Roles.SuperAdmin)]
    public async Task<GmAccountDto> UpdateAccount(int id, UpdateGmAccountRequest request, CancellationToken ct)
    {
        ValidateRole(request.Role);
        var displayName = RequireDisplayName(request.DisplayName);
        var account = await _db.GmAccounts.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("GM 账号不存在");

        var isSelf = id == User.GetGmId();
        if (isSelf && !request.IsEnabled)
        {
            throw ApiException.BadRequest("不能禁用自己的账号");
        }

        var losesSuperAdmin = account.Role == Roles.SuperAdmin && account.IsEnabled
            && (request.Role != Roles.SuperAdmin || !request.IsEnabled);
        if (losesSuperAdmin && !await HasOtherActiveSuperAdminAsync(id, ct))
        {
            throw ApiException.BadRequest("至少需要保留一个启用状态的超级管理员");
        }

        var before = new { account.DisplayName, account.Role, account.IsEnabled };
        if (account.Role != request.Role || account.IsEnabled != request.IsEnabled)
        {
            account.SecurityStamp = PasswordHasher.NewSecurityStamp(); // 权限变化：旧 token 立即失效
        }
        account.DisplayName = displayName;
        account.Role = request.Role;
        account.IsEnabled = request.IsEnabled;

        _log.Log(LogModules.System, "UpdateGmAccount", $"修改 GM 账号 {account.Username}", "GmAccount", id.ToString(),
            new { Before = before, After = new { account.DisplayName, account.Role, account.IsEnabled } });
        await _db.SaveChangesAsync(ct);
        return ToAccountDto(account);
    }

    [HttpPost("accounts/{id:int}/reset-password")]
    [Authorize(Roles = Roles.SuperAdmin)]
    public async Task<IActionResult> ResetPassword(int id, ResetPasswordRequest request, CancellationToken ct)
    {
        if (PasswordHasher.ValidateStrength(request.NewPassword) is { } problem)
        {
            throw ApiException.BadRequest(problem);
        }
        var account = await _db.GmAccounts.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("GM 账号不存在");

        account.PasswordHash = PasswordHasher.Hash(request.NewPassword);
        account.SecurityStamp = PasswordHasher.NewSecurityStamp();
        account.FailedLoginCount = 0;
        account.LockedUntil = null;
        _log.Log(LogModules.System, "ResetGmPassword", $"重置 GM 账号 {account.Username} 的密码", "GmAccount", id.ToString());
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("accounts/{id:int}")]
    [Authorize(Roles = Roles.SuperAdmin)]
    public async Task<IActionResult> DeleteAccount(int id, CancellationToken ct)
    {
        if (id == User.GetGmId())
        {
            throw ApiException.BadRequest("不能删除自己的账号");
        }
        var account = await _db.GmAccounts.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("GM 账号不存在");
        if (account.Role == Roles.SuperAdmin && account.IsEnabled && !await HasOtherActiveSuperAdminAsync(id, ct))
        {
            throw ApiException.BadRequest("至少需要保留一个启用状态的超级管理员");
        }

        _db.GmAccounts.Remove(account);
        _log.Log(LogModules.System, "DeleteGmAccount", $"删除 GM 账号 {account.Username}（{account.Role}）", "GmAccount", id.ToString());
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private Task<bool> HasOtherActiveSuperAdminAsync(int exceptId, CancellationToken ct)
        => _db.GmAccounts.AnyAsync(a => a.Id != exceptId && a.Role == Roles.SuperAdmin && a.IsEnabled, ct);

    private static void ValidateRole(string role)
    {
        if (!Roles.IsValid(role))
        {
            throw ApiException.BadRequest($"无效的角色：{role}（可选 {string.Join(" / ", Roles.All)}）");
        }
    }

    private static string RequireDisplayName(string value)
    {
        var name = value.Trim();
        return name.Length > 0 ? name : throw ApiException.BadRequest("请输入显示名称");
    }

    private static GmUserDto ToUserDto(GmAccount a) => new(a.Id, a.Username, a.DisplayName, a.Role);

    private static GmAccountDto ToAccountDto(GmAccount a)
        => new(a.Id, a.Username, a.DisplayName, a.Role, a.IsEnabled, a.CreatedAt, a.LastLoginAt, a.LastLoginIp);
}
