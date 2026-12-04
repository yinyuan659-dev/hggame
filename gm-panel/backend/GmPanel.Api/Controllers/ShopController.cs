using System.ComponentModel.DataAnnotations;
using GmPanel.Api.Data;
using GmPanel.Api.Infrastructure;
using GmPanel.Api.Models.Gm;
using GmPanel.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GmPanel.Api.Controllers;

public sealed class ShopProductQuery : PageQuery
{
    /// <summary>商品名称（模糊）或商品 ID（精确）。</summary>
    public string? Keyword { get; set; }

    public int? ShopId { get; set; }

    /// <summary>on 上架 / off 下架，留空为全部。</summary>
    public string? Status { get; set; }
}

public sealed class ShopProductRequest
{
    /// <summary>新增时填 0 表示自动分配。</summary>
    [Range(0, int.MaxValue, ErrorMessage = "商品 ID 不能为负数")]
    public int ProductId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "商店 ID 必须是正整数")]
    public int ShopId { get; set; }

    [Required(ErrorMessage = "请输入商品名称")]
    [StringLength(60, ErrorMessage = "商品名称最多 60 个字符")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "请选择商品类型")]
    public string ProductType { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "内容 ID 必须是正整数")]
    public int RewardId { get; set; }

    [Range(1, 999_999_999, ErrorMessage = "获得数量必须在 1 到 999999999 之间")]
    public int RewardCount { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "货币道具 ID 不能为负数")]
    public int PriceItemId { get; set; }

    [Range(0, 999_999_999, ErrorMessage = "价格必须在 0 到 999999999 之间")]
    public int PriceItemCount { get; set; }

    [Range(0, 999_999, ErrorMessage = "限购次数必须在 0 到 999999 之间")]
    public int ProductCount { get; set; }

    public bool IsSoldOut { get; set; }
    public bool IsDiscount { get; set; }

    [Range(0, 99, ErrorMessage = "折扣必须在 0 到 99 之间")]
    public int DiscountRate { get; set; }

    public DateTimeOffset? StartDate { get; set; }
    public DateTimeOffset? EndDate { get; set; }
    public bool IsBonus { get; set; }

    [Range(0, 999_999_999, ErrorMessage = "赠送数量必须在 0 到 999999999 之间")]
    public int BonusAmount { get; set; }

    [Range(0, 999_999, ErrorMessage = "排序必须在 0 到 999999 之间")]
    public int DisplayOrder { get; set; }

    public bool EnablePurchase { get; set; }
}

public sealed record ShopProductDto(
    int ProductId,
    int ShopId,
    string Name,
    string ProductType,
    int RewardId,
    int RewardCount,
    int PriceItemId,
    int PriceItemCount,
    int ProductCount,
    bool IsSoldOut,
    bool IsDiscount,
    int DiscountRate,
    DateTime? StartDate,
    DateTime? EndDate,
    bool IsBonus,
    int BonusAmount,
    int DisplayOrder,
    bool EnablePurchase,
    DateTime UpdatedAt)
{
    public static ShopProductDto From(ShopProduct p) => new(
        p.ProductID, p.ShopID, p.Name, p.ProductType, p.RewardID, p.RewardCount, p.PriceItemID, p.PriceItemCount,
        p.ProductCount, p.IsSoldOut, p.IsDiscount, p.DiscountRate, p.StartDate, p.EndDate, p.IsBonus, p.BonusAmount,
        p.DisplayOrder, p.EnablePurchase, p.UpdatedAt);
}

public sealed class EnableRequest
{
    public bool Enabled { get; set; }
}

/// <summary>商店管理：游戏内货币购买的商品配置（不涉及任何现金支付）。</summary>
[Route("api/shop")]
public sealed class ShopController : ApiControllerBase
{
    private static readonly string[] ProductTypes = { "ITEM", "REWARD", "CHARACTERCOSTUME" };

    private readonly GmDbContext _db;
    private readonly OperationLogger _log;

    public ShopController(GmDbContext db, OperationLogger log)
    {
        _db = db;
        _log = log;
    }

    [HttpGet("products")]
    public async Task<PagedResult<ShopProductDto>> List([FromQuery] ShopProductQuery query, CancellationToken ct)
    {
        var q = _db.ShopProducts.AsNoTracking();
        if (query.ShopId is { } shopId) q = q.Where(p => p.ShopID == shopId);

        q = query.Status switch
        {
            null or "" => q,
            "on" => q.Where(p => p.EnablePurchase),
            "off" => q.Where(p => !p.EnablePurchase),
            _ => throw ApiException.BadRequest($"无效的状态筛选：{query.Status}"),
        };

        var keyword = query.Keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var pattern = QueryHelpers.ContainsPattern(keyword);
            q = int.TryParse(keyword, out var id)
                ? q.Where(p => p.ProductID == id || EF.Functions.ILike(p.Name, pattern, "\\"))
                : q.Where(p => EF.Functions.ILike(p.Name, pattern, "\\"));
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(p => p.ShopID).ThenBy(p => p.DisplayOrder).ThenBy(p => p.ProductID)
            .Skip(query.Offset).Take(query.PageSize)
            .ToListAsync(ct);
        return new PagedResult<ShopProductDto>(rows.Select(ShopProductDto.From).ToList(), total);
    }

    /// <summary>已有商品用到的商店 ID，供筛选下拉使用。</summary>
    [HttpGet("shop-ids")]
    public Task<List<int>> ShopIds(CancellationToken ct)
        => _db.ShopProducts.Select(p => p.ShopID).Distinct().OrderBy(id => id).ToListAsync(ct);

    [HttpPost("products")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<ShopProductDto> Create(ShopProductRequest request, CancellationToken ct)
    {
        Validate(request);

        var productId = request.ProductId;
        if (productId == 0)
        {
            productId = (await _db.ShopProducts.MaxAsync(p => (int?)p.ProductID, ct) ?? 0) + 1;
        }
        else if (await _db.ShopProducts.AnyAsync(p => p.ProductID == productId, ct))
        {
            throw ApiException.Conflict($"商品 ID {productId} 已存在");
        }

        var product = new ShopProduct { ProductID = productId };
        Apply(product, request);
        _db.ShopProducts.Add(product);
        _log.Log(LogModules.Shop, "CreateProduct", $"新增商品 {product.Name}（ID {productId}，商店 {product.ShopID}）",
            "ShopProduct", productId.ToString(), ShopProductDto.From(product));
        await _db.SaveChangesAsync(ct);
        return ShopProductDto.From(product);
    }

    [HttpPut("products/{productId:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<ShopProductDto> Update(int productId, ShopProductRequest request, CancellationToken ct)
    {
        if (request.ProductId != productId) throw ApiException.BadRequest("商品 ID 不允许修改");
        Validate(request);

        var product = await _db.ShopProducts.FirstOrDefaultAsync(p => p.ProductID == productId, ct)
            ?? throw ApiException.NotFound($"商品 {productId} 不存在");
        var before = ShopProductDto.From(product);
        Apply(product, request);
        _log.Log(LogModules.Shop, "UpdateProduct", $"修改商品 {product.Name}（ID {productId}）",
            "ShopProduct", productId.ToString(), new { Before = before, After = ShopProductDto.From(product) });
        await _db.SaveChangesAsync(ct);
        return ShopProductDto.From(product);
    }

    [HttpPost("products/{productId:int}/enable")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<ShopProductDto> SetEnabled(int productId, EnableRequest request, CancellationToken ct)
    {
        var product = await _db.ShopProducts.FirstOrDefaultAsync(p => p.ProductID == productId, ct)
            ?? throw ApiException.NotFound($"商品 {productId} 不存在");

        if (product.EnablePurchase != request.Enabled)
        {
            product.EnablePurchase = request.Enabled;
            product.UpdatedAt = DateTime.UtcNow;
            _log.Log(LogModules.Shop, request.Enabled ? "EnableProduct" : "DisableProduct",
                $"{(request.Enabled ? "上架" : "下架")}商品 {product.Name}（ID {productId}）", "ShopProduct", productId.ToString());
            await _db.SaveChangesAsync(ct);
        }
        return ShopProductDto.From(product);
    }

    [HttpDelete("products/{productId:int}")]
    [Authorize(Roles = Roles.Writers)]
    public async Task<IActionResult> Delete(int productId, CancellationToken ct)
    {
        var product = await _db.ShopProducts.FirstOrDefaultAsync(p => p.ProductID == productId, ct)
            ?? throw ApiException.NotFound($"商品 {productId} 不存在");
        _db.ShopProducts.Remove(product);
        _log.Log(LogModules.Shop, "DeleteProduct", $"删除商品 {product.Name}（ID {productId}）",
            "ShopProduct", productId.ToString(), new { Deleted = ShopProductDto.From(product) });
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static void Validate(ShopProductRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw ApiException.BadRequest("请输入商品名称");
        if (!ProductTypes.Contains(request.ProductType))
        {
            throw ApiException.BadRequest($"无效的商品类型：{request.ProductType}（可选 {string.Join(" / ", ProductTypes)}）");
        }
        if (request.PriceItemCount > 0 && request.PriceItemId <= 0)
        {
            throw ApiException.BadRequest("有价格的商品必须填写货币道具 ID");
        }
        if (request.IsDiscount && request.DiscountRate is < 1 or > 99)
        {
            throw ApiException.BadRequest("开启折扣时，折扣必须在 1 到 99 之间");
        }
        if (request.StartDate is { } start && request.EndDate is { } end && end <= start)
        {
            throw ApiException.BadRequest("结束时间必须晚于开始时间");
        }
    }

    private static void Apply(ShopProduct product, ShopProductRequest request)
    {
        product.ShopID = request.ShopId;
        product.Name = request.Name.Trim();
        product.ProductType = request.ProductType;
        product.RewardID = request.RewardId;
        product.RewardCount = request.RewardCount;
        product.PriceItemID = request.PriceItemCount > 0 ? request.PriceItemId : 0;
        product.PriceItemCount = request.PriceItemCount;
        product.ProductCount = request.ProductCount;
        product.IsSoldOut = request.IsSoldOut;
        product.IsDiscount = request.IsDiscount;
        product.DiscountRate = request.IsDiscount ? request.DiscountRate : 0;
        product.StartDate = request.StartDate?.UtcDateTime;
        product.EndDate = request.EndDate?.UtcDateTime;
        product.IsBonus = request.IsBonus;
        product.BonusAmount = request.IsBonus ? request.BonusAmount : 0;
        product.DisplayOrder = request.DisplayOrder;
        product.EnablePurchase = request.EnablePurchase;
        product.UpdatedAt = DateTime.UtcNow;
    }
}
