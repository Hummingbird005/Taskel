using System.ComponentModel.DataAnnotations;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

/// <summary>
/// A personal access token for clients that cannot use the browser session (e.g. the Outlook macro).
/// Only a SHA-256 hash of the token is stored; the token itself is shown once, at creation.
/// </summary>
public class ApiToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    /// <summary>From then on it is refused, until its owner extends it (<see cref="Auth.TokenLifetime"/>); null: never.</summary>
    public DateTime? ExpiresAt { get; set; }
    /// <summary>
    /// How many days before <see cref="ExpiresAt"/> the last email about it was (<see cref="Email.TokenNotifier"/>);
    /// null: none since the token was created or extended.
    /// </summary>
    public int? WarnedDays { get; set; }
}

public record CreateApiTokenRequest([Required, StringLength(50, MinimumLength = 1), SafeText] string Name);

public record ApiTokenResponse(Guid Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt, DateTime? ExpiresAt, bool Expired);

/// <summary>What a program may know of the token it uses.</summary>
/// <param name="ExpiresAt">Null when it never expires.</param>
public record CurrentTokenResponse(DateTime? ExpiresAt);

/// <param name="ValidMonths">For how many months a token works; null when tokens never expire.</param>
public record TokenSettingsResponse(int? ValidMonths, int DefaultValidMonths, int MaxValidMonths);

/// <param name="ValidMonths">Required, so that leaving it out is not taken for "never": null must be said.</param>
public record UpdateTokenSettingsRequest(
    [property: System.Text.Json.Serialization.JsonRequired][Range(1, Auth.TokenLifetime.MaxMonths)] int? ValidMonths);

/// <summary>Returned only when a token is created; <see cref="Token"/> cannot be retrieved again.</summary>
public record CreatedApiTokenResponse(Guid Id, string Name, DateTime CreatedAt, DateTime? ExpiresAt, string Token);
