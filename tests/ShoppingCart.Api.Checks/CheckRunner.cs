using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShoppingCart.Api.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShoppingCart.Api.Checks;

// 不額外安裝測試框架：啟動真實 HTTP pipeline，失敗時以非零結束碼回報。
internal static class CheckRunner
{
    private const string Origin = "http://127.0.0.1:5173";
    private static int passed;

    private static async Task Main()
    {
        await using var factory = new ApiFactory();
        using var client = CreateClient(factory);

        // 共用同一個測試資料庫，依序驗證從註冊、下單到重新啟動的流程。
        var member = new TestMember(
            "  測試會員  ",
            " Member@Example.com ",
            "TestPass123!",
            "TestPass123!");

        await CheckGuestAccess(client);
        var memberId = await CheckRegistration(client, member);
        await CheckLogin(client, member);
        var orderNumber = await CheckOrders(factory, client, member, memberId);
        await CheckBrowserRequestsAndLogout(factory, client, member);
        await CheckPersistence(factory, member, memberId, orderNumber);
        await CheckAccountLockout(client, member);
        await CheckRateLimit();

        Console.WriteLine($"\n全部 {passed} 項 HTTP 檢查通過。");
    }

    private static async Task CheckGuestAccess(HttpClient client)
    {
        await CheckStatus(
            await client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized,
            "未登入的 me 回傳 401");
        await CheckStatus(
            await client.GetAsync("/api/orders"),
            HttpStatusCode.Unauthorized,
            "未登入不能讀取訂單");
    }

    private static async Task<string> CheckRegistration(HttpClient client, TestMember member)
    {
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Email = "invalid" }),
            HttpStatusCode.BadRequest,
            "拒絕無效 Email");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Name = "   " }),
            HttpStatusCode.BadRequest,
            "拒絕空白姓名");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Password = "weak", ConfirmPassword = "weak" }),
            HttpStatusCode.BadRequest,
            "拒絕過短密碼");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Password = "abcdefgh", ConfirmPassword = "abcdefgh" }),
            HttpStatusCode.BadRequest,
            "拒絕不符合規則的密碼");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { ConfirmPassword = "Different123" }),
            HttpStatusCode.BadRequest,
            "拒絕不一致的確認密碼");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Name = new string('長', 21) }),
            HttpStatusCode.BadRequest,
            "拒絕過長姓名");

        var tooLongPassword = "Aa1" + new string('a', 18);

        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Password = tooLongPassword, ConfirmPassword = tooLongPassword }),
            HttpStatusCode.BadRequest,
            "拒絕 21 字元密碼");

        var registered = await client.PostAsJsonAsync("/api/auth/register", member);

        await CheckStatus(
            registered,
            HttpStatusCode.Created,
            "註冊成功");

        var user = await registered.Content.ReadFromJsonAsync<JsonElement>();

        Check(user.GetProperty("name").GetString() == "測試會員" && user.GetProperty("email").GetString() == "member@example.com", "會員資料已正規化");
        Check(user.EnumerateObject().Select(field => field.Name).Order().SequenceEqual(new[] { "email", "id", "name" }), "回應只包含 id/name/email");

        await CheckStatus(
            await client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized,
            "註冊後不會自動登入");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", member with { Email = "MEMBER@example.com" }),
            HttpStatusCode.Conflict,
            "Email 不分大小寫且不得重複");

        return user.GetProperty("id").GetString()!;
    }

    private static async Task CheckLogin(HttpClient client, TestMember member)
    {
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/login", new { email = "member@example.com", password = "wrong" }),
            HttpStatusCode.Unauthorized,
            "錯誤密碼回傳 401");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/login", new { email = "missing@example.com", password = "wrong" }),
            HttpStatusCode.Unauthorized,
            "不存在的帳號亦回傳 401");

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = " MEMBER@example.com ", password = member.Password });

        await CheckStatus(
            login,
            HttpStatusCode.OK,
            "登入成功");

        var cookie = string.Join(";", login.Headers.GetValues("Set-Cookie"));

        Check(cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase) && cookie.Contains("secure", StringComparison.OrdinalIgnoreCase), "正式 Cookie 有 HttpOnly 與 Secure");
        await CheckStatus(
            await client.GetAsync("/api/auth/me"),
            HttpStatusCode.OK,
            "Cookie 可查詢目前會員");
    }

    private static async Task<string> CheckOrders(
        ApiFactory factory,
        HttpClient client,
        TestMember member,
        string memberId)
    {
        client.DefaultRequestHeaders.Add("X-Expected-Member-Id", memberId);

        var order = new
        {
            requestId = Guid.NewGuid(),
            expectedSubtotal = 4360,
            details = new
            {
                name = "測試收件人",
                email = "recipient@example.com",
                phone = "0912-345-678",
                address = "測試地址",
                payment = "cod"
            },
            items = new[]
            {
                new
                {
                    productId = "halo-lamp",
                    quantity = 2,
                    unitPrice = 1,
                    selectedOptions = new Dictionary<string, string> { ["燈色"] = "暖白光" }
                }
            }
        };
        await CheckStatus(
            await client.PostAsJsonAsync("/api/orders", order with { expectedSubtotal = 2 }),
            HttpStatusCode.Conflict,
            "不接受前端竄改的總額");
        using (var untrusted = new HttpRequestMessage(HttpMethod.Post, "/api/orders") { Content = JsonContent.Create(order) })
        {
            untrusted.Headers.Add("Origin", "https://untrusted.example");
            await CheckStatus(
                await client.SendAsync(untrusted),
                HttpStatusCode.Forbidden,
                "訂單寫入也拒絕不可信 Origin");
        }
        var createdOrder = await client.PostAsJsonAsync("/api/orders", order);
        await CheckStatus(
            createdOrder,
            HttpStatusCode.Created,
            "登入會員可以建立訂單");
        var receipt = await createdOrder.Content.ReadFromJsonAsync<JsonElement>();
        var orderNumber = receipt.GetProperty("orderNumber").GetString()!;
        Check(receipt.GetProperty("subtotal").GetInt32() == 4360 && !receipt.TryGetProperty("details", out _), "依後端價格計算且不回傳收件資料");
        var retry = await client.PostAsJsonAsync("/api/orders", order);
        await CheckStatus(
            retry,
            HttpStatusCode.OK,
            "同一請求 ID 重送回傳原訂單");
        Check((await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderNumber").GetString() == orderNumber, "重試使用同一訂單編號");
        var changedRetry = await client.PostAsJsonAsync("/api/orders", order with { details = order.details with { address = "新的地址" } });
        await CheckStatus(
            changedRetry,
            HttpStatusCode.Conflict,
            "重試變更地址時不宣稱已更新舊訂單");
        Check((await changedRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString() == "order_already_exists", "回傳可辨識的重試衝突");
        var history = await client.GetFromJsonAsync<JsonElement>("/api/orders");
        Check(history.GetProperty("orders").GetArrayLength() == 1, "重送不新增紀錄");
        await CheckStatus(
            await client.GetAsync($"/api/orders/{orderNumber}"),
            HttpStatusCode.OK,
            "可讀取自己的訂單");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/orders", order with { requestId = Guid.NewGuid(), items = [order.items[0] with { quantity = 99 }] }),
            HttpStatusCode.BadRequest,
            "拒絕超過商品數量上限");
        using (var otherClient = CreateClient(factory))
        {
            var other = member with { Email = order.details.email };
            var registeredOther = await otherClient.PostAsJsonAsync("/api/auth/register", other);
            await CheckStatus(
                registeredOther,
                HttpStatusCode.Created,
                "建立第二位訂單隔離測試會員");
            await CheckStatus(
                await otherClient.PostAsJsonAsync("/api/auth/login", new { other.Email, other.Password }),
                HttpStatusCode.OK,
                "第二位會員登入");
            otherClient.DefaultRequestHeaders.Add("X-Expected-Member-Id", memberId);
            await CheckStatus(
                await otherClient.GetAsync("/api/orders"),
                HttpStatusCode.Unauthorized,
                "其他分頁切換 Cookie 時不回傳另一個帳號的訂單");
            await CheckStatus(
                await otherClient.PostAsJsonAsync("/api/orders", order),
                HttpStatusCode.Unauthorized,
                "Cookie 與畫面身分不符時不建立訂單");
            otherClient.DefaultRequestHeaders.Remove("X-Expected-Member-Id");
            otherClient.DefaultRequestHeaders.Add("X-Expected-Member-Id",
                (await registeredOther.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());
            var otherHistory = await otherClient.GetFromJsonAsync<JsonElement>("/api/orders");
            Check(otherHistory.GetProperty("orders").GetArrayLength() == 0, "收件 Email 不決定訂單歸屬");
            await CheckStatus(
                await otherClient.GetAsync($"/api/orders/{orderNumber}"),
                HttpStatusCode.NotFound,
                "不公開其他會員訂單");
        }

        return orderNumber;
    }

    private static async Task CheckBrowserRequestsAndLogout(
        ApiFactory factory,
        HttpClient client,
        TestMember member)
    {
        using (var missingHeader = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false }))
        {
            await CheckStatus(
                await missingHeader.PostAsJsonAsync("/api/auth/login", member),
                HttpStatusCode.BadRequest,
                "拒絕缺少 CSRF 自訂標頭的請求");
        }
        using (var evil = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout"))
        {
            evil.Headers.Add("Origin", "https://untrusted.example");
            await CheckStatus(
                await client.SendAsync(evil),
                HttpStatusCode.Forbidden,
                "拒絕不可信 Origin，會員不會被登出");
        }
        await CheckStatus(
            await client.GetAsync("/api/auth/me"),
            HttpStatusCode.OK,
            "被拒絕的登出未改變會員狀態");
        using (var developmentOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout"))
        {
            developmentOrigin.Headers.Add("Origin", "http://localhost:5173");
            await CheckStatus(
                await client.SendAsync(developmentOrigin),
                HttpStatusCode.Forbidden,
                "正式設定不會繼承未設定的本機開發來源");
        }
        using (var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login"))
        {
            preflight.Headers.Add("Origin", Origin);
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            preflight.Headers.Add("Access-Control-Request-Headers", "content-type,x-requested-with");
            var response = await client.SendAsync(preflight);
            Check(response.Headers.GetValues("Access-Control-Allow-Origin").Single() == Origin && response.Headers.GetValues("Access-Control-Allow-Credentials").Single() == "true", "可信來源的 CORS 預檢允許 Cookie");
        }
        await CheckStatus(
            await client.PostAsync("/api/auth/logout", null),
            HttpStatusCode.NoContent,
            "登出成功");
        await CheckStatus(
            await client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized,
            "登出後 me 回傳 401");
        await CheckStatus(
            await client.PostAsync("/api/auth/logout", null),
            HttpStatusCode.NoContent,
            "重複登出仍成功");

        // 密碼保留原始空白，不能因為 trim 而誤登入。
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/login", new { email = "member@example.com", password = " " + member.Password }),
            HttpStatusCode.Unauthorized,
            "不修剪輸入密碼");
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/login", new { email = "member@example.com", password = member.Password }),
            HttpStatusCode.OK,
            "錯誤登入後可正常重試");
    }

    private static async Task CheckPersistence(
        ApiFactory factory,
        TestMember member,
        string memberId,
        string orderNumber)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = await database.Users.SingleAsync(user => user.Email == "member@example.com");
            Check(stored.PasswordHash is not null && stored.PasswordHash != member.Password, "資料庫保存 Identity 雜湊，沒有明碼密碼");
        }
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Check(await database.Users.CountAsync() == 2, "新 DbContext 可讀取已保存會員");
        }

        // 重新啟動一個獨立 API host，使用同一個檔案，確認帳號不是只存在記憶體。
        await using (var reopenedFactory = new ApiFactory(existingDatabasePath: factory.DatabasePath))
        {
            using var reopenedClient = CreateClient(reopenedFactory);
            reopenedClient.DefaultRequestHeaders.Add("X-Expected-Member-Id", memberId);
            await CheckStatus(
                await reopenedClient.PostAsJsonAsync("/api/auth/login", new { email = "member@example.com", password = member.Password }),
                HttpStatusCode.OK,
                "新的 API host 可登入已保存帳號");
            await CheckStatus(
                await reopenedClient.GetAsync($"/api/orders/{orderNumber}"),
                HttpStatusCode.OK,
                "重新啟動後訂單仍存在");
        }
    }

    private static async Task CheckAccountLockout(HttpClient client, TestMember member)
    {
        var locked = member with { Email = "locked@example.com" };
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/register", locked),
            HttpStatusCode.Created,
            "建立鎖定測試會員");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostAsJsonAsync("/api/auth/login", new { email = locked.Email, password = "wrong" });
        }
        await CheckStatus(
            await client.PostAsJsonAsync("/api/auth/login", new { email = locked.Email, password = locked.Password }),
            HttpStatusCode.Unauthorized,
            "失敗五次後暫時鎖定，正確密碼亦不可登入");
    }

    private static async Task CheckRateLimit()
    {
        await using var limitedFactory = new ApiFactory(permitLimit: 1);
        using var limitedClient = CreateClient(limitedFactory);
        await limitedClient.PostAsJsonAsync("/api/auth/login", new { email = "missing@example.com", password = "wrong" });
        await CheckStatus(
            await limitedClient.PostAsJsonAsync("/api/auth/login", new { email = "missing@example.com", password = "wrong" }),
            HttpStatusCode.TooManyRequests,
            "過量請求回傳 429");
    }

    private static HttpClient CreateClient(ApiFactory factory)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        return client;
    }

    private static async Task CheckStatus(HttpResponseMessage response, HttpStatusCode expected, string name)
    {
        if (response.StatusCode != expected)
            throw new InvalidOperationException($"{name}：預期 {(int)expected}，收到 {(int)response.StatusCode}。{await response.Content.ReadAsStringAsync()}");
        Check(true, name);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        passed++;
        Console.WriteLine($"PASS {name}");
    }

    private sealed record TestMember(
        string Name,
        string Email,
        string Password,
        string ConfirmPassword);
}
