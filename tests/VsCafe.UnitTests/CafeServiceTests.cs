using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VsCafe.Application;
using VsCafe.Domain;
using VsCafe.Infrastructure;

namespace VsCafe.UnitTests;

public sealed class CafeServiceTests
{
    [Fact]
    public async Task Order_uses_database_price_and_guest_token_is_limited_to_that_order()
    {
        await using var db = CreateDatabase();
        var cafe = new Cafe { Name = "Database Cafe", Slug = "database-cafe", Currency = "INR", TimeZone = "Asia/Kolkata" };
        var table = new CafeTable { CafeId = cafe.Id, Cafe = cafe, Code = "T-01", Number = 1 };
        var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Menu" };
        var menuItem = new MenuItem { CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category, Name = "Item from SQL", Price = 125.50m };
        db.AddRange(cafe, table, category, menuItem);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var created = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(table.Code, "Customer", null, [new OrderItemRequest(menuItem.Id, 2)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);

        Assert.Equal(OrderStatus.PendingPayment, created.Status);
        Assert.Equal(251m, created.Total);
        Assert.Equal("Item from SQL", Assert.Single(created.Items).Name);
        Assert.False(string.IsNullOrWhiteSpace(created.GuestAccessToken));
        Assert.NotNull(created.GuestTokenExpiresAt);

        var guest = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "Guest"),
            new Claim("orderId", created.Id.ToString())
        ], "test"));
        Assert.Equal(created.Id, (await service.GetOrderAsync(created.Id, guest, CancellationToken.None)).Id);

        var otherGuest = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "Guest"),
            new Claim("orderId", Guid.NewGuid().ToString())
        ], "test"));
        var forbidden = await Assert.ThrowsAsync<AppException>(() => service.GetOrderAsync(created.Id, otherGuest, CancellationToken.None));
        Assert.Equal(403, forbidden.StatusCode);
    }

    [Fact]
    public async Task Order_without_table_code_is_allowed_for_takeaway()
    {
        await using var db = CreateDatabase();
        var cafe = new Cafe { Name = "Takeaway Cafe", Slug = "takeaway-cafe", Currency = "INR", TimeZone = "Asia/Kolkata" };
        var table = new CafeTable { CafeId = cafe.Id, Cafe = cafe, Code = "T-01", Number = 1 };
        var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Menu" };
        var menuItem = new MenuItem { CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category, Name = "Filter Coffee", Price = 80m };
        db.AddRange(cafe, table, category, menuItem);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var created = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(null, "Walk-in Customer", null, [new OrderItemRequest(menuItem.Id, 1)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);

        Assert.Equal(0, created.TableNumber);
        Assert.Null((await db.Orders.SingleAsync()).TableId);
        Assert.False(string.IsNullOrWhiteSpace(created.GuestAccessToken));
        Assert.Equal("T-01", Assert.Single(await service.GetActiveTablesAsync(cafe.Slug, CancellationToken.None)).Code);

        table.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Empty(await service.GetActiveTablesAsync(cafe.Slug, CancellationToken.None));
    }

    [Fact]
    public async Task Order_lookup_by_number_and_phone_issues_a_scoped_guest_token()
    {
        await using var db = CreateDatabase();
        var cafe = new Cafe { Name = "Lookup Cafe", Slug = "lookup-cafe", Currency = "INR", TimeZone = "Asia/Kolkata" };
        var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Menu" };
        var menuItem = new MenuItem { CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category, Name = "Latte", Price = 160m };
        db.AddRange(cafe, category, menuItem);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var created = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(null, "Guest", "+91 70099 46011", [new OrderItemRequest(menuItem.Id, 1)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);

        var found = await service.LookupOrderAsync(created.OrderNumber.ToLowerInvariant(), "7009946011", CancellationToken.None);
        Assert.Equal(created.Id, found.Id);
        Assert.False(string.IsNullOrWhiteSpace(found.GuestAccessToken));

        var guest = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "Guest"),
            new Claim("orderId", created.Id.ToString())
        ], "test"));
        Assert.Equal(created.Id, (await service.GetOrderAsync(created.Id, guest, CancellationToken.None)).Id);

        var wrongPhone = await Assert.ThrowsAsync<AppException>(() =>
            service.LookupOrderAsync(created.OrderNumber, "9999999999", CancellationToken.None));
        Assert.Equal(404, wrongPhone.StatusCode);
    }

    [Fact]
    public async Task Manager_queue_returns_latest_order_first_and_allows_super_admin()
    {
        await using var db = CreateDatabase();
        var cafe = new Cafe { Name = "Queue Cafe", Slug = "queue-cafe", Currency = "INR", TimeZone = "Asia/Kolkata" };
        var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Menu" };
        var item = new MenuItem { CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category, Name = "Coffee", Price = 100m };
        db.AddRange(cafe, category, item);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var older = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(null, "First", null, [new OrderItemRequest(item.Id, 1)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);
        var newer = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(null, "Second", null, [new OrderItemRequest(item.Id, 1)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);
        var dbOlder = await db.Orders.SingleAsync(x => x.Id == older.Id);
        var dbNewer = await db.Orders.SingleAsync(x => x.Id == newer.Id);
        dbOlder.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        dbNewer.CreatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var manager = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Manager"), new Claim("cafeId", cafe.Id.ToString())], "test"));
        var managerOrders = await service.GetManagerQueueAsync(manager, null, null, CancellationToken.None);
        Assert.Equal(newer.Id, managerOrders[0].Id);
        Assert.Equal(older.Id, managerOrders[1].Id);

        var superAdmin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "SuperAdmin")], "test"));
        var allOrders = await service.GetManagerQueueAsync(superAdmin, null, null, CancellationToken.None);
        Assert.Equal(newer.Id, allOrders[0].Id);
        Assert.Equal(2, allOrders.Count);

        var customer = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Customer")], "test"));
        await Assert.ThrowsAsync<AppException>(() => service.GetManagerQueueAsync(customer, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Counter_payment_confirmation_requires_staff_role_and_records_audit()
    {
        await using var db = CreateDatabase();
        var cafe = new Cafe { Name = "Counter Cafe", Slug = "counter-cafe", Currency = "INR", TimeZone = "Asia/Kolkata" };
        var category = new MenuCategory { CafeId = cafe.Id, Cafe = cafe, Name = "Menu" };
        var item = new MenuItem { CafeId = cafe.Id, Cafe = cafe, CategoryId = category.Id, Category = category, Name = "Cold Coffee", Price = 150m };
        db.AddRange(cafe, category, item);
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var created = await service.CreateOrderAsync(cafe.Slug,
            new CreateOrderRequest(null, "Walk-in", "7009946011", [new OrderItemRequest(item.Id, 1)], null),
            new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);

        var guest = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Guest"), new Claim("orderId", created.Id.ToString())], "test"));
        await Assert.ThrowsAsync<AppException>(() => service.ConfirmCounterPaymentAsync(created.Id,
            new ConfirmCounterPaymentRequest(PaymentMethod.Cash, null, null, null), guest, CancellationToken.None));

        var manager = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Manager"), new Claim("cafeId", cafe.Id.ToString()), new Claim("sub", Guid.NewGuid().ToString())], "test"));
        var intent = await service.GetUpiIntentAsync(created.Id, manager, CancellationToken.None);
        Assert.Contains("pa=vscafe%40upi", intent.UpiUri);
        Assert.Contains("am=150.00", intent.UpiUri);

        await Assert.ThrowsAsync<AppException>(() => service.ConfirmCounterPaymentAsync(created.Id,
            new ConfirmCounterPaymentRequest(PaymentMethod.Upi, null, null, null), manager, CancellationToken.None));

        var paid = await service.ConfirmCounterPaymentAsync(created.Id,
            new ConfirmCounterPaymentRequest(PaymentMethod.Upi, null, "UTR123456789", "Counter UPI"), manager, CancellationToken.None);
        Assert.Equal(OrderStatus.Placed, paid.Status);
        var record = Assert.Single(db.Payments);
        Assert.Equal(PaymentProvider.Upi, record.Provider);
        Assert.Equal(PaymentStatus.Paid, record.Status);
        Assert.Equal("UTR123456789", record.TransactionReference);
        Assert.NotNull(record.CollectedByUserId);
        Assert.NotNull(record.CollectedAt);

        await Assert.ThrowsAsync<AppException>(() => service.ConfirmCounterPaymentAsync(created.Id,
            new ConfirmCounterPaymentRequest(PaymentMethod.Cash, null, null, null), manager, CancellationToken.None));
    }

    [Fact]
    public async Task Public_catalog_has_no_fallback_when_cafe_is_missing()
    {
        await using var db = CreateDatabase();
        var exception = await Assert.ThrowsAsync<AppException>(() =>
            CreateService(db).GetMenuAsync("not-in-sql", CancellationToken.None));
        Assert.Equal(404, exception.StatusCode);
    }

    private static CafeDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CafeDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CafeDbContext(options);
    }

    private static CafeService CreateService(CafeDbContext db) =>
        new(db, new TestTokenService(), new PasswordService(), new TestOrderNotifier(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payments:UpiVpa"] = "vscafe@upi",
                ["Payments:UpiPayeeName"] = "VS Cafe"
            }).Build());

    private sealed class TestTokenService : ITokenService
    {
        public (string Token, DateTimeOffset ExpiresAt) CreateUserToken(CafeUser user) => ("test-user-token", DateTimeOffset.UtcNow.AddMinutes(5));
        public (string Token, DateTimeOffset ExpiresAt) CreateGuestToken(Guid cafeId, Guid orderId) => ($"guest-{orderId}", DateTimeOffset.UtcNow.AddDays(7));
    }

    private sealed class TestOrderNotifier : IOrderNotifier
    {
        public Task OrderUpdatedAsync(OrderStatusChangedDto update, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

public sealed class PasswordServiceTests
{
    [Fact]
    public void Password_hash_verifies_only_the_original_secret()
    {
        var service = new PasswordService();
        var hash = service.Hash("long-test-password");

        Assert.True(service.Verify("long-test-password", hash));
        Assert.False(service.Verify("different-password", hash));
        Assert.NotEqual(hash, service.Hash("long-test-password"));
    }

    public sealed class PaymentGatewayTests
    {
        [Fact]
        public void Webhook_verification_requires_a_matching_raw_payload_signature()
        {
            const string payload = "{\"event\":\"payment.captured\"}";
            const string secret = "test-webhook-secret";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Razorpay:WebhookSecret"] = secret
            }).Build();
            var gateway = new PaymentGateway(new HttpClient(), configuration);

            Assert.True(gateway.VerifyWebhook(PaymentProvider.Razorpay, payload, signature));
            Assert.False(gateway.VerifyWebhook(PaymentProvider.Razorpay, payload + " ", signature));
        }

        [Fact]
        public void Stripe_webhook_verification_checks_timestamp_and_v1_signature()
        {
            const string payload = "{\"type\":\"checkout.session.completed\"}";
            const string secret = "stripe-test-webhook-secret";
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{payload}"))).ToLowerInvariant();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Stripe:WebhookSecret"] = secret
            }).Build();
            var gateway = new PaymentGateway(new HttpClient(), configuration);

            Assert.True(gateway.VerifyWebhook(PaymentProvider.Stripe, payload, $"t={timestamp},v1={signature}"));
            Assert.False(gateway.VerifyWebhook(PaymentProvider.Stripe, payload, $"t=1,v1={signature}"));
        }
    }
}
