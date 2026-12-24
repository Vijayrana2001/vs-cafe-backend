using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using VsCafe.Api;
using VsCafe.Application;
using VsCafe.Domain;
using VsCafe.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var usesEphemeralDevelopmentSigningKey = false;
if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["Jwt:SigningKey"]))
{
    builder.Configuration["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    usesEphemeralDevelopmentSigningKey = true;
}
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiSecurity(builder.Configuration);
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "JWT Bearer token (e.g. Bearer <token>)",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = []
    });
});

var app = builder.Build();
if (usesEphemeralDevelopmentSigningKey)
    app.Logger.LogWarning("Jwt:SigningKey is not configured; using a temporary development-only signing key. Tokens will expire on restart.");
await BootstrapSuperAdminAsync(app.Services, app.Configuration);

app.UseMiddleware<ApiExceptionMiddleware>();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseStaticFiles();
app.UseHttpsRedirection();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapControllers();
app.MapHub<OrderHub>("/hubs/orders").RequireAuthorization();

app.Run();

static async Task BootstrapSuperAdminAsync(IServiceProvider services, IConfiguration configuration)
{
    var email = configuration["Bootstrap:SuperAdminEmail"];
    var password = configuration["Bootstrap:SuperAdminPassword"];
    if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(password)) return;
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || password.Length < 12)
        throw new InvalidOperationException("Set both Bootstrap:SuperAdminEmail and Bootstrap:SuperAdminPassword (at least 12 characters).");

    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
    if (await db.Users.AnyAsync(x => x.Role == UserRole.SuperAdmin)) return;
    var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();
    db.Users.Add(new CafeUser
    {
        Email = email.Trim().ToLowerInvariant(),
        DisplayName = email.Trim(),
        Role = UserRole.SuperAdmin,
        PasswordHash = passwords.Hash(password)
    });
    await db.SaveChangesAsync();
}

public partial class Program { }
