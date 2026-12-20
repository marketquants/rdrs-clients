using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace RdrsClients.Web.Services;

/// <summary>
/// Keeps sign-ins in step with the Security page: a locked user is signed out, and a user who gains or
/// loses administrator access gets it on their next page load (cookie) or within a minute (open Blazor tab).
/// </summary>
public static class SessionGuard
{
    public static bool IsAdmin(ClaimsPrincipal p) => p.IsInRole(UserService.AdminRole);

    /// <summary>Runs on every HTTP request that carries the sign-in cookie.</summary>
    public static async Task ValidateCookieAsync(CookieValidatePrincipalContext ctx)
    {
        // Static files (css, js, fonts, images) don't need a database check.
        if (Path.HasExtension(ctx.HttpContext.Request.Path.Value)) return;
        var id = ctx.Principal is null ? null : UserService.UserId(ctx.Principal);
        var users = ctx.HttpContext.RequestServices.GetRequiredService<UserService>();
        var (canSignIn, isAdmin) = id is null ? (false, false) : await users.SessionStateAsync(id.Value);
        if (!canSignIn)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        if (isAdmin != IsAdmin(ctx.Principal!))
        {
            var user = await users.FindAsync(id!.Value);
            ctx.ReplacePrincipal(UserService.Principal(user!));
            ctx.ShouldRenew = true;
        }
    }
}

/// <summary>Re-checks the user of an open interactive tab every minute.</summary>
public class RevalidatingAuthStateProvider(ILoggerFactory logger, IServiceScopeFactory scopes)
    : RevalidatingServerAuthenticationStateProvider(logger)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct)
    {
        var id = UserService.UserId(state.User);
        if (id is null) return false;
        await using var scope = scopes.CreateAsyncScope();
        var (canSignIn, isAdmin) = await scope.ServiceProvider.GetRequiredService<UserService>().SessionStateAsync(id.Value);
        // Returning false signs the tab out; a change in admin access also forces a fresh sign-in state.
        return canSignIn && isAdmin == SessionGuard.IsAdmin(state.User);
    }
}
