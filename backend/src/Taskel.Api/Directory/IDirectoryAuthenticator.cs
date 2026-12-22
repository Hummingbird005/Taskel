namespace Taskel.Api.Directory;

/// <summary>A directory account that proved its password.</summary>
/// <param name="DirectoryId">The account's objectGUID: stable across renames and email changes.</param>
/// <param name="Department">The user's department in the directory, when it has one.</param>
/// <param name="IsManager">Membership of the configured manager group; null when no group is configured.</param>
/// <param name="Groups">The groups the user is a direct member of; null when groups are not brought into Taskel.</param>
/// <param name="IsAdmin">Membership of the configured administrator group; null when no group is configured.</param>
public record DirectoryUser(
    string DirectoryId,
    string Email,
    string? DisplayName,
    string? Department = null,
    bool? IsManager = null,
    bool? IsAdmin = null,
    IReadOnlyList<DirectoryGroup>? Groups = null);

/// <summary>A directory group a user belongs to, which tasks can be given to in Taskel.</summary>
public record DirectoryGroup(string Dn, string Name);

public interface IDirectoryAuthenticator
{
    /// <summary>
    /// Checks a user name and password against the directory.
    /// Returns null when they are wrong, or when the account may not use Taskel.
    /// </summary>
    /// <exception cref="DirectoryUnavailableException">The directory could not be reached or is misconfigured.</exception>
    Task<DirectoryUser?> AuthenticateAsync(string username, string password, CancellationToken ct = default);

    /// <summary>The same check against the given settings instead of the saved ones, to try them before saving.</summary>
    /// <exception cref="DirectoryUnavailableException">The directory could not be reached or is misconfigured.</exception>
    Task<DirectoryUser?> AuthenticateAsync(DirectoryOptions directory, string username, string password, CancellationToken ct = default);
}

/// <summary>Why a directory account may not use Taskel, as the sync sees it.</summary>
public enum DirectoryAccountState
{
    /// <summary>The account can sign in.</summary>
    Active,
    /// <summary>Disabled in the directory.</summary>
    Disabled,
    /// <summary>Not a member of the group required to sign in.</summary>
    NotInRequiredGroup,
    /// <summary>No usable email address: left as it is in Taskel.</summary>
    Unusable
}

/// <summary>A directory account read by the sync.</summary>
/// <param name="User">What Taskel takes from it; null only when <paramref name="State"/> is <see cref="DirectoryAccountState.Unusable"/>.</param>
public record DirectoryAccount(string DirectoryId, DirectoryAccountState State, DirectoryUser? User);

/// <summary>Reads every account of the directory with the service account, for the sync.</summary>
public interface IDirectorySource
{
    /// <exception cref="DirectoryUnavailableException">The directory could not be reached, refused the service account, or is misconfigured.</exception>
    Task<IReadOnlyList<DirectoryAccount>> ReadAccountsAsync(DirectoryOptions directory, CancellationToken ct = default);
}

public class DirectoryUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
