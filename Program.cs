using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShoppingCart.Api.Data;
using ShoppingCart.Api.Middleware;
using ShoppingCart.Api.Models;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 1. 基本 API 服務：錯誤一律回傳 JSON，不把例外堆疊送給前台。
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

// 2. 正式資料庫使用 PostgreSQL。密碼由 User Secrets／環境變數提供，不寫在程式裡。
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("請先設定 ConnectionStrings:DefaultConnection，詳見 README 的資料庫設定。");
    options.UseNpgsql(connectionString);
});

// 3. Identity 已實作安全的密碼雜湊及登入失敗鎖定，不自行比較或儲存明碼密碼。
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
}).AddEntityFrameworkStores<ApplicationDbContext>();

// 4. 登入狀態放在 HttpOnly Cookie，JavaScript 不能讀取；正式環境只透過 HTTPS 傳送。
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "Curio.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.Path = "/";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.SameSite = builder.Configuration.GetValue<bool>("Authentication:CrossSiteCookies")
        ? SameSiteMode.None
        : SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;

    // API 需要 401／403，不能把未登入的請求轉到 HTML 登入頁。
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();

// 5. Cookie 跨來源請求只能信任明確列出的前台網址，不能使用萬用來源 *。
builder.Services.AddCors(options =>
{
    // 在服務建立時讀取最終設定，包含環境變數與測試／主機的設定覆寫。
    var frontendOrigins = builder.Configuration.GetSection("FrontendOrigins").Get<string[]>() ?? [];
    if (frontendOrigins.Length == 0 || frontendOrigins.Any(origin =>
        !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
        (uri.Scheme != "http" && uri.Scheme != "https") ||
        origin != uri.GetLeftPart(UriPartial.Authority)))
        throw new InvalidOperationException("FrontendOrigins 必須列出完整來源，例如 https://shop.example.com，不含尾端斜線。");
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(frontendOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

// 6. 每個 IP 的註冊／登入共用限額；帳號本身另有 Identity 的五次失敗鎖定。
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("AuthRateLimit:PermitLimit", 20),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();

// 請求處理順序：例外、跨來源、寫入檢查、限流與身分驗證。
app.UseExceptionHandler();
app.UseStatusCodePages();

// Render 在服務前端處理 HTTPS。此處不重複重導，以免代理後方出現重導循環。
// 如果另有自己的反向代理，請只信任該代理提供的 Forwarded Headers。
app.UseCors();
app.UseMiddleware<BrowserRequestMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// EnsureCreated 不會刪除資料，但應使用本專案專用的 PostgreSQL 資料庫。
await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await database.Database.EnsureCreatedAsync();
    if (database.Database.IsNpgsql())
        await database.EnsureOrdersTableAsync();
}

// 公開健康檢查與各 Controller 的 API 路由。
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapControllers();
app.Run();

// 讓 HTTP 整合測試能啟動同一個 API，不需另外維護測試版程式。
public partial class Program;
