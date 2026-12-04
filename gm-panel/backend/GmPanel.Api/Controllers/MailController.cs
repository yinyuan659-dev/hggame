using System.ComponentModel.DataAnnotations;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Game;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GmPanel.Api.Controllers;

/// <summary>GM 侧的附件定义。货币不需要 Id；道具的 Id 是道具 TID。</summary>
public sealed class MailAttachmentDto
{
    /// <summary>Gold / Gem / Stamina / Item。</summary>
    public string Type { get; set; } = "";

    public int Id { get; set; }
    public long Amount { get; set; }
}

public sealed class SendMailRequest
{
    /// <summary>All（全体玩家）/ Players（指定玩家）。</summary>
    [Required(ErrorMessage = "请选择发送对象")]
    public string TargetType { get; set; } = "";

    public List<long> UserUids { get; set; } = new();

    [Required(ErrorMessage = "请输入邮件标题")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "请输入邮件内容")]
    public string Content { get; set; } = "";

    [Range(1, 365, ErrorMessage = "有效期必须在 1 到 365 天之间")]
    public int ExpireDays { get; set; } = 30;

    public List<MailAttachmentDto> Attachments { get; set; } = new();
}

public sealed record GmMailDto(
    long Id,
    string TargetType,
    List<string> TargetUserUids,
    string Title,
    string Content,
    List<MailAttachmentDto> Attachments,
    DateTime ExpireAt,
    int SentCount,
    string CreatedBy,
    DateTime CreatedAt);

public sealed class MailListQuery : PageQuery
{
    public string? Keyword { get; set; }
    public string? TargetType { get; set; }
}

public sealed class MailTemplateRequest
{
    [Required(ErrorMessage = "请输入模板名称")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "请输入邮件标题")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "请输入邮件内容")]
    public string Content { get; set; } = "";

    [Range(1, 365, ErrorMessage = "有效期必须在 1 到 365 天之间")]
    public int ExpireDays { get; set; } = 30;

    public List<MailAttachmentDto> Attachments { get; set; } = new();
}

public sealed record MailTemplateDto(
    int Id,
    string Name,
    string Title,
    string Content,
    List<MailAttachmentDto> Attachments,
    int ExpireDays,
    string CreatedBy,
    DateTime UpdatedAt);

/// <summary>
/// 邮件系统：群发 / 单发、模板、发送记录。
/// 邮件直接写入游戏服的 mail 表（每个收件人一行），玩家下次拉取邮箱（Mail/GetList）即可看到。
/// </summary>
[Route("api/mails")]
public sealed class MailController : ApiControllerBase
{
    private const int MaxTargets = 500;
    private const int MaxAttachments = 10;
    private const long MaxAttachmentAmount = 999_999_999;
    private const int InsertBatchSize = 1000;
    private const int SenderSystem = 1; // EMailSender.SYSTEM

    private readonly GmDbContext _db;
    private readonly GameOptions _game;
    private readonly OperationLogger _log;

    public MailController(GmDbContext db, IOptions<GameOptions> game, OperationLogger log)
    {
        _db = db;
        _game = game.Value;
        _log = log;
    }

    // ------------------------------------------------------------ 发送

    [HttpPost("send")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<GmMailDto> Send(SendMailRequest request, CancellationToken ct)
    {
        var title = RequireText(request.Title, "邮件标题", 100);
        var content = RequireText(request.Content, "邮件内容", 2000);
        var attachments = NormalizeAttachments(request.Attachments);

        List<long> targets;
        switch (request.TargetType)
        {
            case "All":
                targets = await _db.Users.OrderBy(u => u.UserUID).Select(u => u.UserUID).ToListAsync(ct);
                if (targets.Count == 0) throw ApiException.BadRequest("当前没有任何玩家，无法群发");
                break;

            case "Players":
                targets = request.UserUids.Distinct().ToList();
                if (targets.Count == 0) throw ApiException.BadRequest("请至少指定一个玩家 UID");
                if (targets.Count > MaxTargets) throw ApiException.BadRequest($"一次最多指定 {MaxTargets} 个玩家，更多请使用群发");

                var found = await _db.Users.Where(u => targets.Contains(u.UserUID)).Select(u => u.UserUID).ToListAsync(ct);
                var missing = targets.Except(found).ToList();
                if (missing.Count > 0)
                {
                    var sample = string.Join(", ", missing.Take(10));
                    throw ApiException.BadRequest($"以下 UID 不存在，邮件未发送：{sample}{(missing.Count > 10 ? $" 等 {missing.Count} 个" : "")}");
                }
                break;

            default:
                throw ApiException.BadRequest($"无效的发送对象：{request.TargetType}（可选 All / Players）");
        }

        var now = DateTime.UtcNow;
        var expireAt = now.AddDays(request.ExpireDays);
        var rewardListJson = ToGameRewardListJson(attachments);
        var isAll = request.TargetType == "All";

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var record = new GmMail
        {
            TargetType = request.TargetType,
            TargetUserUidsJson = JsonText.Serialize(isAll ? new List<string>() : targets.Select(t => t.ToString()).ToList()),
            Title = title,
            Content = content,
            AttachmentsJson = JsonText.Serialize(attachments),
            ExpireAt = expireAt,
            SentCount = targets.Count,
            CreatedBy = GmUsername,
            CreatedAt = now,
        };
        _db.GmMails.Add(record);
        _log.Log(LogModules.Mail, isAll ? "SendMailToAll" : "SendMail",
            isAll ? $"群发邮件「{title}」给全体 {targets.Count} 名玩家" : $"发送邮件「{title}」给 {targets.Count} 名玩家",
            isAll ? null : "Player",
            !isAll && targets.Count == 1 ? targets[0].ToString() : null,
            new { Title = title, Attachments = attachments, request.ExpireDays, TargetCount = targets.Count, UserUids = isAll ? null : targets.Select(t => t.ToString()) });
        await _db.SaveChangesAsync(ct);

        // 每个收件人一行。MailUID 不赋值，由数据库自增列分配（游戏服自己发的邮件用的是时间戳型大号 ID，两者不会撞）
        foreach (var batch in targets.Chunk(InsertBatchSize))
        {
            _db.Mails.AddRange(batch.Select(userUid => new MailEntity
            {
                UserUID = userUid,
                MailTID = 0,
                Title = title,
                Message = content,
                LinkURL = "",
                RewardListJson = rewardListJson,
                Sender = SenderSystem,
                CreateTime = now,
                ExpireTime = expireAt,
            }));
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
        }

        await tx.CommitAsync(ct);
        return ToDto(record);
    }

    [HttpGet]
    public async Task<PagedResult<GmMailDto>> List([FromQuery] MailListQuery query, CancellationToken ct)
    {
        var q = _db.GmMails.AsNoTracking();
        if (!string.IsNullOrEmpty(query.TargetType))
        {
            q = q.Where(m => m.TargetType == query.TargetType);
        }
        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = q.Where(m => EF.Functions.ILike(m.Title, pattern, "\\") || EF.Functions.ILike(m.CreatedBy, pattern, "\\"));
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(m => m.Id).Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        return new PagedResult<GmMailDto>(rows.Select(ToDto).ToList(), total);
    }

    // ------------------------------------------------------------ 模板

    [HttpGet("templates")]
    public async Task<List<MailTemplateDto>> ListTemplates(CancellationToken ct)
    {
        var rows = await _db.MailTemplates.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    [HttpPost("templates")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<MailTemplateDto> CreateTemplate(MailTemplateRequest request, CancellationToken ct)
    {
        var template = new MailTemplate { CreatedBy = GmUsername, CreatedAt = DateTime.UtcNow };
        ApplyTemplate(template, request);
        _db.MailTemplates.Add(template);
        _log.Log(LogModules.Mail, "CreateMailTemplate", $"创建邮件模板「{template.Name}」", "MailTemplate");
        await SaveTemplateAsync(template.Name, ct);
        return ToDto(template);
    }

    [HttpPut("templates/{id:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<MailTemplateDto> UpdateTemplate(int id, MailTemplateRequest request, CancellationToken ct)
    {
        var template = await _db.MailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw ApiException.NotFound("邮件模板不存在");
        ApplyTemplate(template, request);
        _log.Log(LogModules.Mail, "UpdateMailTemplate", $"修改邮件模板「{template.Name}」", "MailTemplate", id.ToString());
        await SaveTemplateAsync(template.Name, ct);
        return ToDto(template);
    }

    [HttpDelete("templates/{id:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> DeleteTemplate(int id, CancellationToken ct)
    {
        var template = await _db.MailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw ApiException.NotFound("邮件模板不存在");
        _db.MailTemplates.Remove(template);
        _log.Log(LogModules.Mail, "DeleteMailTemplate", $"删除邮件模板「{template.Name}」", "MailTemplate", id.ToString());
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ------------------------------------------------------------ helpers

    private void ApplyTemplate(MailTemplate template, MailTemplateRequest request)
    {
        template.Name = RequireText(request.Name, "模板名称", 50);
        template.Title = RequireText(request.Title, "邮件标题", 100);
        template.Content = RequireText(request.Content, "邮件内容", 2000);
        template.ExpireDays = request.ExpireDays;
        template.AttachmentsJson = JsonText.Serialize(NormalizeAttachments(request.Attachments));
        template.UpdatedAt = DateTime.UtcNow;
    }

    private async Task SaveTemplateAsync(string name, CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApiException.Conflict($"已存在名为「{name}」的邮件模板");
        }
    }

    /// <summary>校验并规整附件：类型合法、道具必须有 TID、数量为正；同一种货币/同一个道具合并成一项。</summary>
    private static List<MailAttachmentDto> NormalizeAttachments(List<MailAttachmentDto>? attachments)
    {
        var result = new List<MailAttachmentDto>();
        if (attachments is null) return result;
        if (attachments.Count > MaxAttachments) throw ApiException.BadRequest($"附件最多 {MaxAttachments} 个");

        for (var i = 0; i < attachments.Count; i++)
        {
            var a = attachments[i];
            var position = $"第 {i + 1} 个附件";
            var isItem = a.Type == "Item";
            if (!isItem && a.Type is not ("Gold" or "Gem" or "Stamina"))
            {
                throw ApiException.BadRequest($"{position}的类型无效：{a.Type}（可选 Gold / Gem / Stamina / Item）");
            }
            if (isItem && a.Id <= 0) throw ApiException.BadRequest($"{position}未填写道具 TID");
            if (a.Amount <= 0 || a.Amount > MaxAttachmentAmount)
            {
                throw ApiException.BadRequest($"{position}的数量必须在 1 到 {MaxAttachmentAmount} 之间");
            }

            var id = isItem ? a.Id : 0;
            var existing = result.FirstOrDefault(r => r.Type == a.Type && r.Id == id);
            if (existing is null)
            {
                result.Add(new MailAttachmentDto { Type = a.Type, Id = id, Amount = a.Amount });
            }
            else
            {
                existing.Amount += a.Amount;
                if (existing.Amount > MaxAttachmentAmount)
                {
                    throw ApiException.BadRequest($"{position}与前面的同类附件合计超过上限 {MaxAttachmentAmount}");
                }
            }
        }
        return result;
    }

    /// <summary>游戏服邮件附件的存储格式：RewardItem[]（见游戏服 Mail/GetList 对 RewardListJson 的解析）。</summary>
    private sealed record GameRewardItem(long ItemUID, int ItemTID, int Amount, bool IsMail);

    private string ToGameRewardListJson(List<MailAttachmentDto> attachments)
    {
        var tids = _game.CurrencyTids;
        var rewards = attachments.Select(a => new GameRewardItem(
            ItemUID: 0,
            ItemTID: a.Type switch { "Gold" => tids.Gold, "Gem" => tids.Gem, "Stamina" => tids.Stamina, _ => a.Id },
            Amount: (int)a.Amount,
            IsMail: true));
        return JsonText.Serialize(rewards);
    }

    private static string RequireText(string? text, string label, int maxLength)
    {
        var value = text?.Trim() ?? "";
        if (value.Length == 0) throw ApiException.BadRequest($"请输入{label}");
        if (value.Length > maxLength) throw ApiException.BadRequest($"{label}最多 {maxLength} 个字符");
        return value;
    }

    private static GmMailDto ToDto(GmMail m) => new(
        m.Id,
        m.TargetType,
        JsonText.Deserialize(m.TargetUserUidsJson, new List<string>()),
        m.Title,
        m.Content,
        JsonText.Deserialize(m.AttachmentsJson, new List<MailAttachmentDto>()),
        m.ExpireAt,
        m.SentCount,
        m.CreatedBy,
        m.CreatedAt);

    private static MailTemplateDto ToDto(MailTemplate t) => new(
        t.Id,
        t.Name,
        t.Title,
        t.Content,
        JsonText.Deserialize(t.AttachmentsJson, new List<MailAttachmentDto>()),
        t.ExpireDays,
        t.CreatedBy,
        t.UpdatedAt);
}
