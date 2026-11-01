using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using RecipesList.Core.Users;

namespace RecipesList.Api.Auth;

/// <summary>Claims carried in the session cookie and how a user is signed in.</summary>
internal static class AppClaims
{
    public const string UserId = ClaimTypes.NameIdentifier;

    /// <summary>"true" once the user has a nickname; lets the onboarding gate skip a database lookup.</summary>
    public const string Onboarded = "rl:onboarded";

    /// <summary>The user's session version when the cookie was issued; a logout raises it, which ends the cookie.</summary>
    public const string SessionVersion = "rl:sv";

    public static ClaimsPrincipal CreatePrincipal(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var claims = new List<Claim>
        {
            new(UserId, user.Id.ToString()),
            new(Onboarded, user.Nickname is null ? "false" : "true"),
            new(SessionVersion, user.SessionVersion.ToString(CultureInfo.InvariantCulture)),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>Issues (or re-issues, e.g. after onboarding) the persistent 30-day session cookie.</summary>
    public static Task SignInAsync(HttpContext context, User user) =>
        context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            CreatePrincipal(user),
            new AuthenticationProperties { IsPersistent = true });
}
