using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ShoppingCart.Api.Models;

namespace ShoppingCart.Api.Data;

// 資料庫連線的入口。IdentityDbContext 會建立標準會員與角色資料表。
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<MemberOrder> Orders => Set<MemberOrder>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>()
            .Property(user => user.Name)
            .HasMaxLength(50);

        builder.Entity<MemberOrder>(entity =>
        {
            entity.HasKey(order => order.OrderNumber);
            entity.Property(order => order.OrderNumber).HasMaxLength(35);
            entity.Property(order => order.Payment).HasMaxLength(10);

            // 同一會員只能以同一個 requestId 建立一筆訂單。
            entity.HasIndex(order => new { order.UserId, order.RequestId }).IsUnique();
            entity.HasIndex(order => new { order.UserId, order.CreatedAt });

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(order => order.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    // 先前只有 Identity 表的 PostgreSQL 不會被 EnsureCreated 補表；只新增缺少的訂單表與索引。
    public Task EnsureOrdersTableAsync() => Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "Orders" (
            "OrderNumber" varchar(35) PRIMARY KEY,
            "UserId" text NOT NULL REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT,
            "RequestId" uuid NOT NULL,
            "CreatedAt" timestamptz NOT NULL,
            "Subtotal" integer NOT NULL,
            "Payment" varchar(10) NOT NULL,
            "ItemsJson" text NOT NULL,
            "DetailsJson" text NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Orders_UserId_RequestId" ON "Orders" ("UserId", "RequestId");
        CREATE INDEX IF NOT EXISTS "IX_Orders_UserId_CreatedAt" ON "Orders" ("UserId", "CreatedAt");
        """);
}
