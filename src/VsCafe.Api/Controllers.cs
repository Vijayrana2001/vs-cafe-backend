using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VsCafe.Application;
using VsCafe.Domain;

namespace VsCafe.Api;

[ApiController]
[Route("api/v1/public/cafes/{cafeSlug}")]
public sealed class PublicCafeController(CafeService cafes) : ControllerBase
{
    [HttpGet]
    public Task<CafeDetails> GetCafe(string cafeSlug, CancellationToken ct) => cafes.GetCafeAsync(cafeSlug, ct);

    [HttpGet("menu")]
    public Task<MenuDto> GetMenu(string cafeSlug, CancellationToken ct) => cafes.GetMenuAsync(cafeSlug, ct);

    [HttpGet("tables")]
    public Task<IReadOnlyList<PublicTableDto>> GetTables(string cafeSlug, CancellationToken ct) => cafes.GetActiveTablesAsync(cafeSlug, ct);

    [HttpGet("tables/{tableCode}")]
    public Task<TableContext> GetTable(string cafeSlug, string tableCode, CancellationToken ct) => cafes.GetTableAsync(cafeSlug, tableCode, ct);

    [HttpGet("help")]
    public Task<CafeHelpResponse> GetHelp(string cafeSlug, CancellationToken ct) => cafes.GetHelpAsync(cafeSlug, ct);
}

[ApiController]
[Route("api/v1/public/cafes")]
public sealed class PublicCafeCatalogController(CafeService cafes) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<CafeSummary>> GetCafes(CancellationToken ct) => cafes.GetPublicCafesAsync(ct);
}

[ApiController]
[Route("api/v1/manager/orders/{orderId:guid}/payments")]
[Authorize(Roles = "Manager,SuperAdmin")]
public sealed class CounterPaymentController(CafeService cafes) : ControllerBase
{
    [HttpGet("upi-intent")]
    public Task<UpiPaymentIntentDto> GetUpiIntent(Guid orderId, CancellationToken ct) =>
        cafes.GetUpiIntentAsync(orderId, User, ct);

    [HttpPost("confirm")]
    public Task<OrderDto> Confirm(Guid orderId, [FromBody] ConfirmCounterPaymentRequest request, CancellationToken ct) =>
        cafes.ConfirmCounterPaymentAsync(orderId, request, User, ct);
}

[ApiController]
[Route("api/v1/public/orders")]
public sealed class PublicOrderLookupController(CafeService cafes) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("lookup")]
    public Task<OrderDto> Lookup([FromBody] OrderLookupRequest request, CancellationToken ct) =>
        cafes.LookupOrderAsync(request.OrderNumber, request.Phone, ct);
}

[ApiController]
[Route("api/v1/cafes/{cafeSlug}/orders")]
public sealed class OrdersController(CafeService cafes, IPaymentGateway payments) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    public async Task<ActionResult<OrderDto>> Create(string cafeSlug, CreateOrderRequest request, CancellationToken ct)
    {
        var order = await cafes.CreateOrderAsync(cafeSlug, request, User, ct);
        return Created($"/api/v1/orders/{order.Id}", order);
    }

    [AllowAnonymous]
    [HttpGet("/api/v1/orders/{orderId:guid}")]
    public Task<OrderDto> Get(Guid orderId, CancellationToken ct) => cafes.GetOrderAsync(orderId, User, ct);

    [Authorize(Roles = "Customer")]
    [HttpGet("/api/v1/me/orders")]
    public Task<IReadOnlyList<OrderDto>> GetMine(CancellationToken ct) => cafes.GetMyOrdersAsync(User, ct);

    [AllowAnonymous]
    [HttpPost("/api/v1/orders/{orderId:guid}/payments")]
    public Task<PaymentSessionDto> CreatePayment(Guid orderId, CreatePaymentRequest request, CancellationToken ct) =>
        cafes.CreatePaymentAsync(orderId, request, User, payments, ct);
}

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthenticationController(CafeService cafes) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    public Task<LoginResponse> Register(CreateCustomerRequest request, CancellationToken ct) => cafes.RegisterCustomerAsync(request, ct);

    [AllowAnonymous]
    [HttpPost("login")]
    public Task<LoginResponse> Login(LoginRequest request, CancellationToken ct) => cafes.LoginAsync(request, ct);

    [AllowAnonymous]
    [HttpPost("staff-applications")]
    public Task<StaffAccountDto> SubmitStaffApplication(CreateStaffApplicationRequest request, CancellationToken ct) =>
        cafes.SubmitStaffApplicationAsync(request, ct);
}

[ApiController]
[Authorize]
[Route("api/v1/manager")]
public sealed class ManagerController(CafeService cafes) : ControllerBase
{
    [Authorize(Roles = "Manager")]
    [HttpGet("tables")]
    public Task<IReadOnlyList<CafeTableDto>> GetTables(CancellationToken ct) =>
        cafes.GetManagerTablesAsync(User, ct);

    [Authorize(Roles = "Manager,SuperAdmin")]
    [HttpGet("orders")]
    public Task<IReadOnlyList<OrderDto>> GetOrders([FromQuery] OrderStatus? status, [FromQuery] DateOnly? date, CancellationToken ct) =>
        cafes.GetManagerQueueAsync(User, status, date, ct);

    [Authorize(Roles = "Manager,SuperAdmin")]
    [HttpPatch("orders/{orderId:guid}/status")]
    public Task<OrderDto> UpdateStatus(Guid orderId, UpdateOrderStatusRequest request, CancellationToken ct) =>
        cafes.UpdateOrderStatusAsync(orderId, request, User, ct);

    [Authorize(Roles = "Manager")]
    [HttpPost("tables")]
    public Task<CafeTableDto> AddTable(CreateTableRequest request, CancellationToken ct) =>
        cafes.AddManagerTableAsync(GetCafeId(), request, ct);

    [Authorize(Roles = "Manager")]
    [HttpPost("categories")]
    public Task<AdminCategoryDto> AddCategory(CreateCategoryRequest request, CancellationToken ct) =>
        cafes.AddCategoryAsync(GetCafeId(), request, ct);

    [Authorize(Roles = "Manager")]
    [HttpPost("menu-items")]
    public Task<AdminMenuItemDto> AddMenuItem(CreateMenuItemRequest request, CancellationToken ct) =>
        cafes.AddMenuItemAsync(GetCafeId(), request, ct);

    [Authorize(Roles = "Manager")]
    [HttpPost("help")]
    public Task<HelpArticleDto> AddHelpArticle(CreateHelpArticleRequest request, CancellationToken ct) =>
        cafes.AddHelpArticleAsync(GetCafeId(), request, ct);

    private Guid GetCafeId() => Guid.TryParse(User.FindFirstValue("cafeId"), out var id) ? id : throw AppException.Forbidden();
}

[ApiController]
[Authorize(Roles = "SuperAdmin")]
[Route("api/v1/admin")]
public sealed class AdministrationController(CafeService cafes) : ControllerBase
{
    [HttpGet("cafes")]
    public Task<IReadOnlyList<CafeSummary>> GetCafes(CancellationToken ct) => cafes.GetCafesAsync(ct);

    [HttpPost("cafes")]
    public async Task<ActionResult<CafeSummary>> CreateCafe(CreateCafeRequest request, CancellationToken ct)
    {
        var cafe = await cafes.CreateCafeAsync(request, ct);
        return CreatedAtAction(nameof(GetSettings), new { cafeId = cafe.CafeId }, cafe);
    }

    [HttpGet("cafes/{cafeId:guid}/settings")]
    public Task<CafeDetails> GetSettings(Guid cafeId, CancellationToken ct) => cafes.GetCafeSettingsAsync(cafeId, ct);

    [HttpPut("cafes/{cafeId:guid}/settings")]
    public Task<CafeDetails> UpdateSettings(Guid cafeId, UpdateCafeRequest request, CancellationToken ct) =>
        cafes.UpdateCafeAsync(cafeId, request, ct);

    [HttpPost("cafes/{cafeId:guid}/tables")]
    public Task<CafeTableDto> AddTable(Guid cafeId, CreateTableRequest request, CancellationToken ct) =>
        cafes.AddTableAsync(cafeId, request, ct);

    [HttpGet("cafes/{cafeId:guid}/tables")]
    public Task<IReadOnlyList<CafeTableDto>> GetTables(Guid cafeId, CancellationToken ct) =>
        cafes.GetCafeTablesAsync(cafeId, ct);

    [HttpPost("cafes/{cafeId:guid}/categories")]
    public Task<AdminCategoryDto> AddCategory(Guid cafeId, CreateCategoryRequest request, CancellationToken ct) =>
        cafes.AddCategoryAsync(cafeId, request, ct);

    [HttpGet("cafes/{cafeId:guid}/categories")]
    public Task<IReadOnlyList<AdminCategoryDto>> GetCategories(Guid cafeId, CancellationToken ct) =>
        cafes.GetCafeCategoriesAsync(cafeId, ct);

    [HttpPost("cafes/{cafeId:guid}/menu-items")]
    public Task<AdminMenuItemDto> AddMenuItem(Guid cafeId, CreateMenuItemRequest request, CancellationToken ct) =>
        cafes.AddMenuItemAsync(cafeId, request, ct);

    [HttpGet("cafes/{cafeId:guid}/menu-items")]
    public Task<IReadOnlyList<AdminMenuItemDto>> GetMenuItems(Guid cafeId, CancellationToken ct) =>
        cafes.GetCafeMenuItemsAsync(cafeId, ct);

    [HttpPost("cafes/{cafeId:guid}/help")]
    public Task<HelpArticleDto> AddHelpArticle(Guid cafeId, CreateHelpArticleRequest request, CancellationToken ct) =>
        cafes.AddHelpArticleAsync(cafeId, request, ct);

    [HttpPost("staff")]
    public async Task<ActionResult<object>> CreateStaff(CreateStaffRequest request, CancellationToken ct)
    {
        var user = await cafes.CreateStaffAsync(request.CafeId, request.Email, request.DisplayName, request.Password, request.Role, ct);
        return Created(string.Empty, new { user.Id, user.Email, user.DisplayName, Role = user.Role.ToString(), user.CafeId });
    }

    [HttpGet("staff")]
    public Task<IReadOnlyList<StaffAccountDto>> GetStaff(CancellationToken ct) => cafes.GetStaffAsync(ct);

    [HttpGet("staff/pending")]
    public Task<IReadOnlyList<StaffAccountDto>> GetPendingStaff(CancellationToken ct) => cafes.GetPendingStaffAsync(ct);

    [HttpPatch("staff/{userId:guid}")]
    public Task<StaffAccountDto> UpdateStaff(Guid userId, UpdateStaffRequest request, CancellationToken ct) =>
        cafes.UpdateStaffAsync(userId, request, ct);
}

[ApiController]
[Route("api/v1/webhooks")]
public sealed class PaymentWebhookController(CafeService cafes, IPaymentGateway gateway) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("razorpay")]
    public Task<IActionResult> Razorpay(CancellationToken ct) => Receive(PaymentProvider.Razorpay, "X-Razorpay-Signature", ct);

    [AllowAnonymous]
    [HttpPost("stripe")]
    public Task<IActionResult> Stripe(CancellationToken ct) => Receive(PaymentProvider.Stripe, "Stripe-Signature", ct);

    private async Task<IActionResult> Receive(PaymentProvider provider, string header, CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        var signature = Request.Headers[header].FirstOrDefault() ?? "";
        if (!gateway.VerifyWebhook(provider, body, signature)) return Unauthorized();
        await cafes.ProcessWebhookAsync(provider, body, ct);
        return Ok();
    }
}
