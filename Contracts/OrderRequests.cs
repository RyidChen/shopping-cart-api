using System.ComponentModel.DataAnnotations;

namespace ShoppingCart.Api.Contracts;

public record CreateOrderRequest(
    Guid RequestId,
    [Range(1, int.MaxValue)] int ExpectedSubtotal,
    [Required] OrderDelivery Details,
    [Required, MinLength(1), MaxLength(50)] List<CreateOrderLine> Items);

public record OrderDelivery(
    [Required, StringLength(50)] string Name,
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(32)] string Phone,
    [Required, StringLength(250)] string Address,
    [Required, RegularExpression("^(cod|online)$")] string Payment);

public record CreateOrderLine(
    [Required, StringLength(64)] string ProductId,
    [Range(1, 99)] int Quantity,
    [Required] Dictionary<string, string> SelectedOptions);

// 訂單歷史與確認頁只需商品摘要，不回傳地址、電話或收件 Email。
public record OrderLineResponse(
    string ProductId, string Name, int UnitPrice, int Quantity, Dictionary<string, string> SelectedOptions);
public record OrderResponse(
    string OrderNumber, DateTime CreatedAt, int Subtotal, string Payment, List<OrderLineResponse> Items);
