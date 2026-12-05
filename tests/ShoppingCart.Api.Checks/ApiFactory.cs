using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShoppingCart.Api.Data;

namespace ShoppingCart.Api.Checks;

// 正式 API 一律用 PostgreSQL；測試以獨立 SQLite 暫存檔隔離，不接觸真實會員。
internal sealed class ApiFactory(int permitLimit = 100, string? existingDatabasePath = null) : WebApplicationFactory<global::Program>
{
    private readonly string databasePath = existingDatabasePath ??
        Path.Combine(Path.GetTempPath(), $"curio-auth-{Guid.NewGuid():N}.db");
    internal string DatabasePath => databasePath;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../")));
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=unused;Database=tests",
            ["FrontendOrigins:0"] = "http://127.0.0.1:5173",
            ["AuthRateLimit:PermitLimit"] = permitLimit.ToString(),
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:EventLog:LogLevel:Default"] = "None" // Windows 測試不寫入需要額外權限的事件日誌。
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite($"Data Source={databasePath};Pooling=False"));
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        // 只移除此測試剛建立、檔名帶隨機識別碼的暫存檔。
        if (existingDatabasePath is null)
            foreach (var suffix in new[] { "", "-shm", "-wal" }) File.Delete(databasePath + suffix);
    }
}
