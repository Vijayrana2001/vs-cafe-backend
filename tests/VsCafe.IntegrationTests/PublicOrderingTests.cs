using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VsCafe.Api;
using VsCafe.Domain;
using VsCafe.Infrastructure;

namespace VsCafe.IntegrationTests;

public sealed class PublicOrderingTests
{
    [Fact]
    public async Task Public_catalog_and_guest_order_flow_use_database_and_scoped_token()
    {
        await using var factory = new CafeWebApplicationFactory();
        using var client = factory.CreateClient();

        var emptyCatalog = await client.GetAsync("/api/v1/public/cafes/not-configured/menu");
        Assert.Equal(HttpStatusCode.NotFound, emptyCatalog.StatusCode);

        var seed = await factory.SeedCafeAsync();
        var menuResponse = await client.GetAsync("/api/v1/public/cafes/database-cafe/menu");
        menuResponse.EnsureSuccessStatusCode();
        using var menu = JsonDocument.Parse(await menuResponse.Content.ReadAsStringAsync());
        Assert.Equal("Database-only latte", menu.RootElement.GetProperty("categories")[0].GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(5.25m, menu.RootElement.GetProperty("categories")[0].GetProperty("items")[0].GetProperty("price").GetDecimal());

        var tableResponse = await client.GetAsync("/api/v1/public/cafes/database-cafe/tables/QR-01");
        tableResponse.EnsureSuccessStatusCode();
        using var table = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        Assert.Equal(9, table.RootElement.GetProperty("tableNumber").GetInt32());

        var orderResponse = await client.PostAsJsonAsync("/api/v1/cafes/database-cafe/orders", new
        {
            tableCode = "QR-01",
            customerName = "Guest",
            items = new[] { new { menuItemId = seed.MenuItemId, quantity = 2 } }
        });
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        using var created = JsonDocument.Parse(await orderResponse.Content.ReadAsStringAsync());
        var orderId = created.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(10.50m, created.RootElement.GetProperty("total").GetDecimal());
        Assert.Equal("PendingPayment", created.RootElement.GetProperty("status").GetString());
        var guestToken = created.RootElement.GetProperty("guestAccessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(guestToken));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guestToken);
        var orderResponseRead = await client.GetAsync($"/api/v1/orders/{orderId}");
        orderResponseRead.EnsureSuccessStatusCode();
        using var order = JsonDocument.Parse(await orderResponseRead.Content.ReadAsStringAsync());
        Assert.Equal(orderId, order.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(10.50m, order.RootElement.GetProperty("total").GetDecimal());

        var managerLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "manager@database-cafe.test",
            password = "test-manager-password"
        });
        managerLogin.EnsureSuccessStatusCode();
        using var managerToken = JsonDocument.Parse(await managerLogin.Content.ReadAsStringAsync());
        Assert.Equal("Manager", managerToken.RootElement.GetProperty("role").GetString());
        var managerAccessToken = managerToken.RootElement.GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerAccessToken);

        var managerOrdersResponse = await client.GetAsync("/api/v1/manager/orders");
        managerOrdersResponse.EnsureSuccessStatusCode();
        using var managerOrders = JsonDocument.Parse(await managerOrdersResponse.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, managerOrders.RootElement.ValueKind);
        Assert.Equal("Guest", managerOrders.RootElement[0].GetProperty("customerName").GetString());

        var managerTablesResponse = await client.GetAsync("/api/v1/manager/tables");
        managerTablesResponse.EnsureSuccessStatusCode();
        using var managerTables = JsonDocument.Parse(await managerTablesResponse.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, managerTables.RootElement.ValueKind);
        Assert.Equal("QR-01", managerTables.RootElement[0].GetProperty("code").GetString());
        Assert.Equal(seed.CafeId, managerTables.RootElement[0].GetProperty("cafeId").GetGuid());

        var createTableResponse = await client.PostAsJsonAsync("/api/v1/manager/tables", new { code = "QR-02", number = 10 });
        createTableResponse.EnsureSuccessStatusCode();
        using var createdTable = JsonDocument.Parse(await createTableResponse.Content.ReadAsStringAsync());
        Assert.Equal("QR-02", createdTable.RootElement.GetProperty("code").GetString());
        Assert.Equal(10, createdTable.RootElement.GetProperty("number").GetInt32());
        Assert.False(createdTable.RootElement.TryGetProperty("cafe", out _));
        var duplicateTable = await client.PostAsJsonAsync("/api/v1/manager/tables", new { code = "QR-03", number = 10 });
        Assert.Equal(HttpStatusCode.Conflict, duplicateTable.StatusCode);

        var adminLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@database-cafe.test",
            password = "test-admin-password"
        });
        adminLogin.EnsureSuccessStatusCode();
        using var adminToken = JsonDocument.Parse(await adminLogin.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken.RootElement.GetProperty("accessToken").GetString());
        var adminCreateTable = await client.PostAsJsonAsync($"/api/v1/admin/cafes/{seed.CafeId}/tables", new { code = "QR-03", number = 11 });
        adminCreateTable.EnsureSuccessStatusCode();
        using var adminCreatedTable = JsonDocument.Parse(await adminCreateTable.Content.ReadAsStringAsync());
        Assert.Equal(seed.CafeId, adminCreatedTable.RootElement.GetProperty("cafeId").GetGuid());
        Assert.Equal("QR-03", adminCreatedTable.RootElement.GetProperty("code").GetString());
        var adminTablesResponse = await client.GetAsync($"/api/v1/admin/cafes/{seed.CafeId}/tables");
        adminTablesResponse.EnsureSuccessStatusCode();
        using var adminTables = JsonDocument.Parse(await adminTablesResponse.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, adminTables.RootElement.ValueKind);
        Assert.Equal(3, adminTables.RootElement.GetArrayLength());
    }

    private sealed class CafeWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _databaseName = Guid.NewGuid().ToString();
        private readonly string? _previousSigningKey = Environment.GetEnvironmentVariable("Jwt__SigningKey");

        public CafeWebApplicationFactory()
        {
            Environment.SetEnvironmentVariable("Jwt__SigningKey", null);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Jwt:Issuer"] = "VsCafe.Api",
                    ["Jwt:Audience"] = "VsCafe.Clients"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<CafeDbContext>>();
                services.RemoveAll<DbContextOptions>();
                services.RemoveAll<CafeDbContext>();
                services.RemoveAll<IDbContextOptionsConfiguration<CafeDbContext>>();
                services.AddDbContext<CafeDbContext>(options => options
                    .UseInMemoryDatabase(_databaseName)
                    .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            });
        }

        public async Task<(Guid CafeId, Guid MenuItemId)> SeedCafeAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
            var cafe = new Cafe { Name = "Database Cafe", Slug = "database-cafe", Currency = "USD", TimeZone = "America/New_York" };
            var table = new CafeTable { CafeId = cafe.Id, Cafe = cafe, Code = "QR-01", Number = 9 };
            var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Drinks" };
            var menuItem = new MenuItem
            {
                CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category,
                Name = "Database-only latte", Description = "Test fixture row", Price = 5.25m
            };
            var passwordService = new PasswordService();
            var manager = new CafeUser
            {
                CafeId = cafe.Id, Email = "manager@database-cafe.test", DisplayName = "Test Manager",
                Role = UserRole.Manager, PasswordHash = passwordService.Hash("test-manager-password")
            };
            var admin = new CafeUser
            {
                Email = "admin@database-cafe.test", DisplayName = "Test Admin",
                Role = UserRole.SuperAdmin, PasswordHash = passwordService.Hash("test-admin-password")
            };
            db.AddRange(cafe, table, category, menuItem, manager, admin);
            await db.SaveChangesAsync();
            return (cafe.Id, menuItem.Id);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Environment.SetEnvironmentVariable("Jwt__SigningKey", _previousSigningKey);
        }
    }
}
