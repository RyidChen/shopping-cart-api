using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ShoppingCart.Api.Contracts;
using ShoppingCart.Api.Models;

namespace ShoppingCart.Api.Controllers;

[ApiController]
[Route("api/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuthController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager) : ControllerBase
{
    // POST /api/auth/register：建立會員，完成後由前台另行呼叫登入。
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        // 展示用帳號保留給前台。
        if (email == "demo@curio.test")
        {
            return DuplicateEmail();
        }

        if (await userManager.FindByEmailAsync(email) is not null)
            return DuplicateEmail();

        var user = new ApplicationUser
        {
            Name = request.Name.Trim(),
            UserName = email,
            Email = email
        };

        IdentityResult result;
        try
        {
            // CreateAsync 會先驗證密碼規則，再產生雜湊；不要自行保存 request.Password。
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // 同時送出兩筆相同 Email 時，資料庫的唯一索引仍會擋下第二筆。
            return DuplicateEmail();
        }

        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                return DuplicateEmail();

            foreach (var error in result.Errors)
            {
                var field = error.Code.StartsWith("Password", StringComparison.Ordinal)
                    ? "password"
                    : "email";
                ModelState.AddModelError(field, error.Code switch
                {
                    "PasswordTooShort" => "密碼至少需要 8 個字元。",
                    "PasswordRequiresUpper" => "密碼須包含大寫英文字母。",
                    "PasswordRequiresLower" => "密碼須包含小寫英文字母。",
                    "PasswordRequiresDigit" => "密碼須包含數字。",
                    "InvalidEmail" or "InvalidUserName" => "請使用有效的電子郵件地址。",
                    _ => "會員資料不符合規則，請檢查後重試。"
                });
            }

            return ValidationProblem(ModelState);
        }

        return StatusCode(StatusCodes.Status201Created, MemberResponse.FromUser(user));
    }

    // POST /api/auth/login：正確帳密取得 Cookie；不回傳或建立前台需要保存的 token。
    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return InvalidLogin();
        }

        var result = await signInManager.PasswordSignInAsync(
            user,
            request.Password,
            isPersistent: false,
            lockoutOnFailure: true);

        // 帳號不存在、密碼錯誤與暫時鎖定都用同一訊息，避免透露帳號是否存在。
        if (!result.Succeeded)
        {
            return InvalidLogin();
        }
        return Ok(MemberResponse.FromUser(user));
    }

    // GET /api/auth/me：從 Cookie 取得身分，再向資料庫確認會員仍存在。
    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await userManager.GetUserAsync(User);
        return user is null ? InvalidLogin() : Ok(MemberResponse.FromUser(user));
    }

    // POST /api/auth/logout：刪除目前瀏覽器的登入 Cookie。未登入時也可安全呼叫。
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return NoContent();
    }

    private ObjectResult DuplicateEmail() =>
        Problem(statusCode: 409, title: "此電子郵件已註冊，請直接登入。");

    private ObjectResult InvalidLogin() =>
        Problem(statusCode: 401, title: "電子郵件或密碼不正確，請再試一次。");
}
