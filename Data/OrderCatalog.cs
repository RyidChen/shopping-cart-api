namespace ShoppingCart.Api.Data;

// 商品仍是靜態型錄，這裡是後端核價與單筆訂單數量上限的來源。
// 接上商品資料庫時改讀正式商品及庫存；目前不做跨訂單扣庫存或付款。
internal record OrderProduct(string Name, int Price, int MaxQuantity, string Option, string[] Values);

internal static class OrderCatalog
{
    internal static readonly IReadOnlyDictionary<string, OrderProduct> Products = new Dictionary<string, OrderProduct>
    {
        ["aura-headphones"] = new("Aura 無線耳機", 3280, 18, "顏色", ["曜石黑"]),
        ["lino-chair"] = new("Lino 休閒椅", 6900, 6, "材質", ["燕麥色布料"]),
        ["halo-lamp"] = new("Halo 桌燈", 2180, 12, "燈色", ["暖白光"]),
        ["mori-skincare"] = new("Mori 保養組", 1680, 24, "規格", ["旅行組"]),
        ["arc-keyboard"] = new("Arc 機械鍵盤", 2980, 9, "軸體", ["靜音線性軸"]),
        ["terra-bag"] = new("Terra 肩背包", 3580, 15, "顏色", ["赭棕色"]),
        ["sono-speaker"] = new("Sono 藍牙喇叭", 1880, 20, "顏色", ["砂岩米"]),
        ["fold-table"] = new("Fold 邊桌", 2680, 7, "桌面", ["淺橡木"]),
        ["linen-set"] = new("Linen 寢具組", 3980, 11, "尺寸", ["雙人", "加大雙人"]),
        ["note-watch"] = new("Note 腕錶", 4280, 10, "錶帶", ["沙色織帶"]),
        ["clay-vase"] = new("Clay 花器", 1480, 14, "材質", ["陶土"]),
    };
}
