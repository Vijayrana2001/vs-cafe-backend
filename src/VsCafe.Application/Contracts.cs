using VsCafe.Domain;

namespace VsCafe.Application;

public sealed record CafeSummary(Guid CafeId, string Slug, string Name, string Currency, string TimeZone, bool IsActive);
public sealed record CafeDetails(Guid Id, Guid CafeId, string Slug, string Name, string Currency, string TimeZone,
    string? Description, string? LogoUrl, string? CoverImageUrl, string? PromotionalText, bool IsActive);
public sealed record MenuItemDto(Guid Id, string Name, string? Description, decimal Price, string? ImageUrl, bool IsAvailable);
public sealed record MenuCategoryDto(Guid Id, string Name, IReadOnlyList<MenuItemDto> Items);
public sealed record MenuDto(IReadOnlyList<MenuCategoryDto> Categories);
public sealed record TableContext(Guid CafeId, string CafeSlug, string TableCode, int TableNumber);
public sealed record PublicTableDto(string Code, int Number);
public sealed record CafeTableDto(Guid Id, Guid CafeId, string Code, int Number, bool IsActive);
public sealed record OrderItemRequest(Guid MenuItemId, int Quantity);
public sealed record CreateOrderRequest(string? TableCode, string CustomerName, string? CustomerPhone,
    IReadOnlyList<OrderItemRequest> Items, string? Notes);
public sealed record OrderLookupRequest(string OrderNumber, string Phone);
public sealed record OrderLineDto(Guid MenuItemId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);
public sealed record OrderDto(Guid Id, string OrderNumber, Guid CafeId, int TableNumber, OrderStatus Status,
    decimal Subtotal, decimal Total, DateTimeOffset? EstimatedReadyAt, DateTimeOffset CreatedAt,
    IReadOnlyList<OrderLineDto> Items, string CustomerName, string? CustomerPhone, string? Notes,
    string? GuestAccessToken = null, DateTimeOffset? GuestTokenExpiresAt = null);
public sealed record LoginRequest(string Email, string Password);
public sealed record CreateCustomerRequest(string Email, string DisplayName, string Password);
public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, string Role, Guid? CafeId, string DisplayName);
public sealed record CreateCafeRequest(string Name, string Currency, string TimeZone);
public sealed record UpdateCafeRequest(string Name, string Currency, string TimeZone, string? Description,
    string? LogoUrl, string? CoverImageUrl, string? PromotionalText, bool IsActive);
public sealed record CreateTableRequest(string Code, int Number);
public sealed record CreateCategoryRequest(string Name, int SortOrder);
public sealed record CreateMenuItemRequest(Guid CategoryId, string Name, string? Description, decimal Price, string? ImageUrl, bool IsAvailable);
public sealed record CreateHelpArticleRequest(string Question, string Answer, bool IsPublished, int SortOrder);
public sealed record CreateStaffRequest(Guid? CafeId, string Email, string DisplayName, string Password, UserRole Role);
public sealed record UpdateOrderStatusRequest(OrderStatus Status, DateTimeOffset? EstimatedReadyAt);
public sealed record CreatePaymentRequest(PaymentProvider Provider);
public sealed record PaymentSessionDto(PaymentProvider Provider, string? CheckoutUrl, string SessionId,
    string? PublicKey, long Amount, string Currency);
public sealed record ConfirmCounterPaymentRequest(PaymentMethod Method, decimal? Amount,
    string? TransactionReference, string? Note);
public sealed record UpiPaymentIntentDto(string Vpa, string PayeeName, string UpiUri,
    decimal Amount, string Currency, string OrderNumber);
public sealed record OrderStatusChangedDto(Guid OrderId, string OrderNumber, Guid CafeId, int TableNumber,
    OrderStatus Status, DateTimeOffset? EstimatedReadyAt, DateTimeOffset UpdatedAt);
public sealed record CafeHelpResponse(string CafeName, IReadOnlyList<HelpAnswer> Answers);
public sealed record HelpAnswer(string Question, string Answer);
public sealed record StaffAccountDto(Guid Id, string Email, string DisplayName, string? MobileNumber,
    UserRole Role, Guid? CafeId, bool IsActive);
public sealed record CreateStaffApplicationRequest(Guid CafeId, string Email, string DisplayName, string MobileNumber, string Password);
public sealed record UpdateStaffRequest(UserRole Role, Guid? CafeId, bool IsActive);
public sealed record AdminCategoryDto(Guid Id, string Name, int SortOrder);
public sealed record AdminMenuItemDto(Guid Id, Guid CategoryId, string Name, string? Description,
    decimal Price, string? ImageUrl, bool IsAvailable);
public sealed record HelpArticleDto(Guid Id, Guid CafeId, string Question, string Answer,
    bool IsPublished, int SortOrder);
