using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using VsCafe.Application;
using VsCafe.Infrastructure;

namespace VsCafe.Api;

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (AppException exception)
        {
            if (context.Response.HasStarted) throw;
            context.Response.Clear();
            context.Response.StatusCode = exception.StatusCode;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                type = "about:blank",
                title = exception.StatusCode >= 500 ? "Service unavailable" : "Request failed",
                status = exception.StatusCode,
                detail = exception.Message,
                instance = context.Request.Path.Value
            });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unhandled request failure for {Path}", context.Request.Path);
            if (context.Response.HasStarted) throw;
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                type = "about:blank",
                title = "An unexpected error occurred.",
                status = 500,
                detail = "The request could not be completed.",
                instance = context.Request.Path.Value
            });
        }
    }
}

public sealed class OrderHub(CafeDbContext db) : Hub
{
    public async Task JoinOrder(Guid orderId)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId);
        if (order is null || !CanReadOrder(Context.User!, order.Id, order.CafeId, order.CustomerUserId))
            throw new HubException("Not authorized for this order.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"order:{orderId}");
    }

    public async Task JoinCafe(Guid cafeId)
    {
        var user = Context.User!;
        if (!user.IsInRole("SuperAdmin") &&
            (!user.IsInRole("Manager") || !Guid.TryParse(user.FindFirstValue("cafeId"), out var managerCafe) || managerCafe != cafeId))
            throw new HubException("Not authorized for this cafe.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"cafe:{cafeId}");
    }

    private static bool CanReadOrder(ClaimsPrincipal user, Guid orderId, Guid cafeId, Guid? customerId)
    {
        if (user.IsInRole("SuperAdmin")) return true;
        if (user.IsInRole("Manager") && Guid.TryParse(user.FindFirstValue("cafeId"), out var managerCafe) && managerCafe == cafeId) return true;
        if (user.IsInRole("Guest") && Guid.TryParse(user.FindFirstValue("orderId"), out var tokenOrder) && tokenOrder == orderId) return true;
        var userIdClaim = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return customerId.HasValue && Guid.TryParse(userIdClaim, out var userId) && customerId == userId;
    }
}

public sealed class SignalROrderNotifier(IHubContext<OrderHub> hub) : IOrderNotifier
{
    public async Task OrderUpdatedAsync(OrderStatusChangedDto update, CancellationToken cancellationToken)
    {
        await hub.Clients.Groups($"order:{update.OrderId}", $"cafe:{update.CafeId}")
            .SendAsync("OrderStatusChanged", update, cancellationToken);
    }
}

public static class ApiRegistration
{
    public static IServiceCollection AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var issuer = configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt:Issuer is required.");
        var audience = configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Jwt:Audience is required.");
        var signingKey = configuration["Jwt:SigningKey"] ?? throw new InvalidOperationException("Jwt:SigningKey is required.");
        if (Encoding.UTF8.GetByteCount(signingKey) < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = issuer,
                ValidateAudience = true, ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                RoleClaimType = ClaimTypes.Role,
                NameClaimType = "sub"
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var token = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs/orders"))
                        context.Token = token;
                    return Task.CompletedTask;
                }
            };
        });

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(options => options.AddPolicy("Frontend", policy =>
        {
            if (origins.Length > 0) policy.WithOrigins(origins);
            else policy.SetIsOriginAllowed(_ => false);
            policy.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
        }));
        services.AddAuthorization();
        services.AddSignalR().AddJsonProtocol(options =>
            options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddScoped<CafeService>();
        services.AddScoped<IOrderNotifier, SignalROrderNotifier>();
        return services;
    }
}
