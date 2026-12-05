namespace ShoppingCart.Api.Middleware;

// 自訂標頭讓跨來源操作必須通過 CORS 預檢，再核對 Origin，防止跨站表單操作登入 Cookie。
// 登入身分仍由 Identity Cookie 驗證。
public sealed class BrowserRequestMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private readonly string[] trustedOrigins =
        configuration.GetSection("FrontendOrigins").Get<string[]>() ?? [];

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsPost(request.Method) &&
            (request.Path.StartsWithSegments("/api/auth") || request.Path.StartsWithSegments("/api/orders")))
        {
            if (request.Headers["X-Requested-With"] != "XMLHttpRequest")
            {
                await Results.Problem(statusCode: 400, title: "缺少必要的請求標頭。",
                    detail: "請加上 X-Requested-With: XMLHttpRequest。").ExecuteAsync(context);
                return;
            }

            // curl／Postman 可以不帶 Origin；瀏覽器帶了 Origin 時，必須是已設定的可信來源。
            var origin = request.Headers.Origin.ToString();
            if (origin.Length > 0 && !trustedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                await Results.Problem(statusCode: 403, title: "不允許此來源執行此操作。")
                    .ExecuteAsync(context);
                return;
            }
        }
        await next(context);
    }
}
