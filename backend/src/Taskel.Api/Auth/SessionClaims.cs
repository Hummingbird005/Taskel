using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Taskel.Api.Models;

namespace Taskel.Api.Auth;

/// <summary>What a browser session says about its account.</summary>
public static class SessionClaims
{
    /// <summary>The account's <see cref="User.SessionStamp"/> when the session was opened; absent when it had none.</summary>
    public const string Stamp = "taskel:session";

    public static ClaimsPrincipal PrincipalOf(User user, params Claim[] more)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Email, user.Email), .. more];
        if (user.SessionStamp is { } stamp) claims.Add(new Claim(Stamp, stamp.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }
}
