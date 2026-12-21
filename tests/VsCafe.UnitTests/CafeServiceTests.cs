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
        new(db, new TestTokenService(), new PasswordService(), new TestOrderNotifier());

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
