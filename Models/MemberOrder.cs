namespace ShoppingCart.Api.Models;

// 固定保存下單當時的商品、單價與配送資料，日後商品更新不會改寫歷史。
public sealed class MemberOrder
{
    public string OrderNumber { get; set; } = "";
    public string UserId { get; set; } = "";
    public Guid RequestId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int Subtotal { get; set; }
    public string Payment { get; set; } = "";
    public string ItemsJson { get; set; } = "";
    public string DetailsJson { get; set; } = "";
}
