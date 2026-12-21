using Microsoft.EntityFrameworkCore;
using VsCafe.Domain;

namespace VsCafe.Application;

public interface IAppDbContext
{
    DbSet<Cafe> Cafes { get; }
    DbSet<CafeTable> Tables { get; }
    DbSet<MenuCategory> Categories { get; }
    DbSet<MenuItem> MenuItems { get; }
    DbSet<CafeUser> Users { get; }
    DbSet<CafeOrder> Orders { get; }
    DbSet<OrderLine> OrderLines { get; }
    DbSet<PaymentRecord> Payments { get; }
    DbSet<HelpArticle> HelpArticles { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken);
}

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAt) CreateUserToken(CafeUser user);
    (string Token, DateTimeOffset ExpiresAt) CreateGuestToken(Guid cafeId, Guid orderId);
}

public interface IPasswordService
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface IPaymentGateway
{
    Task<PaymentSessionDto> CreateSessionAsync(CafeOrder order, PaymentProvider provider, CancellationToken cancellationToken);
    bool VerifyWebhook(PaymentProvider provider, string payload, string signature);
}

public interface IOrderNotifier
{
    Task OrderUpdatedAsync(OrderStatusChangedDto update, CancellationToken cancellationToken);
}
