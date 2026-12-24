using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using VsCafe.Domain;

namespace VsCafe.Application;

public sealed class AppException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public static AppException NotFound(string message) => new(404, message);
    public static AppException BadRequest(string message) => new(400, message);
    public static AppException Forbidden(string message = "You are not allowed to access this resource.") => new(403, message);
    public static AppException Conflict(string message) => new(409, message);
    public static AppException Unauthorized(string message = "Invalid credentials.") => new(401, message);
}

public sealed class CafeService(IAppDbContext db, ITokenService tokens, IPasswordService passwords, IOrderNotifier notifier, IConfiguration configuration)
{
    public async Task<CafeDetails> GetCafeAsync(string slug, CancellationToken ct)
    {
        var cafe = await db.Cafes.AsNoTracking().SingleOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        return Details(cafe);
    }

    public async Task<MenuDto> GetMenuAsync(string slug, CancellationToken ct)
    {
        var cafe = await db.Cafes.AsNoTracking().SingleOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        var categories = await db.Categories.AsNoTracking().Where(x => x.CafeId == cafe.Id)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new MenuCategoryDto(x.Id, x.Name, db.MenuItems.AsNoTracking()
                .Where(m => m.CategoryId == x.Id && m.CafeId == cafe.Id)
                .OrderBy(m => m.Name).Select(m => new MenuItemDto(m.Id, m.Name, m.Description, m.Price, m.ImageUrl, m.IsAvailable)).ToList()))
            .ToListAsync(ct);
        return new MenuDto(categories);
    }

    public async Task<TableContext> GetTableAsync(string slug, string tableCode, CancellationToken ct)
    {
        var table = await db.Tables.AsNoTracking().Include(x => x.Cafe)
            .SingleOrDefaultAsync(x => x.Code == tableCode && x.IsActive && x.Cafe.Slug == slug && x.Cafe.IsActive, ct)
            ?? throw AppException.NotFound("Cafe table not found.");
        return new TableContext(table.CafeId, slug, table.Code, table.Number);
    }

    public async Task<IReadOnlyList<PublicTableDto>> GetActiveTablesAsync(string slug, CancellationToken ct)
    {
        var cafe = await db.Cafes.AsNoTracking().SingleOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        return await db.Tables.AsNoTracking()
            .Where(x => x.CafeId == cafe.Id && x.IsActive)
            .OrderBy(x => x.Number).ThenBy(x => x.Code)
            .Select(x => new PublicTableDto(x.Code, x.Number))
            .ToListAsync(ct);
    }

    public async Task<CafeHelpResponse> GetHelpAsync(string slug, CancellationToken ct)
    {
        var cafe = await db.Cafes.AsNoTracking().SingleOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        var answers = await db.HelpArticles.AsNoTracking().Where(x => x.CafeId == cafe.Id && x.IsPublished)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Question)
            .Select(x => new HelpAnswer(x.Question, x.Answer)).ToListAsync(ct);
        return new CafeHelpResponse(cafe.Name, answers);
    }

    public async Task<HelpArticleDto> AddHelpArticleAsync(Guid cafeId, CreateHelpArticleRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Question) || string.IsNullOrWhiteSpace(request.Answer))
            throw AppException.BadRequest("Question and answer are required.");
        if (!await db.Cafes.AnyAsync(x => x.Id == cafeId, ct)) throw AppException.NotFound("Cafe not found.");
        var article = new HelpArticle { CafeId = cafeId, Question = request.Question.Trim(), Answer = request.Answer.Trim(), IsPublished = request.IsPublished, SortOrder = request.SortOrder };
        db.HelpArticles.Add(article);
        await db.SaveChangesAsync(ct);
        return new HelpArticleDto(article.Id, article.CafeId, article.Question, article.Answer, article.IsPublished, article.SortOrder);
    }

    public async Task<OrderDto> CreateOrderAsync(string slug, CreateOrderRequest request, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName) || request.CustomerName.Length > 120)
            throw AppException.BadRequest("Customer name is required and must be at most 120 characters.");
        if (request.Items is null || request.Items.Count == 0 || request.Items.Count > 50 || request.Items.Any(x => x.Quantity is < 1 or > 99))
            throw AppException.BadRequest("An order must contain 1-50 items, each with a quantity from 1 to 99.");
        var cafe = await db.Cafes.SingleOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        CafeTable? table = null;
        var tableCode = request.TableCode?.Trim();
        if (!string.IsNullOrEmpty(tableCode))
        {
            table = await db.Tables.SingleOrDefaultAsync(x => x.CafeId == cafe.Id && x.Code == tableCode && x.IsActive, ct)
                ?? throw AppException.BadRequest("The table code is invalid for this cafe.");
        }
        var itemIds = request.Items.Select(x => x.MenuItemId).Distinct().ToList();
        var menuItems = await db.MenuItems.AsNoTracking().Where(x => x.CafeId == cafe.Id && itemIds.Contains(x.Id) && x.IsAvailable).ToDictionaryAsync(x => x.Id, ct);
        if (menuItems.Count != itemIds.Count) throw AppException.BadRequest("One or more items are unavailable.");

        var lines = request.Items.Select(x =>
        {
            var item = menuItems[x.MenuItemId];
            return new OrderLine { MenuItemId = item.Id, Name = item.Name, Quantity = x.Quantity, UnitPrice = item.Price, LineTotal = item.Price * x.Quantity };
        }).ToList();
        var order = new CafeOrder
        {
            CafeId = cafe.Id, TableId = table?.Id, TableNumber = table?.Number ?? 0, CustomerName = request.CustomerName.Trim(),
            CustomerPhone = request.CustomerPhone?.Trim(), OrderNumber = CreateOrderNumber(), Notes = request.Notes?.Trim(),
            Subtotal = lines.Sum(x => x.LineTotal), Total = lines.Sum(x => x.LineTotal), Items = lines
        };
        var sub = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal.FindFirst("sub")?.Value;
        if (principal.IsInRole(nameof(UserRole.Customer)) && Guid.TryParse(sub, out var customerId))
            order.CustomerUserId = customerId;
        await db.ExecuteInTransactionAsync(async token =>
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync(token);
        }, ct);
        string? guestToken = null;
        DateTimeOffset? guestExpiresAt = null;
        if (order.CustomerUserId is null)
        {
            var guest = tokens.CreateGuestToken(cafe.Id, order.Id);
            guestToken = guest.Token;
            guestExpiresAt = guest.ExpiresAt;
        }
        return Map(order, guestToken, guestExpiresAt);
    }

    public async Task<OrderDto> GetOrderAsync(Guid id, ClaimsPrincipal principal, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("Order not found.");
        EnsureCanRead(order, principal);
        return Map(order);
    }

    public async Task<OrderDto> LookupOrderAsync(string orderNumber, string phone, CancellationToken ct)
    {
        var normalizedNumber = orderNumber?.Trim().ToUpperInvariant() ?? "";
        var normalizedPhone = NormalizePhone(phone);
        if (normalizedNumber.Length < 6 || normalizedPhone.Length < 6)
            throw AppException.BadRequest("Enter your order number and the phone number used at checkout.");

        var order = await db.Orders.AsNoTracking().Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.OrderNumber == normalizedNumber, ct)
            ?? throw AppException.NotFound("We could not find an order with those details.");
        if (!PhoneMatches(order.CustomerPhone, normalizedPhone))
            throw AppException.NotFound("We could not find an order with those details.");

        var guest = tokens.CreateGuestToken(order.CafeId, order.Id);
        return Map(order, guest.Token, guest.ExpiresAt);
    }

    private static string NormalizePhone(string? value) =>
        value is null ? "" : new string(value.Where(char.IsDigit).ToArray());

    private static bool PhoneMatches(string? stored, string supplied)
    {
        var expected = NormalizePhone(stored);
        var actual = NormalizePhone(supplied);
        if (expected.Length < 6 || actual.Length < 6) return false;
        if (expected == actual) return true;
        return expected.Length >= 10 && actual.Length >= 10 &&
            (expected.EndsWith(actual, StringComparison.Ordinal) || actual.EndsWith(expected, StringComparison.Ordinal));
    }

    public async Task<IReadOnlyList<OrderDto>> GetMyOrdersAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var userId = ReadGuidClaim(principal, ClaimTypes.NameIdentifier, "sub");
        if (userId is null) throw AppException.Unauthorized();
        var orders = await db.Orders.AsNoTracking().Include(x => x.Items)
            .Where(x => x.CustomerUserId == userId).OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
        return orders.Select(order => Map(order)).ToList();
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password)) throw AppException.Unauthorized();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Email == request.Email.Trim().ToLowerInvariant() && x.IsActive, ct);
        if (user is null || !passwords.Verify(request.Password, user.PasswordHash)) throw AppException.Unauthorized();
        var token = tokens.CreateUserToken(user);
        return new LoginResponse(token.Token, token.ExpiresAt, user.Role.ToString(), user.CafeId, user.DisplayName);
    }

    public async Task<LoginResponse> RegisterCustomerAsync(CreateCustomerRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            throw AppException.BadRequest("Email, display name, and password are required.");
        var email = request.Email.Trim().ToLowerInvariant();
        if (!System.Net.Mail.MailAddress.TryCreate(email, out _) ||
            string.IsNullOrWhiteSpace(request.DisplayName) || request.Password.Length < 12)
            throw AppException.BadRequest("Enter a valid email and display name; passwords must be at least 12 characters.");
        if (await db.Users.AnyAsync(x => x.Email == email, ct)) throw AppException.Conflict("An account with this email already exists.");
        var user = new CafeUser
        {
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            PasswordHash = passwords.Hash(request.Password),
            Role = UserRole.Customer
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        var token = tokens.CreateUserToken(user);
        return new LoginResponse(token.Token, token.ExpiresAt, user.Role.ToString(), user.CafeId, user.DisplayName);
    }

    public async Task<IReadOnlyList<CafeSummary>> GetCafesAsync(CancellationToken ct) =>
        await db.Cafes.AsNoTracking().OrderBy(x => x.Name).Select(x => new CafeSummary(x.Id, x.Slug, x.Name, x.Currency, x.TimeZone, x.IsActive)).ToListAsync(ct);

    public async Task<IReadOnlyList<CafeSummary>> GetPublicCafesAsync(CancellationToken ct) =>
        await db.Cafes.AsNoTracking().Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new CafeSummary(x.Id, x.Slug, x.Name, x.Currency, x.TimeZone, x.IsActive))
            .ToListAsync(ct);

    public async Task<CafeSummary> CreateCafeAsync(CreateCafeRequest request, CancellationToken ct)
    {
        ValidateCafe(request.Name, request.Currency, request.TimeZone);
        var baseSlug = Slugify(request.Name);
        if (baseSlug.Length == 0) throw AppException.BadRequest("Cafe name must include letters or numbers.");
        var slug = baseSlug;
        for (var index = 2; await db.Cafes.AnyAsync(x => x.Slug == slug, ct); index++) slug = $"{baseSlug}-{index}";
        var cafe = new Cafe { Name = request.Name.Trim(), Currency = request.Currency.Trim().ToUpperInvariant(), TimeZone = request.TimeZone.Trim(), Slug = slug };
        db.Cafes.Add(cafe);
        await db.SaveChangesAsync(ct);
        return Summary(cafe);
    }

    public async Task<CafeDetails> UpdateCafeAsync(Guid cafeId, UpdateCafeRequest request, CancellationToken ct)
    {
        ValidateCafe(request.Name, request.Currency, request.TimeZone);
        var cafe = await db.Cafes.SingleOrDefaultAsync(x => x.Id == cafeId, ct) ?? throw AppException.NotFound("Cafe not found.");
        cafe.Name = request.Name.Trim();
        cafe.Currency = request.Currency.Trim().ToUpperInvariant();
        cafe.TimeZone = request.TimeZone.Trim();
        cafe.Description = request.Description?.Trim();
        cafe.LogoUrl = request.LogoUrl?.Trim();
        cafe.CoverImageUrl = request.CoverImageUrl?.Trim();
        cafe.PromotionalText = request.PromotionalText?.Trim();
        cafe.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
        return Details(cafe);
    }

    public async Task<CafeDetails> GetCafeSettingsAsync(Guid cafeId, CancellationToken ct)
    {
        var cafe = await db.Cafes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == cafeId, ct)
            ?? throw AppException.NotFound("Cafe not found.");
        return Details(cafe);
    }

    public async Task<CafeTableDto> AddTableAsync(Guid cafeId, CreateTableRequest request, CancellationToken ct)
    {
        if (request.Number < 1 || string.IsNullOrWhiteSpace(request.Code) || request.Code.Trim().Length > 80)
            throw AppException.BadRequest("Table number and code are required; codes must be at most 80 characters.");
        if (!await db.Cafes.AnyAsync(x => x.Id == cafeId, ct)) throw AppException.NotFound("Cafe not found.");
        var code = request.Code.Trim();
        if (await db.Tables.AnyAsync(x => x.CafeId == cafeId && (x.Code == code || x.Number == request.Number), ct))
            throw AppException.Conflict("Table code and number must each be unique within a cafe.");
        var table = new CafeTable { CafeId = cafeId, Code = code, Number = request.Number };
        db.Tables.Add(table);
        await db.SaveChangesAsync(ct);
        return new CafeTableDto(table.Id, table.CafeId, table.Code, table.Number, table.IsActive);
    }

    public async Task<IReadOnlyList<CafeTableDto>> GetCafeTablesAsync(Guid cafeId, CancellationToken ct)
    {
        if (!await db.Cafes.AsNoTracking().AnyAsync(x => x.Id == cafeId, ct))
            throw AppException.NotFound("Cafe not found.");
        return await db.Tables.AsNoTracking().Where(x => x.CafeId == cafeId)
            .OrderBy(x => x.Number)
            .Select(x => new CafeTableDto(x.Id, x.CafeId, x.Code, x.Number, x.IsActive))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CafeTableDto>> GetManagerTablesAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var cafeId = ReadGuidClaim(principal, "cafeId") ?? throw AppException.Forbidden();
        return await GetCafeTablesAsync(cafeId, ct);
    }

    public Task<CafeTableDto> AddManagerTableAsync(Guid cafeId, CreateTableRequest request, CancellationToken ct) =>
        AddTableAsync(cafeId, request, ct);

    public async Task<CafeUser> CreateStaffAsync(Guid? cafeId, string email, string displayName, string password, UserRole role, CancellationToken ct)
    {
        if (!Enum.IsDefined(role) || role == UserRole.Customer || (role == UserRole.Manager && !cafeId.HasValue) ||
            (role == UserRole.SuperAdmin && cafeId.HasValue))
            throw AppException.BadRequest("Role and cafe assignment are inconsistent.");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(password))
            throw AppException.BadRequest("Email, display name, and password are required.");
        email = email.Trim().ToLowerInvariant();
        if (password.Length < 12)
            throw AppException.BadRequest("Email and display name are required; staff passwords must be at least 12 characters.");
        if (await db.Users.AnyAsync(x => x.Email == email, ct)) throw AppException.Conflict("An account with this email already exists.");
        if (cafeId.HasValue && !await db.Cafes.AnyAsync(x => x.Id == cafeId, ct)) throw AppException.NotFound("Cafe not found.");
        var user = new CafeUser { CafeId = cafeId, Email = email, DisplayName = displayName.Trim(), PasswordHash = passwords.Hash(password), Role = role };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task<StaffAccountDto> SubmitStaffApplicationAsync(CreateStaffApplicationRequest request, CancellationToken ct)
    {
        if (!await db.Cafes.AsNoTracking().AnyAsync(x => x.Id == request.CafeId && x.IsActive, ct))
            throw AppException.NotFound("Cafe not found.");
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.DisplayName) ||
            string.IsNullOrWhiteSpace(request.MobileNumber) || string.IsNullOrWhiteSpace(request.Password))
            throw AppException.BadRequest("Email, display name, mobile number, and password are required.");
        if (request.MobileNumber.Trim().Length > 32)
            throw AppException.BadRequest("Mobile number must be at most 32 characters.");
        if (request.Password.Length < 12)
            throw AppException.BadRequest("Staff passwords must be at least 12 characters.");
        var email = request.Email.Trim().ToLowerInvariant();
        if (!System.Net.Mail.MailAddress.TryCreate(email, out _))
            throw AppException.BadRequest("Enter a valid email address.");
        if (await db.Users.AnyAsync(x => x.Email == email, ct))
            throw AppException.Conflict("An account with this email already exists.");

        var user = new CafeUser
        {
            CafeId = request.CafeId,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            MobileNumber = request.MobileNumber.Trim(),
            PasswordHash = passwords.Hash(request.Password),
            Role = UserRole.Manager,
            IsActive = false
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return MapStaff(user);
    }

    public async Task<IReadOnlyList<StaffAccountDto>> GetStaffAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(x => x.Role != UserRole.Customer)
            .OrderBy(x => x.DisplayName).ThenBy(x => x.Email)
            .ToListAsync(ct);
        return users.Select(MapStaff).ToList();
    }

    public async Task<IReadOnlyList<StaffAccountDto>> GetPendingStaffAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(x => x.Role != UserRole.Customer && !x.IsActive)
            .OrderBy(x => x.DisplayName).ThenBy(x => x.Email)
            .ToListAsync(ct);
        return users.Select(MapStaff).ToList();
    }

    public async Task<StaffAccountDto> UpdateStaffAsync(Guid userId, UpdateStaffRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Role) || request.Role == UserRole.Customer)
            throw AppException.BadRequest("Staff role must be Manager or Super Admin.");
        if (request.Role == UserRole.Manager && !request.CafeId.HasValue)
            throw AppException.BadRequest("Select a cafe before assigning Manager access.");
        if (request.Role == UserRole.SuperAdmin && request.CafeId.HasValue)
            throw AppException.BadRequest("A Super Admin cannot be assigned to a cafe.");
        if (request.CafeId.HasValue && !await db.Cafes.AsNoTracking().AnyAsync(x => x.Id == request.CafeId.Value, ct))
            throw AppException.NotFound("Cafe not found.");

        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw AppException.NotFound("Staff account not found.");
        if (user.Role == UserRole.Customer)
            throw AppException.BadRequest("Customer accounts are not staff accounts.");

        var losingActiveSuperAdmin = user.Role == UserRole.SuperAdmin && user.IsActive &&
                                     (request.Role != UserRole.SuperAdmin || !request.IsActive);
        if (losingActiveSuperAdmin &&
            !await db.Users.AsNoTracking().AnyAsync(x => x.Id != user.Id && x.Role == UserRole.SuperAdmin && x.IsActive, ct))
            throw AppException.Conflict("At least one active Super Admin must remain.");

        user.Role = request.Role;
        user.CafeId = request.Role == UserRole.SuperAdmin ? null : request.CafeId;
        user.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
        return MapStaff(user);
    }

    public async Task<IReadOnlyList<AdminCategoryDto>> GetCafeCategoriesAsync(Guid cafeId, CancellationToken ct)
    {
        if (!await db.Cafes.AsNoTracking().AnyAsync(x => x.Id == cafeId, ct))
            throw AppException.NotFound("Cafe not found.");
        var categories = await db.Categories.AsNoTracking().Where(x => x.CafeId == cafeId)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .ToListAsync(ct);
        return categories.Select(x => new AdminCategoryDto(x.Id, x.Name, x.SortOrder)).ToList();
    }

    public async Task<IReadOnlyList<AdminMenuItemDto>> GetCafeMenuItemsAsync(Guid cafeId, CancellationToken ct)
    {
        if (!await db.Cafes.AsNoTracking().AnyAsync(x => x.Id == cafeId, ct))
            throw AppException.NotFound("Cafe not found.");
        var items = await db.MenuItems.AsNoTracking().Where(x => x.CafeId == cafeId)
            .OrderBy(x => x.Name)
            .ToListAsync(ct);
        return items.Select(x => new AdminMenuItemDto(x.Id, x.CategoryId, x.Name, x.Description, x.Price, x.ImageUrl, x.IsAvailable)).ToList();
    }

    public async Task<AdminCategoryDto> AddCategoryAsync(Guid cafeId, CreateCategoryRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw AppException.BadRequest("Category name is required.");
        if (!await db.Cafes.AnyAsync(x => x.Id == cafeId, ct)) throw AppException.NotFound("Cafe not found.");
        var category = new MenuCategory { CafeId = cafeId, Name = request.Name.Trim(), SortOrder = request.SortOrder };
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return new AdminCategoryDto(category.Id, category.Name, category.SortOrder);
    }

    public async Task<AdminMenuItemDto> AddMenuItemAsync(Guid cafeId, CreateMenuItemRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Price < 0) throw AppException.BadRequest("Item name and a non-negative price are required.");
        var category = await db.Categories.SingleOrDefaultAsync(x => x.Id == request.CategoryId && x.CafeId == cafeId, ct)
            ?? throw AppException.BadRequest("Category does not belong to this cafe.");
        var item = new MenuItem { CafeId = cafeId, CategoryId = category.Id, Name = request.Name.Trim(), Description = request.Description?.Trim(), Price = request.Price, ImageUrl = request.ImageUrl?.Trim(), IsAvailable = request.IsAvailable };
        db.MenuItems.Add(item);
        await db.SaveChangesAsync(ct);
        return new AdminMenuItemDto(item.Id, item.CategoryId, item.Name, item.Description, item.Price, item.ImageUrl, item.IsAvailable);
    }

    public async Task<IReadOnlyList<OrderDto>> GetManagerQueueAsync(ClaimsPrincipal principal, OrderStatus? status, DateOnly? date, CancellationToken ct)
    {
        var isSuperAdmin = principal.IsInRole(nameof(UserRole.SuperAdmin));
        var cafeId = ReadGuidClaim(principal, "cafeId");
        if (!isSuperAdmin && cafeId is null) throw AppException.Forbidden();
        var query = db.Orders.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (!isSuperAdmin) query = query.Where(x => x.CafeId == cafeId);
        if (status.HasValue) query = query.Where(x => x.Status == status.Value);
        if (date.HasValue)
        {
            var timeZoneId = await db.Cafes.AsNoTracking()
                .Where(x => isSuperAdmin || x.Id == cafeId)
                .Select(x => x.TimeZone).FirstOrDefaultAsync(ct)
                ?? throw AppException.Forbidden();
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            var localStart = date.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone), TimeSpan.Zero);
            var end = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart.AddDays(1), timeZone), TimeSpan.Zero);
            query = query.Where(x => x.CreatedAt >= start && x.CreatedAt < end);
        }
        var take = int.TryParse(configuration["Orders:QueueTake"], out var configured) && configured > 0 ? configured : 200;
        return (await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(take).ToListAsync(ct))
            .Select(order => Map(order)).ToList();
    }

    public async Task<OrderDto> UpdateOrderStatusAsync(Guid id, UpdateOrderStatusRequest request, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Status) || request.Status is OrderStatus.PendingPayment or OrderStatus.PaymentFailed)
            throw AppException.BadRequest("This status cannot be set by a manager.");
        var isSuperAdmin = principal.IsInRole(nameof(UserRole.SuperAdmin));
        var cafeId = ReadGuidClaim(principal, "cafeId");
        if (!isSuperAdmin && cafeId is null) throw AppException.Forbidden();
        var order = await db.Orders.Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id && (isSuperAdmin || x.CafeId == cafeId), ct)
            ?? throw AppException.NotFound("Order not found in your cafe.");
        if (order.Status is OrderStatus.PendingPayment or OrderStatus.PaymentFailed && request.Status != OrderStatus.Cancelled)
            throw AppException.Conflict("Order status cannot advance until the payment provider confirms payment.");
        order.Status = request.Status;
        order.EstimatedReadyAt = request.EstimatedReadyAt?.ToUniversalTime();
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var dto = Map(order);
        await notifier.OrderUpdatedAsync(ToStatusUpdate(order), ct);
        return dto;
    }

    public async Task<PaymentSessionDto> CreatePaymentAsync(Guid orderId, CreatePaymentRequest request, ClaimsPrincipal principal,
        IPaymentGateway gateway, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Provider) || request.Provider is PaymentProvider.Cash or PaymentProvider.Upi)
            throw AppException.BadRequest("Use the counter payment confirmation endpoint for cash and UPI.");
        var order = await db.Orders.Include(x => x.Payments).SingleOrDefaultAsync(x => x.Id == orderId, ct)
            ?? throw AppException.NotFound("Order not found.");
        EnsureCanRead(order, principal);
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Completed) throw AppException.Conflict("This order cannot be paid.");
        var cafe = await db.Cafes.AsNoTracking().SingleAsync(x => x.Id == order.CafeId, ct);
        var payment = new PaymentRecord { OrderId = order.Id, Provider = request.Provider, Amount = order.Total, Currency = cafe.Currency };
        order.Payments.Add(payment);
        var session = await gateway.CreateSessionAsync(order, request.Provider, ct);
        payment.ProviderSessionId = session.SessionId;
        payment.CheckoutUrl = session.CheckoutUrl;
        await db.SaveChangesAsync(ct);
        return session;
    }

    public async Task<UpiPaymentIntentDto> GetUpiIntentAsync(Guid orderId, ClaimsPrincipal principal, CancellationToken ct)
    {
        var vpa = configuration["Payments:UpiVpa"];
        if (string.IsNullOrWhiteSpace(vpa)) throw new AppException(503, "Payments:UpiVpa is required to generate a UPI QR.");
        var payeeName = configuration["Payments:UpiPayeeName"] ?? "Cafe";
        var order = await EnsurePayableCounterOrderAsync(orderId, principal, ct);
        var cafe = await db.Cafes.AsNoTracking().SingleAsync(x => x.Id == order.CafeId, ct);
        var uri = $"upi://pay?pa={Uri.EscapeDataString(vpa)}&pn={Uri.EscapeDataString(payeeName)}" +
                  $"&am={order.Total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}" +
                  $"&cu={Uri.EscapeDataString(cafe.Currency)}" +
                  $"&tn={Uri.EscapeDataString($"Order {order.OrderNumber}")}";
        return new UpiPaymentIntentDto(vpa, payeeName, uri, order.Total, cafe.Currency, order.OrderNumber);
    }

    public async Task<OrderDto> ConfirmCounterPaymentAsync(Guid orderId, ConfirmCounterPaymentRequest request,
        ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Method)) throw AppException.BadRequest("Unsupported payment method.");
        var order = await EnsurePayableCounterOrderAsync(orderId, principal, ct);
        var cafe = await db.Cafes.AsNoTracking().SingleAsync(x => x.Id == order.CafeId, ct);
        var amount = request.Amount ?? order.Total;
        if (amount <= 0) throw AppException.BadRequest("Collected amount must be greater than zero.");
        var note = request.Note?.Trim();
        if (amount != order.Total && string.IsNullOrWhiteSpace(note))
            throw AppException.BadRequest("Add a note when the collected amount differs from the order total.");
        var reference = request.TransactionReference?.Trim();
        if (request.Method == PaymentMethod.Upi && string.IsNullOrWhiteSpace(reference))
            throw AppException.BadRequest("Enter the UPI transaction ID / UTR to confirm payment.");

        var collectorId = ReadGuidClaim(principal, ClaimTypes.NameIdentifier, "sub");
        db.Payments.Add(new PaymentRecord
        {
            OrderId = order.Id,
            Provider = request.Method == PaymentMethod.Cash ? PaymentProvider.Cash : PaymentProvider.Upi,
            Status = PaymentStatus.Paid,
            Amount = amount,
            Currency = cafe.Currency,
            TransactionReference = reference,
            CollectedByUserId = collectorId,
            CollectedAt = DateTimeOffset.UtcNow,
            Note = note
        });
        order.Status = OrderStatus.Placed;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var dto = Map(order);
        await notifier.OrderUpdatedAsync(ToStatusUpdate(order), ct);
        return dto;
    }

    private async Task<CafeOrder> EnsurePayableCounterOrderAsync(Guid orderId, ClaimsPrincipal principal, CancellationToken ct)
    {
        var isSuperAdmin = principal.IsInRole(nameof(UserRole.SuperAdmin));
        var managerCafe = ReadGuidClaim(principal, "cafeId");
        if (!isSuperAdmin && (!principal.IsInRole(nameof(UserRole.Manager)) || managerCafe is null))
            throw AppException.Forbidden("Only a Manager or Super Admin can collect counter payments.");

        var order = await db.Orders.Include(x => x.Payments).SingleOrDefaultAsync(x => x.Id == orderId, ct)
            ?? throw AppException.NotFound("Order not found.");
        if (!isSuperAdmin && order.CafeId != managerCafe)
            throw AppException.Forbidden("This order belongs to another cafe.");
        if (order.Status is not (OrderStatus.PendingPayment or OrderStatus.PaymentFailed))
            throw AppException.Conflict("This order is not waiting for payment.");
        if (order.Payments.Any(x => x.Status == PaymentStatus.Paid))
            throw AppException.Conflict("This order has already been paid.");
        return order;
    }

    public async Task ProcessWebhookAsync(PaymentProvider provider, string payload, CancellationToken ct)
    {
        using var document = System.Text.Json.JsonDocument.Parse(payload);
        var root = document.RootElement;
        string? reference = null;
        string? transactionId = null;
        bool? paid = null;
        if (provider == PaymentProvider.Razorpay)
        {
            var entity = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
            reference = entity.GetProperty("order_id").GetString();
            transactionId = entity.TryGetProperty("id", out var paymentId) ? paymentId.GetString() : null;
            paid = root.GetProperty("event").GetString() switch
            {
                "payment.captured" => true,
                "payment.failed" => false,
                _ => null
            };
        }
        else
        {
            var eventType = root.GetProperty("type").GetString();
            var session = root.GetProperty("data").GetProperty("object");
            reference = session.GetProperty("id").GetString();
            transactionId = session.TryGetProperty("payment_intent", out var intent) && intent.ValueKind == System.Text.Json.JsonValueKind.String
                ? intent.GetString() : reference;
            paid = eventType switch
            {
                "checkout.session.completed" when session.GetProperty("payment_status").GetString() == "paid" => true,
                "checkout.session.async_payment_failed" => false,
                _ => null
            };
        }
        if (string.IsNullOrWhiteSpace(reference) || !paid.HasValue) return;
        var payment = await db.Payments.Include(x => x.Order).ThenInclude(x => x.Items)
            .SingleOrDefaultAsync(x => x.Provider == provider && x.ProviderSessionId == reference, ct);
        if (payment is null) return;
        payment.Status = paid.Value ? PaymentStatus.Paid : PaymentStatus.Failed;
        if (paid.Value) payment.TransactionReference = transactionId;
        if (paid.Value && payment.Order.Status is OrderStatus.PendingPayment or OrderStatus.PaymentFailed)
            payment.Order.Status = OrderStatus.Placed;
        else if (payment.Order.Status == OrderStatus.PendingPayment) payment.Order.Status = OrderStatus.PaymentFailed;
        payment.Order.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.OrderUpdatedAsync(ToStatusUpdate(payment.Order), ct);
    }

    private static void EnsureCanRead(CafeOrder order, ClaimsPrincipal principal)
    {
        if (principal.IsInRole(nameof(UserRole.SuperAdmin))) return;
        var cafe = ReadGuidClaim(principal, "cafeId");
        if (principal.IsInRole(nameof(UserRole.Manager)) && cafe == order.CafeId) return;
        var orderClaim = ReadGuidClaim(principal, "orderId");
        if (principal.IsInRole("Guest") && orderClaim == order.Id) return;
        var userId = ReadGuidClaim(principal, ClaimTypes.NameIdentifier, "sub");
        if (userId.HasValue && order.CustomerUserId == userId) return;
        throw AppException.Forbidden();
    }

    private static Guid? ReadGuidClaim(ClaimsPrincipal principal, params string[] names)
    {
        foreach (var name in names)
            if (Guid.TryParse(principal.FindFirst(name)?.Value, out var value)) return value;
        return null;
    }
    private static string CreateOrderNumber() => $"ORD{DateTimeOffset.UtcNow:yyMMddHHmmss}{Random.Shared.Next(1000, 9999)}";
    private static OrderStatusChangedDto ToStatusUpdate(CafeOrder order) =>
        new(order.Id, order.OrderNumber, order.CafeId, order.TableNumber, order.Status, order.EstimatedReadyAt, order.UpdatedAt);
    private static string Slugify(string value) => string.Join('-', value.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Where(c => char.IsLetterOrDigit(c) || c == '-').Aggregate(new StringBuilder(), (builder, c) => builder.Append(c)).ToString().Trim('-');
    private static void ValidateCafe(string name, string currency, string timeZone)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160) throw AppException.BadRequest("Cafe name is required and must be at most 160 characters.");
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 || !currency.All(char.IsLetter))
            throw AppException.BadRequest("Currency must be a three-letter ISO code.");
        try { TimeZoneInfo.FindSystemTimeZoneById(timeZone); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw AppException.BadRequest("Unknown time zone.");
        }
    }
    private static CafeSummary Summary(Cafe cafe) => new(cafe.Id, cafe.Slug, cafe.Name, cafe.Currency, cafe.TimeZone, cafe.IsActive);
    private static StaffAccountDto MapStaff(CafeUser user) =>
        new(user.Id, user.Email, user.DisplayName, user.MobileNumber, user.Role, user.CafeId, user.IsActive);
    private static CafeDetails Details(Cafe cafe) => new(cafe.Id, cafe.Id, cafe.Slug, cafe.Name, cafe.Currency, cafe.TimeZone, cafe.Description, cafe.LogoUrl, cafe.CoverImageUrl, cafe.PromotionalText, cafe.IsActive);
    private static OrderDto Map(CafeOrder order, string? guestToken = null, DateTimeOffset? expires = null) =>
        new(order.Id, order.OrderNumber, order.CafeId, order.TableNumber, order.Status, order.Subtotal, order.Total,
            order.EstimatedReadyAt, order.CreatedAt, order.Items.Select(x => new OrderLineDto(x.MenuItemId, x.Name, x.Quantity, x.UnitPrice, x.LineTotal)).ToList(),
            order.CustomerName, order.CustomerPhone, order.Notes, guestToken, expires);
}
