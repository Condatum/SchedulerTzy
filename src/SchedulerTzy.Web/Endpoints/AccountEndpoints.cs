using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Web.Endpoints;

/// <summary>
/// Minimal API endpoints handling cookie-based sign-in, account registration, and sign-out for Blazor SSR forms.
/// </summary>
public static class AccountEndpoints
{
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

            if (string.IsNullOrEmpty(trimmedEmail) || string.IsNullOrEmpty(password))
            {
                return Results.LocalRedirect(BuildLoginErrorUrl(safeReturnUrl));
            }

            var result = await signInManager.PasswordSignInAsync(
                trimmedEmail,
                password,
                isPersistent: rememberMe == true,
                lockoutOnFailure: false);

            if (result.Succeeded)
            {
                return Results.LocalRedirect(safeReturnUrl ?? "/studio");
            }

            return Results.LocalRedirect(BuildLoginErrorUrl(safeReturnUrl));
        });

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
                var missingMsg = Uri.EscapeDataString("Display name, email, and password are required.");
                return Results.LocalRedirect($"/account/register?error={missingMsg}");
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
                var message = string.Join(" ", createResult.Errors.Select(e => e.Description));
                if (string.IsNullOrWhiteSpace(message))
                {
                    message = "Unable to create your account. Please verify your details and try again.";
                }

                return Results.LocalRedirect($"/account/register?error={Uri.EscapeDataString(message)}");
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            return Results.LocalRedirect("/studio");
        });

        endpoints.MapPost("/account/logout", async (SignInManager<ApplicationUser> signInManager) =>
        {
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

    private static string BuildLoginErrorUrl(string? safeReturnUrl) =>
        safeReturnUrl is null
            ? "/account/login?error=invalid"
            : $"/account/login?error=invalid&returnUrl={Uri.EscapeDataString(safeReturnUrl)}";
}
