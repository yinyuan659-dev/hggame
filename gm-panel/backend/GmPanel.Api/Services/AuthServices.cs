using System.Security.Cryptography;
using System.Text;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace GmPanel.Api.Services;

/// <summary>GM 密码哈希：PBKDF2-HMAC-SHA256，存储格式 pbkdf2-sha256$迭代次数$盐$哈希（Base64）。</summary>
public static class PasswordHasher
{
    private const string Prefix = "pbkdf2-sha256";
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix || !int.TryParse(parts[1], out var iterations) || iterations <= 0)
        {
            return false;
        }

        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false; // 库里的哈希被改坏了：按密码不匹配处理
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>账号不存在时也做一次等价的哈希计算，避免通过响应时间探测账号是否存在。</summary>
    public static void DummyVerify(string password)
    {
        Rfc2898DeriveBytes.Pbkdf2(password, new byte[SaltSize], Iterations, HashAlgorithmName.SHA256, HashSize);
    }

    /// <summary>密码强度校验，返回 null 表示通过，否则返回提示。规则与前端一致。</summary>
    public static string? ValidateStrength(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 64)
        {
            return "密码长度需为 8-64 位";
        }
        if (!password.Any(char.IsAsciiLetter) || !password.Any(char.IsAsciiDigit))
        {
            return "密码需同时包含字母和数字";
        }
        return null;
    }

    public static string NewSecurityStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static string GenerateRandomPassword()
    {
        // 16 位，保证同时含字母和数字
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        var chars = new char[16];
        for (var i = 0; i < chars.Length; i++)
        {
            var pool = i % 4 == 3 ? digits : letters;
            chars[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }
        return new string(chars);
    }
}

/// <summary>签发 GM 登录用的 JWT。</summary>
public sealed class TokenService
{
    private readonly JwtOptions _options;
    private readonly SigningCredentials _credentials;

    public TokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        _credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    }

    public (string Token, DateTime ExpiresAt) CreateToken(GmAccount account)
    {
        var now = DateTime.UtcNow;
        var expires = now.AddHours(Math.Clamp(_options.ExpireHours, 1, 24 * 30));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = account.Id.ToString(),
                ["name"] = account.Username,
                ["role"] = account.Role,
                [ClaimsPrincipalExtensions.StampClaim] = account.SecurityStamp,
            },
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
