using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GmPanel.Api.Infrastructure;

/// <summary>GM 角色。SuperAdmin 全部权限；Admin 可写但不能管理 GM 账号；Operator 只读。</summary>
public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Operator = "Operator";

    /// <summary>可执行写操作的角色（用于 [Authorize(Roles = Roles.Writers)]）。</summary>
    public const string Writers = SuperAdmin + "," + Admin;

    public static readonly string[] All = { SuperAdmin, Admin, Operator };

    public static bool IsValid(string? role) => role is not null && Array.IndexOf(All, role) >= 0;
}

/// <summary>带 HTTP 状态码的业务异常，由 ApiExceptionMiddleware 转成 { message } 响应。</summary>
public sealed class ApiException : Exception
{
    public int StatusCode { get; }

    public ApiException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public static ApiException BadRequest(string message) => new(StatusCodes.Status400BadRequest, message);
    public static ApiException Unauthorized(string message) => new(StatusCodes.Status401Unauthorized, message);
    public static ApiException Forbidden(string message) => new(StatusCodes.Status403Forbidden, message);
    public static ApiException NotFound(string message) => new(StatusCodes.Status404NotFound, message);
    public static ApiException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}

/// <summary>分页结果。</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total);

/// <summary>分页查询参数基类。</summary>
public class PageQuery
{
    [Range(1, 1_000_000, ErrorMessage = "页码必须在 1 到 1000000 之间")]
    public int Page { get; set; } = 1;

    [Range(1, 200, ErrorMessage = "每页条数必须在 1 到 200 之间")]
    public int PageSize { get; set; } = 20;

    internal int Offset => (Page - 1) * PageSize;
}

/// <summary>
/// 64 位游戏 ID 的 JSON 转换：输出为字符串（游戏侧 UID 可能超过 JS 的安全整数范围），输入接受字符串或数字。
/// 用法：在 DTO 属性上标 [JsonConverter(typeof(LongIdConverter))]。
/// </summary>
public sealed class LongIdConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number) return reader.GetInt64();
        if (reader.TokenType == JsonTokenType.String && long.TryParse(reader.GetString(), out var value)) return value;
        throw new JsonException("ID 必须是整数或数字字符串");
    }

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}

/// <summary>存进数据库文本列的 JSON：属性名保持 PascalCase（便于游戏服用 Newtonsoft 直接反序列化），中文不转义。</summary>
public static class JsonText
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>解析失败或内容为空时返回 fallback，不抛异常（库里的旧数据/手工改过的数据不应让接口 500）。</summary>
    public static T Deserialize<T>(string? json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }
}

public static class ClaimsPrincipalExtensions
{
    public const string StampClaim = "stamp";

    public static int GetGmId(this ClaimsPrincipal user)
        => int.TryParse(user.FindFirstValue("sub"), out var id) ? id : 0;

    public static string GetGmUsername(this ClaimsPrincipal user) => user.FindFirstValue("name") ?? "";

    public static string GetGmRole(this ClaimsPrincipal user) => user.FindFirstValue("role") ?? "";
}

public static class QueryHelpers
{
    /// <summary>把用户输入转成 ILIKE 的“包含”模式，并转义 % _ \ 通配符。</summary>
    public static string ContainsPattern(string keyword)
    {
        var escaped = keyword.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        return $"%{escaped}%";
    }

    /// <summary>当前这一天（按运营时区）的起点，转换成 UTC。</summary>
    public static DateTime TodayStartUtc(DateTime utcNow, double utcOffsetHours)
    {
        var local = utcNow.AddHours(utcOffsetHours);
        return DateTime.SpecifyKind(local.Date.AddHours(-utcOffsetHours), DateTimeKind.Utc);
    }
}
