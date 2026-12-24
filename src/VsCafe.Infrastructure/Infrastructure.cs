using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using VsCafe.Application;
using VsCafe.Domain;

namespace VsCafe.Infrastructure;

public sealed class CafeDbContext(DbContextOptions<CafeDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<Cafe> Cafes => Set<Cafe>();
    public DbSet<CafeTable> Tables => Set<CafeTable>();
    public DbSet<MenuCategory> Categories => Set<MenuCategory>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<CafeUser> Users => Set<CafeUser>();
    public DbSet<CafeOrder> Orders => Set<CafeOrder>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<PaymentRecord> Payments => Set<PaymentRecord>();
    public DbSet<HelpArticle> HelpArticles => Set<HelpArticle>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Cafe>().HasIndex(x => x.Slug).IsUnique();
        model.Entity<Cafe>().Property(x => x.Name).HasMaxLength(160).IsRequired();
        model.Entity<Cafe>().Property(x => x.Currency).HasMaxLength(3).IsRequired();
        model.Entity<Cafe>().Property(x => x.Slug).HasMaxLength(180).IsRequired();
        model.Entity<CafeTable>().Property(x => x.Code).HasMaxLength(80).IsRequired();
        model.Entity<CafeTable>().HasIndex(x => new { x.CafeId, x.Code }).IsUnique();
        model.Entity<CafeTable>().HasIndex(x => new { x.CafeId, x.Number }).IsUnique();
        model.Entity<MenuCategory>().HasIndex(x => new { x.CafeId, x.SortOrder });
        model.Entity<MenuItem>().Property(x => x.Price).HasPrecision(18, 2);
        model.Entity<MenuItem>().HasIndex(x => new { x.CafeId, x.CategoryId });
        model.Entity<CafeUser>().HasIndex(x => x.Email).IsUnique();
        model.Entity<CafeUser>().Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
        model.Entity<CafeUser>().Property(x => x.MobileNumber).HasMaxLength(32);
        model.Entity<CafeOrder>().HasIndex(x => new { x.CafeId, x.CreatedAt });
        model.Entity<CafeOrder>().HasIndex(x => new { x.CafeId, x.OrderNumber }).IsUnique();
        model.Entity<CafeOrder>().Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        model.Entity<CafeOrder>().Property(x => x.Subtotal).HasPrecision(18, 2);
        model.Entity<CafeOrder>().Property(x => x.Total).HasPrecision(18, 2);
        model.Entity<OrderLine>().Property(x => x.UnitPrice).HasPrecision(18, 2);
        model.Entity<OrderLine>().Property(x => x.LineTotal).HasPrecision(18, 2);
        model.Entity<PaymentRecord>().Property(x => x.Provider).HasConversion<string>().HasMaxLength(32);
        model.Entity<PaymentRecord>().Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        model.Entity<PaymentRecord>().Property(x => x.Amount).HasPrecision(18, 2);
        model.Entity<HelpArticle>().HasIndex(x => new { x.CafeId, x.IsPublished, x.SortOrder });
        model.Entity<Cafe>().HasMany(x => x.Tables).WithOne(x => x.Cafe).HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Cafe>().HasMany(x => x.Categories).WithOne(x => x.Cafe).HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Cafe>().HasMany(x => x.MenuItems).WithOne(x => x.Cafe).HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Cafe>().HasMany<HelpArticle>().WithOne(x => x.Cafe).HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Cafe>().HasMany(x => x.Orders).WithOne(x => x.Cafe).HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Cafe>().HasMany<CafeUser>().WithOne().HasForeignKey(x => x.CafeId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<MenuCategory>().HasMany<MenuItem>().WithOne(x => x.Category).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CafeOrder>().HasMany(x => x.Items).WithOne(x => x.Order).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<CafeOrder>().HasMany(x => x.Payments).WithOne(x => x.Order).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<CafeOrder>().HasOne<CafeTable>().WithMany().HasForeignKey(x => x.TableId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<OrderLine>().HasOne<MenuItem>().WithMany().HasForeignKey(x => x.MenuItemId).OnDelete(DeleteBehavior.Restrict);
    }

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        await action(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public sealed class CafeDbContextFactory : IDesignTimeDbContextFactory<CafeDbContext>
{
    public CafeDbContext CreateDbContext(string[] args)
    {
        var apiSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "src", "VsCafe.Api");
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.Exists(apiSettingsPath) ? apiSettingsPath : Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var connectionString = configuration.GetConnectionString("CafeDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings:CafeDatabase is required for EF migrations.");
        var options = new DbContextOptionsBuilder<CafeDbContext>().UseSqlServer(connectionString).Options;
        return new CafeDbContext(options);
    }
}

public sealed class TokenService(IConfiguration configuration) : ITokenService
{
    private readonly string _issuer = configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt:Issuer is required.");
    private readonly string _audience = configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Jwt:Audience is required.");
    private readonly string _key = configuration["Jwt:SigningKey"] ?? throw new InvalidOperationException("Jwt:SigningKey is required.");
    private readonly int _userMinutes = int.TryParse(configuration["Jwt:UserTokenMinutes"], out var minutes) ? minutes : 60;
    private readonly int _guestDays = int.TryParse(configuration["Jwt:GuestTokenDays"], out var days) ? days : 7;

    public (string Token, DateTimeOffset ExpiresAt) CreateUserToken(CafeUser user) =>
        Build(user.Id.ToString(), user.Role.ToString(), user.CafeId, null, TimeSpan.FromMinutes(_userMinutes));

    public (string Token, DateTimeOffset ExpiresAt) CreateGuestToken(Guid cafeId, Guid orderId) =>
        Build($"guest:{orderId}", "Guest", cafeId, orderId, TimeSpan.FromDays(_guestDays));

    private (string Token, DateTimeOffset ExpiresAt) Build(string subject, string role, Guid? cafeId, Guid? orderId, TimeSpan lifetime)
    {
        var expires = DateTimeOffset.UtcNow.Add(lifetime);
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, subject), new(ClaimTypes.Role, role) };
        if (cafeId.HasValue) claims.Add(new Claim("cafeId", cafeId.Value.ToString()));
        if (orderId.HasValue) claims.Add(new Claim("orderId", orderId.Value.ToString()));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(_issuer, _audience, claims, DateTime.UtcNow, expires.UtcDateTime, credentials);
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public sealed class PasswordService : IPasswordService
{
    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var derived = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt.Concat(derived).ToArray());
    }
    public bool Verify(string password, string hash)
    {
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(hash), Convert.FromBase64String(HashWithSalt(password, Convert.FromBase64String(hash)))); }
        catch (FormatException) { return false; }
    }
    private static string HashWithSalt(string password, byte[] stored)
    {
        // Legacy hashes are encoded as salt || derived key.
        if (stored.Length != 48) return "";
        var derived = Rfc2898DeriveBytes.Pbkdf2(password, stored[..16], 210_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(stored[..16].Concat(derived).ToArray());
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<CafeDbContext>(options => options.UseSqlServer(
            configuration.GetConnectionString("CafeDatabase") ?? throw new InvalidOperationException("ConnectionStrings:CafeDatabase is required.")));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<CafeDbContext>());
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddHttpClient<PaymentGateway>();
        services.AddScoped<IPaymentGateway>(provider => provider.GetRequiredService<PaymentGateway>());
        return services;
    }
}

public sealed class PaymentGateway(HttpClient http, IConfiguration configuration) : IPaymentGateway
{
    private string DefaultCurrency => configuration["Payments:DefaultCurrency"] ?? "INR";

    public async Task<PaymentSessionDto> CreateSessionAsync(CafeOrder order, PaymentProvider provider, CancellationToken cancellationToken)
    {
        var currency = order.Payments.FirstOrDefault()?.Currency ?? DefaultCurrency;
        if (provider == PaymentProvider.Razorpay)
        {
            var key = Required("Razorpay:KeyId");
            var secret = Required("Razorpay:KeySecret");
            var url = configuration["Razorpay:ApiBaseUrl"] ?? "https://api.razorpay.com/v1/orders";
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{key}:{secret}")));
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["amount"] = ToMinorUnits(order.Total, currency).ToString(),
                ["currency"] = currency,
                ["receipt"] = order.OrderNumber,
                ["notes[orderId]"] = order.Id.ToString()
            });
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new AppException(502, "Razorpay did not accept the checkout request.");
            using var json = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var id = json.RootElement.GetProperty("id").GetString()!;
            var razorpayCurrency = json.RootElement.GetProperty("currency").GetString()!;
            return new PaymentSessionDto(provider, null, id, key, ToMinorUnits(order.Total, razorpayCurrency), razorpayCurrency);
        }

        var stripeSecret = Required("Stripe:SecretKey");
        var stripeUrl = configuration["Stripe:ApiBaseUrl"] ?? "https://api.stripe.com/v1/checkout/sessions";
        using var stripeRequest = new HttpRequestMessage(HttpMethod.Post, stripeUrl);
        stripeRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", stripeSecret);
        stripeRequest.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["mode"] = "payment",
            ["success_url"] = configuration["Stripe:SuccessUrl"] ?? Required("Payments:SuccessUrl"),
            ["cancel_url"] = configuration["Stripe:CancelUrl"] ?? Required("Payments:CancelUrl"),
            ["client_reference_id"] = order.Id.ToString(),
            ["metadata[orderId]"] = order.Id.ToString(),
            ["line_items[0][price_data][currency]"] = currency.ToLowerInvariant(),
            ["line_items[0][price_data][unit_amount]"] = ToMinorUnits(order.Total, currency).ToString(),
            ["line_items[0][price_data][product_data][name]"] = $"Cafe order {order.OrderNumber}",
            ["line_items[0][quantity]"] = "1"
        });
        using var stripeResponse = await http.SendAsync(stripeRequest, cancellationToken);
        if (!stripeResponse.IsSuccessStatusCode) throw new AppException(502, "Stripe did not accept the checkout request.");
        using var stripeJson = await System.Text.Json.JsonDocument.ParseAsync(await stripeResponse.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return new PaymentSessionDto(provider, stripeJson.RootElement.GetProperty("url").GetString(),
            stripeJson.RootElement.GetProperty("id").GetString()!, null, ToMinorUnits(order.Total, currency), currency);
    }

    public bool VerifyWebhook(PaymentProvider provider, string payload, string signature)
    {
        var configKey = provider == PaymentProvider.Razorpay ? "Razorpay:WebhookSecret" : "Stripe:WebhookSecret";
        var secret = configuration[configKey];
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signature)) return false;
        IEnumerable<string> signatures = [signature];
        if (provider == PaymentProvider.Stripe)
        {
            var fields = signature.Split(',');
            var timestamp = fields.FirstOrDefault(x => x.StartsWith("t=", StringComparison.Ordinal))?.Substring(2);
            signatures = fields.Where(x => x.StartsWith("v1=", StringComparison.Ordinal)).Select(x => x.Substring(3));
            if (!long.TryParse(timestamp, out var seconds)) return false;
            var tolerance = int.TryParse(configuration["Payments:WebhookSignatureToleranceSeconds"], out var configured) && configured > 0
                ? configured : 300;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (seconds < now - tolerance || seconds > now + tolerance) return false;
            payload = $"{timestamp}.{payload}";
        }
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        foreach (var signatureValue in signatures)
        {
            try
            {
                if (CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(signatureValue))) return true;
            }
            catch (FormatException) { }
        }
        return false;
    }

    private string Required(string key) => configuration[key] is { Length: > 0 } value
        ? value : throw new AppException(503, $"{key} is required to create this payment session.");
    private static long ToMinorUnits(decimal amount, string currency)
    {
        var normalizedCurrency = currency.ToUpperInvariant();
        var decimals = normalizedCurrency switch
        {
            "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or "KRW" or "PYG" or "RWF" or "UGX" or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 0,
            "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 3,
            _ => 2
        };
        return (long)Math.Round(amount * (decimal)Math.Pow(10, decimals), MidpointRounding.AwayFromZero);
    }
}
