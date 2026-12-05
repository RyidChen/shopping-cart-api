using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ShoppingCart.Api.Contracts;
using ShoppingCart.Api.Data;
using ShoppingCart.Api.Models;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShoppingCart.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/orders")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrdersController(ApplicationDbContext database) : ControllerBase
{
    private const int PageSize = 20;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // 每次查詢都先用 Cookie 的會員 ID 篩選，不使用前端傳來的會員 ID 或收件 Email。
    private string MemberId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private IQueryable<MemberOrder> MyOrders => database.Orders
        .AsNoTracking()
        .Where(order => order.UserId == MemberId);

    // Cookie 可能因其他分頁登入而換人；比對畫面的身分，絕不以標頭查詢會員。
    private bool IsExpectedMember => Request.Headers["X-Expected-Member-Id"] == MemberId;

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        CancellationToken cancellationToken = default)
    {
        if (!IsExpectedMember)
        {
            return Unauthorized();
        }
        if (page is < 1 or > 10000)
        {
            return BadRequest();
        }

        var rows = await MyOrders
            .OrderByDescending(order => order.CreatedAt)
            .ThenByDescending(order => order.OrderNumber)
            .Skip((page - 1) * PageSize)
            .Take(PageSize + 1)
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            orders = rows.Take(PageSize).Select(ToResponse),
            hasMore = rows.Count > PageSize
        });
    }

    [HttpGet("{orderNumber}")]
    public async Task<IActionResult> Get(string orderNumber, CancellationToken cancellationToken)
    {
        if (!IsExpectedMember)
        {
            return Unauthorized();
        }

        var order = await MyOrders.SingleOrDefaultAsync(
            row => row.OrderNumber == orderNumber,
            cancellationToken);
        return order is null ? NotFound() : Ok(ToResponse(order));
    }

    [HttpPost]
    [RequestSizeLimit(32_768)]
    public async Task<IActionResult> Create(CreateOrderRequest request, CancellationToken cancellationToken)
    {
        if (!IsExpectedMember)
        {
            return Unauthorized();
        }
        if (request.RequestId == Guid.Empty)
        {
            return BadRequest();
        }

        // 已處理過的 requestId 優先交給 Replay 判斷，避免重複建立訂單。
        var memberId = MemberId;
        var delivery = NormalizeDelivery(request.Details);
        var existing = await FindRequest(request.RequestId, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, request, delivery);
        }

        if (!Regex.IsMatch(delivery.Phone, @"^[0-9]{8,15}$"))
            return Problem(statusCode: 400, title: "聯絡電話格式不正確。");

        var items = new List<OrderLineResponse>();
        var quantities = new Dictionary<string, int>();
        foreach (var item in request.Items)
        {
            if (item is null ||
                !OrderCatalog.Products.TryGetValue(item.ProductId, out var product) ||
                item.SelectedOptions.Count != 1 ||
                !item.SelectedOptions.TryGetValue(product.Option, out var option) ||
                !product.Values.Contains(option, StringComparer.Ordinal))
                return Problem(statusCode: 400, title: "商品已下架或規格不符。");

            // 同商品不同規格也計入同一數量上限，避免拆成多列繞過檢查。
            var totalQuantity = quantities.GetValueOrDefault(item.ProductId) + item.Quantity;
            if (totalQuantity > product.MaxQuantity)
                return Problem(statusCode: 400, title: "商品數量超過可購買上限。");
            quantities[item.ProductId] = totalQuantity;
            items.Add(new(
                item.ProductId,
                product.Name,
                product.Price,
                item.Quantity,
                item.SelectedOptions));
        }

        var subtotal = items.Sum(item => item.UnitPrice * item.Quantity);
        if (subtotal != request.ExpectedSubtotal)
            return Problem(statusCode: 409, title: "商品金額已變更，請重新確認購物車。");

        var order = new MemberOrder
        {
            OrderNumber = $"CR-{Guid.NewGuid():N}",
            UserId = memberId,
            RequestId = request.RequestId,
            CreatedAt = DateTime.UtcNow,
            Subtotal = subtotal,
            Payment = request.Details.Payment,
            ItemsJson = JsonSerializer.Serialize(items, JsonOptions),
            DetailsJson = JsonSerializer.Serialize(delivery, JsonOptions)
        };
        database.Orders.Add(order);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (
            error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // 同一會員的重試可能同時送達，唯一索引會讓其中一筆讀回已建立的訂單。
            var saved = await FindRequest(request.RequestId, cancellationToken);
            if (saved is null)
            {
                throw;
            }
            return Replay(saved, request, delivery);
        }

        return CreatedAtAction(
            nameof(Get),
            new { orderNumber = order.OrderNumber },
            ToResponse(order));
    }

    private Task<MemberOrder?> FindRequest(Guid requestId, CancellationToken cancellationToken) =>
        MyOrders.SingleOrDefaultAsync(order => order.RequestId == requestId, cancellationToken);

    // 逾時後若改了收件資料，不把舊訂單誤報為已依新資料建立，也不另建一筆。
    private IActionResult Replay(MemberOrder saved, CreateOrderRequest request, OrderDelivery delivery)
    {
        var previous = ToResponse(saved);
        var sameItems = previous.Items.Count == request.Items.Count &&
            previous.Items.Zip(request.Items).All(pair =>
                pair.Second is not null &&
                pair.First.ProductId == pair.Second.ProductId &&
                pair.First.Quantity == pair.Second.Quantity &&
                pair.First.SelectedOptions.Count == pair.Second.SelectedOptions.Count &&
                pair.First.SelectedOptions.All(option =>
                    pair.Second.SelectedOptions.TryGetValue(option.Key, out var value) && value == option.Value));

        if (sameItems &&
            saved.Subtotal == request.ExpectedSubtotal &&
            saved.DetailsJson == JsonSerializer.Serialize(delivery, JsonOptions))
            return Ok(previous);

        return Problem(
            statusCode: 409,
            title: "先前的訂單已建立，這次變更未送出。",
            extensions: new Dictionary<string, object?> { ["code"] = "order_already_exists" });
    }

    private static OrderDelivery NormalizeDelivery(OrderDelivery delivery) => delivery with
    {
        Name = delivery.Name.Trim(),
        Email = delivery.Email.Trim(),
        Address = delivery.Address.Trim(),
        Phone = Regex.Replace(delivery.Phone, @"[\s-]", "")
    };

    private static OrderResponse ToResponse(MemberOrder order) =>
        new(
            order.OrderNumber,
            DateTime.SpecifyKind(order.CreatedAt, DateTimeKind.Utc),
            order.Subtotal,
            order.Payment,
            JsonSerializer.Deserialize<List<OrderLineResponse>>(order.ItemsJson, JsonOptions)!);
}
