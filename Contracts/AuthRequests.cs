using ShoppingCart.Api.Models;
using System.ComponentModel.DataAnnotations;

namespace ShoppingCart.Api.Contracts;

// Request 只放前台可以傳入的欄位，不能讓前台自行設定會員 Id、角色或密碼雜湊。
public class RegisterRequest
{
    [Required(ErrorMessage = "請輸入會員名稱。")]
    [StringLength(20, ErrorMessage = "會員名稱最多 20 個字。")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "請輸入電子郵件。")]
    [EmailAddress(ErrorMessage = "電子郵件格式不正確。")]
    [StringLength(254, ErrorMessage = "電子郵件過長。")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "請輸入密碼。")]
    [StringLength(20, MinimumLength = 8, ErrorMessage = "密碼長度須為 8 至 20 個字元。")]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "請再次輸入密碼。")]
    [Compare(nameof(Password), ErrorMessage = "兩次輸入的密碼不一致。")]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginRequest
{
    [Required(ErrorMessage = "請輸入電子郵件。")]
    [EmailAddress(ErrorMessage = "電子郵件格式不正確。")]
    [StringLength(254)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "請輸入密碼。")]
    [StringLength(128)]
    public string Password { get; set; } = "";
}

// 不直接回傳 ApplicationUser，避免意外暴露 PasswordHash、SecurityStamp 等內部欄位。
public record MemberResponse(string Id, string Name, string Email)
{
    public static MemberResponse FromUser(ApplicationUser user) =>
        new(user.Id, user.Name, user.Email!);
}
