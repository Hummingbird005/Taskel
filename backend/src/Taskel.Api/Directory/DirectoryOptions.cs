using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Taskel.Api.Models;

namespace Taskel.Api.Directory;

public enum DirectorySecurity
{
    /// <summary>LDAP over TLS from the start (port 636). The default.</summary>
    Ldaps,
    /// <summary>Plain connection upgraded with StartTLS (port 389).</summary>
    StartTls,
    /// <summary>No encryption: passwords cross the network in clear text. Test environments only.</summary>
    None
}

/// <summary>Bound from the <c>ActiveDirectory</c> configuration section.</summary>
public class DirectoryOptions
{
    public const string Section = "ActiveDirectory";

    public bool Enabled { get; set; }
    /// <summary>A domain controller, or the domain name itself (which resolves to one).</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = 636;
    public DirectorySecurity Security { get; set; } = DirectorySecurity.Ldaps;
    /// <summary>DNS name of the domain, e.g. <c>corp.example.com</c>. Completes a bare user name into user@domain.</summary>
    public string? Domain { get; set; }
    /// <summary>Where to look for users, e.g. <c>DC=corp,DC=example,DC=com</c>.</summary>
    public string? BaseDn { get; set; }
    /// <summary>When set, only direct members of this group (by distinguished name) may sign in.</summary>
    public string? RequiredGroupDn { get; set; }
    /// <summary>The attribute holding a user's department. Read at every sign-in when the user has one.</summary>
    public string DepartmentAttribute { get; set; } = "department";
    /// <summary>When set, direct members of this group are managers in Taskel, and others are not.</summary>
    public string? ManagerGroupDn { get; set; }
    /// <summary>When set, direct members of this group are administrators in Taskel, and others are not.</summary>
    public string? AdminGroupDn { get; set; }
    /// <summary>
    /// Whether the groups a user belongs to become groups in Taskel that tasks can be given to.
    /// They are learned at sign-in, so a group shows the members who have signed in to Taskel.
    /// </summary>
    public bool SyncGroups { get; set; } = true;
    /// <summary>When set, only groups under this container (e.g. <c>OU=Teams,DC=corp,DC=example,DC=com</c>) are brought in.</summary>
    public string? GroupsBaseDn { get; set; }
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Whether Taskel compares its accounts with the directory on its own, every <see cref="SyncIntervalHours"/>.</summary>
    public bool SyncEnabled { get; set; }
    /// <summary>
    /// A service account that may read the directory (a plain domain user is enough), for the sync. Sign-in needs none.
    /// </summary>
    public string? SyncUsername { get; set; }
    /// <summary>Its password; saved encrypted in the database when set in the interface.</summary>
    public string? SyncPassword { get; set; }
    public int SyncIntervalHours { get; set; } = 6;
    /// <summary>
    /// The safety limit: a run that would move or deactivate more than this share of the directory accounts (and more
    /// than <see cref="SyncMinimumLimit"/>) changes nothing and waits for an administrator.
    /// </summary>
    public int SyncMaxChangesPercent { get; set; } = 10;

    /// <summary>Below this many moves and departures a run always goes ahead, whatever the share.</summary>
    public const int SyncMinimumLimit = 3;

    [JsonIgnore]
    public bool IsUsable =>
        Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Domain) && !string.IsNullOrWhiteSpace(BaseDn);

    /// <summary>Sign-in is set up and there is a service account to read the directory with.</summary>
    [JsonIgnore]
    public bool CanSync => IsUsable && !string.IsNullOrWhiteSpace(SyncUsername) && !string.IsNullOrEmpty(SyncPassword);
}

/// <summary>Bound from the <c>Auth</c> configuration section.</summary>
public class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>
    /// Whether anyone can create a local (email + password) account. Off unless asked for (on in Development): the
    /// addresses are not verified.
    /// </summary>
    public bool AllowLocalRegistration { get; set; }

    public const int MinSetupCodeLength = 12;
    public const int MaxSetupCodeLength = 256;
    /// <summary>
    /// The code with which the administrators named in <see cref="AdminEmails"/> create their local account, also while
    /// registration is off. Without it nobody can register one of those addresses, as whoever did would be an administrator.
    /// </summary>
    public string? SetupCode { get; set; }
    public bool HasSetupCode => SetupCode?.Trim().Length is >= MinSetupCodeLength and <= MaxSetupCodeLength;

    /// <summary>Whether this is the setup code. Takes the same time wherever the two differ.</summary>
    public bool IsSetupCode(string? code) =>
        HasSetupCode && code is not null && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim())), SHA256.HashData(Encoding.UTF8.GetBytes(SetupCode!.Trim())));

    /// <summary>Sign-in attempts allowed per minute from one address, to slow password guessing and protect AD lockout.</summary>
    public int LoginAttemptsPerMinute { get; set; } = 10;
    /// <summary>Wrong passwords allowed for one local account in a quarter of an hour, from any address (<see cref="Auth.SignInGuard"/>).</summary>
    public int FailedAttemptsPerAccount { get; set; } = 10;
    /// <summary>
    /// Accounts with these email addresses are always administrators. This is how the first
    /// administrator is named; they can then give roles to others from the interface.
    /// </summary>
    public string[] AdminEmails { get; set; } = [];

    /// <summary>Whether someone has the administration: made an administrator in the interface, or named in the configuration.</summary>
    public bool IsAdmin(User user) => user.IsAdmin || IsConfiguredAdmin(user);

    public bool IsConfiguredAdmin(User user) => IsAdminEmail(user.Email);

    public bool IsAdminEmail(string address) =>
        AdminEmails.Any(email => string.Equals(email?.Trim(), address, StringComparison.OrdinalIgnoreCase));
}
