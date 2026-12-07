using System.Threading.RateLimiting;
using FluentValidation;
using LumexUI.Extensions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SchedulerTzy.ServiceDefaults;
using SchedulerTzy.Web.Components;
using SchedulerTzy.Web.Data;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Data.Queries;
using SchedulerTzy.Web.Endpoints;
using SchedulerTzy.Web.Services;
using SchedulerTzy.Web.Services.Abstractions;
using SchedulerTzy.Web.State;
using TailwindMerge.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var pgConnectionString = builder.Configuration.GetConnectionString("schedulerdb");
var hasPostgresConnection = !string.IsNullOrWhiteSpace(pgConnectionString);
var effectivePgConnection = hasPostgresConnection
    ? pgConnectionString!
    : "Host=localhost;Database=schedulertzy;Username=postgres";

builder.Services.AddNpgsqlDataSource(effectivePgConnection);
builder.Services.AddPooledDbContextFactory<ApplicationDbContext>((sp, options) =>
    options.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());

if (hasPostgresConnection)
{
    builder.EnrichNpgsqlDbContext<ApplicationDbContext>();
}

if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("cache")))
{
    builder.AddRedisDistributedCache("cache");
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    if (builder.Configuration.GetValue<bool>("TrustAllForwardedHeaders"))
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

builder.Services.AddDataProtection()
    .SetApplicationName("SchedulerTzy")
    .PersistKeysToDbContext<ApplicationDbContext>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.OnRejected = (context, _) =>
    {
        var path = context.HttpContext.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/account/perform-register", StringComparison.OrdinalIgnoreCase))
        {
            context.HttpContext.Response.Redirect("/account/register?error=rate_limited");
        }
        else if (path.StartsWith("/account/perform-login", StringComparison.OrdinalIgnoreCase))
        {
            context.HttpContext.Response.Redirect("/account/login?error=rate_limited");
        }
        return ValueTask.CompletedTask;
    };
});

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies(options =>
    {
        options.ApplicationCookie?.Configure(cookie =>
        {
            cookie.LoginPath = "/account/login";
            cookie.AccessDeniedPath = "/account/login";
        });
    });

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireDigit = true;
        options.Password.RequiredLength = 8;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddLumexServices();
builder.Services.AddTailwindMerge();
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

builder.Services.AddHttpClient(nameof(YouTubeImportService));
builder.Services.AddSingleton<IBroadcastScheduleEngine, BroadcastScheduleEngine>();
builder.Services.AddScoped<IYouTubeImportService, YouTubeImportService>();
builder.Services.AddScoped<ITvGuideReadRepository, TvGuideReadRepository>();
builder.Services.AddScoped<IChannelStudioService, ChannelStudioService>();
builder.Services.AddScoped<TunerStateContainer>();

var app = builder.Build();

if (hasPostgresConnection)
{
    await DatabaseInitializer.InitializeAsync(app.Services);
}
else
{
    app.Logger.LogWarning(
        "ConnectionStrings:schedulerdb is not configured. Skipping automatic EF migrations and demo seeding.");
}

app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
    context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.TryAdd("X-Frame-Options", "SAMEORIGIN");
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    if (app.Configuration.GetValue<bool>("EnableHttpsRedirection"))
    {
        app.UseHttpsRedirection();
    }
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapDefaultEndpoints();
app.MapAccountEndpoints();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
