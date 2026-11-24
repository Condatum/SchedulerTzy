using FluentValidation;
using LumexUI.Extensions;
using Microsoft.AspNetCore.Identity;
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

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapDefaultEndpoints();
app.MapAccountEndpoints();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
