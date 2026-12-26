using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Taskel.Api.Audit;
using Taskel.Api.Auth;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Integrations;
using Taskel.Api.Keycloak;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(
    TaskelDbContext db,
    IPasswordHasher<User> passwordHasher,
    IntegrationSettings settings,
    IOptions<AuthOptions> authOptions,
    SignInGuard guard,
    AccountStatus accounts) : ControllerBase
{
    public const string LoginRateLimit = "login";

    // Verified when the email is unknown, so login takes similar time whether or not the account exists.
    private static readonly User DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, "taskel-dummy-password");

    /// <summary>What the sign-in screen should offer. Public, so it can be read before signing in.</summary>
    [HttpGet("options")]
    public async Task<ActionResult<AuthOptionsResponse>> Options(CancellationToken ct)
    {
        var ad = settings.Directory;
        var keycloak = settings.Keycloak;
        return Ok(new AuthOptionsResponse(authOptions.Value.AllowLocalRegistration, ad.IsUsable, ad.IsUsable ? ad.Domain : null,
            keycloak.IsUsable, keycloak.IsUsable ? keycloak.DisplayName : null, await AdminSetupAsync(ct)));
    }

    /// <summary>Whether an administrator named in the configuration has no account yet and could create it with the setup code.</summary>
    private async Task<bool> AdminSetupAsync(CancellationToken ct)
    {
        if (!authOptions.Value.HasSetupCode) return false;
        var named = authOptions.Value.AdminEmails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(NormalizeEmail).Distinct().ToList();
        return named.Count > 0 && await db.Users.CountAsync(u => named.Contains(u.Email), ct) < named.Count;
    }

    /// <summary>
    /// Starts a Keycloak sign-in: the browser is sent to Keycloak and comes back to
    /// <see cref="KeycloakOptions.CallbackPath"/>, where <see cref="KeycloakOidcEvents"/> opens the session.
    /// </summary>
    [HttpGet("keycloak/login")]
    [EnableRateLimiting(LoginRateLimit)]
    public IActionResult LoginWithKeycloak()
    {
        if (!settings.Keycloak.IsUsable) return NotFound();
        return Challenge(new AuthenticationProperties { RedirectUri = PublicAddress.HomeOf(Request, settings) }, KeycloakOptions.Scheme);
    }

    /// <summary>
    /// Creates a local account and signs in. An address named in <see cref="AuthOptions.AdminEmails"/> needs the setup
    /// code, whether or not registration is open: the account is an administrator's from the start.
    /// </summary>
    [HttpPost("register")]
    [EnableRateLimiting(LoginRateLimit)]
    public async Task<ActionResult<UserResponse>> Register(RegisterRequest request, CancellationToken ct)
    {
        var auth = authOptions.Value;
        var email = NormalizeEmail(request.Email);
        var isAdmin = auth.IsAdminEmail(email);
        var hasCode = auth.IsSetupCode(request.SetupCode);
        if ((request.SetupCode is not null && !hasCode) || (isAdmin && !hasCode && auth.AllowLocalRegistration))
        {
            await RefuseSignInAsync(AuditVia.Local, null, AuditResult.Refused, "setup-code", ct);
            return Problem(statusCode: StatusCodes.Status403Forbidden, type: "setup-code",
                title: "This account needs the setup code from the server's configuration (Auth:SetupCode).");
        }
        if (!auth.AllowLocalRegistration && !(isAdmin && hasCode))
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Creating local accounts is turned off.");

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            return EmailTaken();

        var user = new User { Email = email };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        db.Audit.AddSignIn(AuditVia.Local, user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Lost a race with a concurrent registration for the same email.
            return EmailTaken();
        }

        await SignInAsync(user);
        return Ok(ToResponse(user));
    }

    [HttpPost("login")]
    [EnableRateLimiting(LoginRateLimit)]
    public async Task<ActionResult<UserResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var email = NormalizeEmail(request.Email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

        if (!guard.TryBegin(email))
        {
            await RefuseSignInAsync(AuditVia.Local, user, AuditResult.Refused, "too-many-attempts", ct);
            return Problem(statusCode: StatusCodes.Status429TooManyRequests, type: "account-locked",
                title: $"Too many wrong passwords for this account. Try again in {SignInGuard.Window.TotalMinutes:0} minutes.");
        }

        // Directory accounts have no local password; they sign in through the directory.
        var hasLocalPassword = user is not null && !user.IsExternal && user.PasswordHash.Length > 0;
        var result = hasLocalPassword
            ? passwordHasher.VerifyHashedPassword(user!, user!.PasswordHash, request.Password)
            : passwordHasher.VerifyHashedPassword(DummyUser, DummyHash, request.Password);
        if (!hasLocalPassword || result == PasswordVerificationResult.Failed)
        {
            // The address typed for an unknown account is not recorded: it may be a password in the wrong field.
            await RefuseSignInAsync(AuditVia.Local, user, AuditResult.Failed,
                user is null ? "unknown-account" : hasLocalPassword ? "wrong-password" : "no-local-password", ct);
            return InvalidCredentials("Invalid email or password.");
        }
        guard.Succeeded(email);
        if (user!.LeftAt is not null)
        {
            await RefuseSignInAsync(AuditVia.Local, user, AuditResult.Refused, "account-deactivated", ct);
            return Deactivated();
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user!.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        }
        db.Audit.AddSignIn(AuditVia.Local, user);
        await db.SaveChangesAsync(ct);

        await SignInAsync(user!);
        return Ok(ToResponse(user!));
    }

    /// <summary>Signs in with an Active Directory account. The Taskel account is created on first use.</summary>
    [HttpPost("login/directory")]
    [EnableRateLimiting(LoginRateLimit)]
    public async Task<ActionResult<UserResponse>> LoginWithDirectory(
        DirectoryLoginRequest request,
        [FromServices] IDirectoryAuthenticator directory,
        [FromServices] DirectoryAccounts directoryAccounts,
        CancellationToken ct)
    {
        if (!settings.Directory.IsUsable) return NotFound();

        DirectoryUser? directoryUser;
        try
        {
            directoryUser = await directory.AuthenticateAsync(request.Username, request.Password, ct);
        }
        catch (DirectoryUnavailableException)
        {
            await RefuseSignInAsync(AuditVia.Directory, await KnownDirectoryAccountAsync(request.Username, ct),
                AuditResult.Failed, "directory-unavailable", ct);
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Active Directory is not available right now. Try again later.");
        }
        if (directoryUser is null)
        {
            var known = await KnownDirectoryAccountAsync(request.Username, ct);
            await RefuseSignInAsync(AuditVia.Directory, known, AuditResult.Failed, "wrong-credentials", ct);
            return InvalidCredentials("Invalid user name or password.");
        }

        var user = await directoryAccounts.GetOrCreateAsync(directoryUser, ct);
        if (user is null)
        {
            db.Audit.AddSignIn(AuditVia.Directory, null, AuditResult.Refused, "email-taken", directoryUser.Email);
            await db.SaveChangesAsync(ct);
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Another directory account already uses this email address in Taskel.");
        }
        if (user.LeftAt is not null)
        {
            await RefuseSignInAsync(AuditVia.Directory, user, AuditResult.Refused, "account-deactivated", ct);
            return Deactivated();
        }

        db.Audit.AddSignIn(AuditVia.Directory, user);
        await db.SaveChangesAsync(ct);
        await SignInAsync(user);
        return Ok(ToResponse(user));
    }

    /// <summary>
    /// Ends the Taskel session. For a Keycloak session it also answers with the address that ends
    /// the Keycloak session, for the browser to go to; otherwise signing in again would be silent.
    /// </summary>
    [HttpPost("logout")]
    public async Task<ActionResult<LogoutResponse>> Logout([FromServices] KeycloakLogout keycloakLogout, CancellationToken ct)
    {
        string? logoutUrl = null;
        if (User.FindFirst(KeycloakOidcEvents.ProviderClaim)?.Value == KeycloakOptions.Scheme && settings.Keycloak.IsUsable)
        {
            var idToken = await HttpContext.GetTokenAsync(CookieAuthenticationDefaults.AuthenticationScheme, KeycloakOidcEvents.IdTokenName);
            logoutUrl = await keycloakLogout.AddressAsync(Request, idToken, ct);
        }
        if (User.Identity?.IsAuthenticated == true)
        {
            db.Audit.Add(AuditActions.SignOut);
            await db.SaveChangesAsync(ct);
            await accounts.EndSessionAsync(db, User, ct);
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return logoutUrl is null ? NoContent() : Ok(new LogoutResponse(logoutUrl));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserResponse>> Me(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.LeftAt is not null)
        {
            // The account no longer exists, or its person left; drop the stale session.
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Unauthorized();
        }
        return Ok(ToResponse(user));
    }

    private Task RefuseSignInAsync(string via, User? user, AuditResult result, string reason, CancellationToken ct)
    {
        db.Audit.AddSignIn(via, user, result, reason);
        return db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The account a domain user name most likely means, for the audit log of a sign-in the directory did not accept.
    /// Null when none matches; the name typed is not recorded then.
    /// </summary>
    private async Task<User?> KnownDirectoryAccountAsync(string username, CancellationToken ct)
    {
        if (!DirectoryNames.TryParse(username, settings.Directory.Domain ?? "", out var login)) return null;
        var email = NormalizeEmail(login.UserPrincipalName);
        return await db.Users.FirstOrDefaultAsync(u => u.DirectoryId != null && u.Email == email, ct);
    }

    /// <summary>The person left the organization: the right password is not enough.</summary>
    private ObjectResult Deactivated() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, type: "account-deactivated",
            title: "This account has been deactivated. Ask an administrator if you think it is a mistake.");

    private UserResponse ToResponse(User user) => UserResponse.From(user, authOptions.Value.IsAdmin(user));

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    private ObjectResult EmailTaken() =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "An account with this email already exists.");

    private ObjectResult InvalidCredentials(string title) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: title);

    private Task SignInAsync(User user) =>
        HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            SessionClaims.PrincipalOf(user),
            new AuthenticationProperties { IsPersistent = true });
}
