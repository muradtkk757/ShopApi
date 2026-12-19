using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using ShopApi.Controllers;
using ShopApi.Data;
using ShopApi.Filters;
using ShopApi.Middleware;
using ShopApi.Options;
using ShopApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Render/Railway inject PORT; bind to it when present.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://+:{port}");
}

builder.Services.AddControllers(o => o.Filters.Add<FluentValidationFilter>())
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

// ---------- Database (supports ConnectionStrings:DefaultConnection or DATABASE_URL) ----------
var connectionString = ResolveConnectionString(builder.Configuration)
    ?? throw new InvalidOperationException("No database connection string configured (ConnectionStrings__DefaultConnection or DATABASE_URL).");
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));

// ---------- JWT ----------
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .Validate(o => o.SecretKey.Length >= 32, "Jwt:SecretKey must be at least 32 characters (set Jwt__SecretKey).")
    .ValidateOnStart();
builder.Services.AddSingleton<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOpts) =>
    {
        var jwt = jwtOpts.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = TokenService.SubjectClaim,
            RoleClaimType = TokenService.RoleClaim
        };
        options.Events = new JwtBearerEvents
        {
            OnChallenge = ctx =>
            {
                ctx.HandleResponse();
                return WriteProblemAsync(ctx.HttpContext, 401, "Unauthorized", "Authentication is required to access this resource.");
            },
            OnForbidden = ctx =>
                WriteProblemAsync(ctx.HttpContext, 403, "Forbidden", "You do not have permission to access this resource.")
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Admin, p => p.RequireRole("Admin"));

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<OrderService>();

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// ---------- OpenAPI ----------
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "Shop API";
        document.Info.Version = "v1";
        document.Info.Description =
            "Mini e-commerce backend: JWT auth, admin/user roles, paginated & filterable lists, stock-safe orders.";
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Enter a valid JWT access token."
        };
        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
            });
        }
        return Task.CompletedTask;
    });
});

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (IsTrue(app.Configuration["AUTO_MIGRATE"])) await db.Database.MigrateAsync();

    var admin = app.Configuration.GetSection(SeedOptions.SectionName).Get<SeedOptions>();
    if (admin is not null) await DbSeeder.SeedAdminAsync(db, admin.Email, admin.Password, admin.FullName);
    if (IsTrue(app.Configuration["SEED_DATA"])) await DbSeeder.SeedCatalogAsync(db);
}

app.UseMiddleware<GlobalExceptionMiddleware>();

app.MapOpenApi();
app.UseSwaggerUI(o =>
{
    o.SwaggerEndpoint("/openapi/v1.json", "Shop API v1");
    o.RoutePrefix = "swagger";
});
app.MapScalarApiReference(o => o.Title = "Shop API");

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();

app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
{
    bool ok;
    try { ok = await db.Database.CanConnectAsync(ct); } catch { ok = false; }
    return ok
        ? Results.Ok(new { status = "Healthy", database = "Connected", timestamp = DateTime.UtcNow })
        : Results.Json(new { status = "Unhealthy", database = "Disconnected", timestamp = DateTime.UtcNow }, statusCode: 503);
}).WithTags("Health");

app.MapControllers();

await app.RunAsync();

static bool IsTrue(string? v) => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);

static Task WriteProblemAsync(HttpContext ctx, int status, string title, string detail)
{
    ctx.Response.StatusCode = status;
    ctx.Response.ContentType = "application/problem+json";
    var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Instance = ctx.Request.Path };
    problem.Extensions["traceId"] = ctx.TraceIdentifier;
    return ctx.Response.WriteAsync(JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
}

static string? ResolveConnectionString(IConfiguration config)
{
    var explicitCs = config.GetConnectionString("DefaultConnection");
    if (!string.IsNullOrWhiteSpace(explicitCs)) return explicitCs;

    var url = config["DATABASE_URL"];
    if (string.IsNullOrWhiteSpace(url)) return null;

    // postgres://user:pass@host:port/db  ->  Npgsql connection string
    var uri = new Uri(url);
    var userInfo = uri.UserInfo.Split(':', 2);
    return $"Host={uri.Host};Port={(uri.Port > 0 ? uri.Port : 5432)};Database={uri.AbsolutePath.TrimStart('/')};" +
           $"Username={Uri.UnescapeDataString(userInfo[0])};Password={Uri.UnescapeDataString(userInfo.ElementAtOrDefault(1) ?? "")};" +
           "SSL Mode=Require;Trust Server Certificate=true";
}

public partial class Program { }
