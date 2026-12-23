namespace VsCafe.Domain;

public enum UserRole { Customer, Manager, SuperAdmin }
public enum OrderStatus { PendingPayment, Placed, Preparing, Ready, Completed, Cancelled, PaymentFailed }
public enum PaymentProvider { Razorpay, Stripe, Cash, Upi }
public enum PaymentMethod { Cash, Upi }
public enum PaymentStatus { Pending, Paid, Failed }

public sealed class Cafe
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "INR";
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public string? Description { get; set; }
    public string? LogoUrl { get; set; }
    public string? CoverImageUrl { get; set; }
    public string? PromotionalText { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<CafeTable> Tables { get; set; } = new List<CafeTable>();
    public ICollection<MenuCategory> Categories { get; set; } = new List<MenuCategory>();
    public ICollection<MenuItem> MenuItems { get; set; } = new List<MenuItem>();
    public ICollection<CafeOrder> Orders { get; set; } = new List<CafeOrder>();
}

public sealed class CafeTable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CafeId { get; set; }
    public Cafe Cafe { get; set; } = null!;
    public string Code { get; set; } = "";
    public int Number { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class MenuCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CafeId { get; set; }
    public Cafe Cafe { get; set; } = null!;
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
}

public sealed class MenuItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CafeId { get; set; }
    public Cafe Cafe { get; set; } = null!;
    public Guid CategoryId { get; set; }
    public MenuCategory Category { get; set; } = null!;
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public string? ImageUrl { get; set; }
    public bool IsAvailable { get; set; } = true;
}

public sealed class CafeUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CafeId { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? MobileNumber { get; set; }
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CafeOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CafeId { get; set; }
    public Cafe Cafe { get; set; } = null!;
    public Guid? TableId { get; set; }
    public int TableNumber { get; set; }
    public Guid? CustomerUserId { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerPhone { get; set; }
    public string OrderNumber { get; set; } = "";
    public OrderStatus Status { get; set; } = OrderStatus.PendingPayment;
    public decimal Subtotal { get; set; }
    public decimal Total { get; set; }
    public DateTimeOffset? EstimatedReadyAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? Notes { get; set; }
    public ICollection<OrderLine> Items { get; set; } = new List<OrderLine>();
    public ICollection<PaymentRecord> Payments { get; set; } = new List<PaymentRecord>();
}

public sealed class OrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public CafeOrder Order { get; set; } = null!;
    public Guid MenuItemId { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class PaymentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public CafeOrder Order { get; set; } = null!;
    public PaymentProvider Provider { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public string ProviderSessionId { get; set; } = "";
    public string? CheckoutUrl { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string? TransactionReference { get; set; }
    public Guid? CollectedByUserId { get; set; }
    public DateTimeOffset? CollectedAt { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class HelpArticle
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CafeId { get; set; }
    public Cafe Cafe { get; set; } = null!;
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
    public bool IsPublished { get; set; } = true;
    public int SortOrder { get; set; }
}
