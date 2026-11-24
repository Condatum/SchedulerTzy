using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Web.Endpoints;

/// <summary>
/// Minimal API endpoints handling cookie-based sign-in, account registration, and sign-out for Blazor SSR forms.
/// </summary>
public static class AccountEndpoints
{
    private const int MaxDisplayNameLength = 80;
    private const int MaxEmailLength = 254;
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 128;

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/account/perform-login", async (
            [FromForm] string? email,
            [FromForm] string? password,
            [FromForm] bool? rememberMe,
            [FromForm] string? returnUrl,
            SignInManager<ApplicationUser> signInManager) =>
        {
            var safeReturnUrl = NormalizeLocalReturnUrl(returnUrl);
            var trimmedEmail = email?.Trim();

            if (string.IsNullOrEmpty(trimmedEmail) ||
                trimmedEmail.Length > MaxEmailLength ||
                string.IsNullOrEmpty(password) ||
                password.Length > MaxPasswordLength)
            {
                return Results.LocalRedirect(BuildLoginErrorUrl("invalid", safeReturnUrl));
            }

            var result = await signInManager.PasswordSignInAsync(
                trimmedEmail,
                password,
                isPersistent: rememberMe == true,
                lockoutOnFailure: true);

            if (result.Succeeded)
            {
                return Results.LocalRedirect(safeReturnUrl ?? "/studio");
            }

            var errorCode = result.IsLockedOut ? "locked" : "invalid";
            return Results.LocalRedirect(BuildLoginErrorUrl(errorCode, safeReturnUrl));
        }).RequireRateLimiting("auth");

        endpoints.MapPost("/account/perform-register", async (
            [FromForm] string? displayName,
            [FromForm] string? email,
            [FromForm] string? password,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager) =>
        {
            var trimmedName = displayName?.Trim() ?? string.Empty;
            var trimmedEmail = email?.Trim() ?? string.Empty;

            if (string.IsNullOrEmpty(trimmedName) ||
                string.IsNullOrEmpty(trimmedEmail) ||
                string.IsNullOrEmpty(password))
            {
                return Results.LocalRedirect("/account/register?error=missing");
            }

            if (trimmedName.Length > MaxDisplayNameLength ||
                trimmedEmail.Length > MaxEmailLength ||
                password.Length < MinPasswordLength ||
                password.Length > MaxPasswordLength)
            {
                return Results.LocalRedirect("/account/register?error=invalid_length");
            }

            var user = new ApplicationUser
            {
                UserName = trimmedEmail,
                Email = trimmedEmail,
                DisplayName = trimmedName,
                EmailConfirmed = true
            };

            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                var hasPasswordError = createResult.Errors.Any(e =>
                    e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase));
                var errorCode = hasPasswordError ? "weak_password" : "registration_failed";
                return Results.LocalRedirect($"/account/register?error={errorCode}");
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            return Results.LocalRedirect("/studio");
        }).RequireRateLimiting("auth");

        endpoints.MapPost("/account/logout", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            SignInManager<ApplicationUser> signInManager) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(httpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            await signInManager.SignOutAsync();
            return Results.LocalRedirect("/");
        });

        return endpoints;
    }

    private static string? NormalizeLocalReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return null;
        }

        var candidate = returnUrl.Trim();
        if (!candidate.StartsWith('/') ||
            candidate.StartsWith("//", StringComparison.Ordinal) ||
            candidate.StartsWith("/\\", StringComparison.Ordinal))
        {
            return null;
        }

        return Uri.IsWellFormedUriString(candidate, UriKind.Relative) ? candidate : null;
    }

    private static string BuildLoginErrorUrl(string errorCode, string? safeReturnUrl) =>
        safeReturnUrl is null
            ? $"/account/login?error={errorCode}"
            : $"/account/login?error={errorCode}&returnUrl={Uri.EscapeDataString(safeReturnUrl)}";
}
