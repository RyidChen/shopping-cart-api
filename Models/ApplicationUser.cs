using Microsoft.AspNetCore.Identity;

namespace ShoppingCart.Api.Models;

// Identity 已提供 Id、Email、密碼雜湊與登入鎖定；只補上商城需要的姓名。
public class ApplicationUser : IdentityUser
{
    public string Name { get; set; } = "";
}
