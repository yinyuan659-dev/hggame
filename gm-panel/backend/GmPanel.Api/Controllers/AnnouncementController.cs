using System.ComponentModel.DataAnnotations;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

public sealed class AnnouncementRequest
{
    /// <summary>Notice / Event / Update。</summary>
    [Required(ErrorMessage = "请选择公告类型")]
    public string Type { get; set; } = "";

    public LocalizedText Title { get; set; } = new();
    public LocalizedText Content { get; set; } = new();

    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public bool IsPublished { get; set; }

    [Range(0, 9999, ErrorMessage = "置顶权重必须在 0 到 9999 之间")]
    public int Priority { get; set; }
}

public sealed record AnnouncementDto(
    long Id,
    string Type,
    LocalizedText Title,
    LocalizedText Content,
    DateTime StartAt,
    DateTime? EndAt,
    bool IsPublished,
    int Priority,
    string CreatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed class AnnouncementQuery : PageQuery
{
    public string? Type { get; set; }

    /// <summary>true / false，留空为全部。</summary>
    public bool? Published { get; set; }
}

public sealed class PublishRequest
{
    public bool Published { get; set; }
}

public sealed class MaintenanceRequest
{
    public bool Enabled { get; set; }
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public LocalizedText Message { get; set; } = new();

    [Range(0, 3, ErrorMessage = "客户端动作无效")]
    public int ActionType { get; set; } = 1;
}

public sealed record MaintenanceStateDto(
    bool Enabled,
    DateTime? StartAt,
    DateTime? EndAt,
    LocalizedText Message,
    int ActionType,
    bool IsActive,
    string? UpdatedBy,
    DateTime? UpdatedAt);

/// <summary>公告（8 种语言）与维护模式。两者都只是写入共享库，由游戏服读取后对玩家生效。</summary>
[Route("api/announcements")]
public sealed class AnnouncementController : ApiControllerBase
{
    private static readonly string[] Types = { "Notice", "Event", "Update" };
    private const int MaxTitleLength = 100;
    private const int MaxContentLength = 5000;
    private const int MaxMaintenanceMessageLength = 500;

    private readonly GmDbContext _db;
    private readonly MaintenanceService _maintenance;
    private readonly OperationLogger _log;

    public AnnouncementController(GmDbContext db, MaintenanceService maintenance, OperationLogger log)
    {
        _db = db;
        _maintenance = maintenance;
        _log = log;
    }

    // ============================================================ 公告

    [HttpGet]
    public async Task<PagedResult<AnnouncementDto>> List([FromQuery] AnnouncementQuery query, CancellationToken ct)
    {
        var q = _db.Announcements.AsNoTracking();
        if (!string.IsNullOrEmpty(query.Type)) q = q.Where(a => a.Type == query.Type);
        if (query.Published is { } published) q = q.Where(a => a.IsPublished == published);

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(a => a.Priority).ThenByDescending(a => a.StartAt).ThenByDescending(a => a.Id)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);
        return new PagedResult<AnnouncementDto>(rows.Select(ToDto).ToList(), total);
    }

    [HttpPost]
    [Authorize(Roles = Roles.Writers)]
    public async Task<AnnouncementDto> Create(AnnouncementRequest request, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var announcement = new Announcement { CreatedBy = GmUsername, CreatedAt = now };
        Apply(announcement, request, now);
        _db.Announcements.Add(announcement);
        _log.Log(LogModules.Announcement, "CreateAnnouncement",
            $"新建公告「{request.Title.Pick()}」（{(announcement.IsPublished ? "已发布" : "草稿")}）", "Announcement",
            detail: new { announcement.Type, announcement.StartAt, announcement.EndAt, announcement.IsPublished });
        await _db.SaveChangesAsync(ct);
        return ToDto(announcement);
    }

    [HttpPut("{id:long}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<AnnouncementDto> Update(long id, AnnouncementRequest request, CancellationToken ct)
    {
        var announcement = await _db.Announcements.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("公告不存在");
        Apply(announcement, request, DateTime.UtcNow);
        _log.Log(LogModules.Announcement, "UpdateAnnouncement",
            $"修改公告「{request.Title.Pick()}」（{(announcement.IsPublished ? "已发布" : "草稿")}）", "Announcement", id.ToString(),
            new { announcement.Type, announcement.StartAt, announcement.EndAt, announcement.IsPublished });
        await _db.SaveChangesAsync(ct);
        return ToDto(announcement);
    }

    [HttpPost("{id:long}/publish")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<AnnouncementDto> SetPublished(long id, PublishRequest request, CancellationToken ct)
    {
        var announcement = await _db.Announcements.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("公告不存在");

        if (announcement.IsPublished != request.Published)
        {
            announcement.IsPublished = request.Published;
            announcement.UpdatedAt = DateTime.UtcNow;
            var title = JsonText.Deserialize(announcement.TitleJson, new LocalizedText()).Pick();
            _log.Log(LogModules.Announcement, request.Published ? "PublishAnnouncement" : "UnpublishAnnouncement",
                $"{(request.Published ? "发布" : "撤回")}公告「{title}」", "Announcement", id.ToString());
            await _db.SaveChangesAsync(ct);
        }
        return ToDto(announcement);
    }

    [HttpDelete("{id:long}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var announcement = await _db.Announcements.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("公告不存在");
        var title = JsonText.Deserialize(announcement.TitleJson, new LocalizedText()).Pick();
        _db.Announcements.Remove(announcement);
        _log.Log(LogModules.Announcement, "DeleteAnnouncement", $"删除公告「{title}」", "Announcement", id.ToString(),
            new { Deleted = ToDto(announcement) });
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ============================================================ 维护模式

    [HttpGet("maintenance")]
    public async Task<MaintenanceStateDto> GetMaintenance(CancellationToken ct)
    {
        var (config, row) = await _maintenance.GetAsync(ct);
        return ToStateDto(config, row?.UpdatedBy, row?.UpdatedAt);
    }

    [HttpPut("maintenance")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<MaintenanceStateDto> SetMaintenance(MaintenanceRequest request, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var startAt = request.StartAt?.UtcDateTime;
        var endAt = request.EndAt?.UtcDateTime;
        var message = (request.Message ?? new LocalizedText()).Normalized();

        if (startAt is { } start && endAt is { } end && end <= start)
        {
            throw ApiException.BadRequest("维护结束时间必须晚于开始时间");
        }
        if (message.MaxLength() > MaxMaintenanceMessageLength)
        {
            throw ApiException.BadRequest($"维护文案每种语言最多 {MaxMaintenanceMessageLength} 个字符");
        }
        if (request.Enabled)
        {
            if (endAt is { } maintenanceEnd && maintenanceEnd <= now)
            {
                throw ApiException.BadRequest("维护结束时间已经过去，请重新选择或清空时间");
            }
            if (message.FilledCount() == 0)
            {
                throw ApiException.BadRequest("开启维护时请至少填写一种语言的维护文案");
            }
        }

        var (previous, _) = await _maintenance.GetAsync(ct);
        var config = new MaintenanceConfig
        {
            Enabled = request.Enabled,
            StartAt = startAt,
            EndAt = endAt,
            Message = message,
            ActionType = request.ActionType,
        };
        var row = await _maintenance.SetAsync(config, GmUsername, ct);

        var summary = (previous.Enabled, config.Enabled) switch
        {
            (false, true) => "开启维护模式",
            (true, false) => "关闭维护模式",
            (true, true) => "修改维护设置（维护保持开启）",
            _ => "修改维护设置（维护保持关闭）",
        };
        if (config.Enabled)
        {
            summary += $"：{(startAt is null ? "立即开始" : $"{startAt:yyyy-MM-dd HH:mm} UTC 开始")}，{(endAt is null ? "手动结束" : $"{endAt:yyyy-MM-dd HH:mm} UTC 结束")}";
        }
        _log.Log(LogModules.Maintenance, config.Enabled ? "EnableMaintenance" : "DisableMaintenance", summary,
            "ServerSetting", MaintenanceService.SettingKey,
            new { Before = new { previous.Enabled, previous.StartAt, previous.EndAt }, After = config });
        await _db.SaveChangesAsync(ct);

        return ToStateDto(config, row.UpdatedBy, row.UpdatedAt);
    }

    // ------------------------------------------------------------ helpers

    private static void Apply(Announcement announcement, AnnouncementRequest request, DateTime now)
    {
        if (!Types.Contains(request.Type))
        {
            throw ApiException.BadRequest($"无效的公告类型：{request.Type}（可选 {string.Join(" / ", Types)}）");
        }
        if (request.StartAt is not { } startAt) throw ApiException.BadRequest("请选择开始时间");
        if (request.EndAt is { } endAt && endAt <= startAt) throw ApiException.BadRequest("结束时间必须晚于开始时间");

        var title = (request.Title ?? new LocalizedText()).Normalized();
        var content = (request.Content ?? new LocalizedText()).Normalized();
        if (title.FilledCount() == 0) throw ApiException.BadRequest("请至少填写一种语言的标题");
        if (content.FilledCount() == 0) throw ApiException.BadRequest("请至少填写一种语言的正文");
        if (title.MaxLength() > MaxTitleLength) throw ApiException.BadRequest($"标题每种语言最多 {MaxTitleLength} 个字符");
        if (content.MaxLength() > MaxContentLength) throw ApiException.BadRequest($"正文每种语言最多 {MaxContentLength} 个字符");

        announcement.Type = request.Type;
        announcement.TitleJson = JsonText.Serialize(title);
        announcement.ContentJson = JsonText.Serialize(content);
        announcement.StartAt = startAt.UtcDateTime;
        announcement.EndAt = request.EndAt?.UtcDateTime;
        announcement.IsPublished = request.IsPublished;
        announcement.Priority = request.Priority;
        announcement.UpdatedAt = now;
    }

    private static AnnouncementDto ToDto(Announcement a) => new(
        a.Id,
        a.Type,
        JsonText.Deserialize(a.TitleJson, new LocalizedText()),
        JsonText.Deserialize(a.ContentJson, new LocalizedText()),
        a.StartAt,
        a.EndAt,
        a.IsPublished,
        a.Priority,
        a.CreatedBy,
        a.CreatedAt,
        a.UpdatedAt);

    private static MaintenanceStateDto ToStateDto(MaintenanceConfig config, string? updatedBy, DateTime? updatedAt) => new(
        config.Enabled,
        config.StartAt,
        config.EndAt,
        config.Message,
        config.ActionType,
        config.IsActiveAt(DateTime.UtcNow),
        updatedBy,
        updatedAt);
}
