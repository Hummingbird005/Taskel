using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;
using Taskel.Api.Directory;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

public enum UserRole
{
    User = 0,
    /// <summary>Sees the workload and tasks of the people in their own department.</summary>
    Manager = 1,
    /// <summary>
    /// What an administrator (<see cref="User.IsAdmin"/>) acts as: sees every department. Never an account's own
    /// <see cref="User.Role"/>, which says only what they do in their department.
    /// </summary>
    Admin = 2
}

public class User
{
    public const int MaxDepartmentLength = 100;

    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Stored trimmed and lower-cased; unique.</summary>
    public string Email { get; set; } = string.Empty;
    /// <summary>Empty for directory accounts, which have no local password.</summary>
    public string PasswordHash { get; set; } = string.Empty;
    /// <summary>Name shown to other users; taken from the directory. Falls back to the email.</summary>
    public string? DisplayName { get; set; }
    /// <summary>
    /// The name and the email, lower-cased and without diacritics, for searching people. Computed and stored by
    /// PostgreSQL (see <c>TaskelDbContext</c>); never set in code.
    /// </summary>
    public string SearchText { get; private set; } = string.Empty;
    /// <summary>The account's objectGUID in Active Directory. Null for local accounts.</summary>
    public string? DirectoryId { get; set; }
    /// <summary>The account's id (<c>sub</c>) in Keycloak. Null for local and directory accounts.</summary>
    public string? KeycloakSubject { get; set; }

    /// <summary>True for accounts that sign in somewhere else (Active Directory or Keycloak) and have no local password.</summary>
    public bool IsExternal => DirectoryId is not null || KeycloakSubject is not null;
    public UserRole Role { get; set; } = UserRole.User;
    /// <summary>The department the user belongs to. A manager sees the people who share theirs.</summary>
    public string? Department { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// When the person left the organization; null while they are in it. A person who left cannot sign in in any way,
    /// is not offered when choosing people, and is shown as "(plecat)". An administrator can bring them back.
    /// </summary>
    public DateTime? LeftAt { get; set; }

    /// <summary>
    /// The directory sync marked them as having left (the account was removed or disabled there, or left the required
    /// group). Such an account comes back by itself when the directory allows it again; one an administrator marked
    /// does not.
    /// </summary>
    public bool LeftByDirectory { get; set; }

    /// <summary>
    /// Has the administration: accounts, settings, the audit log. Apart from <see cref="Role"/>, so an administrator may
    /// also manage their department. Those named in the configuration have it without this (see <c>AuthOptions</c>).
    /// </summary>
    public bool IsAdmin { get; set; }

    /// <summary>
    /// The <b>Proiecte</b> role, given on top of the others: the person may create projects. Managers and
    /// administrators have it anyway (see <see cref="ProjectRoles"/>).
    /// </summary>
    public bool CanManageProjects { get; set; }

    /// <summary>Ids of the dashboard widgets the user shows, in order. Null means the default layout.</summary>
    public List<string>? DashboardWidgets { get; set; }
    /// <summary>Whether Taskel emails this user when a task reaches them.</summary>
    public bool EmailNotifications { get; set; } = true;
    /// <summary>Whether to show the overdue / due-today reminder when the user opens the app.</summary>
    public bool ShowDueAlert { get; set; } = true;
    /// <summary>The first and the last day of the person's leave, both included, in Romania's calendar; null when none was set.</summary>
    public DateOnly? AwayFrom { get; set; }
    public DateOnly? AwayUntil { get; set; }
    /// <summary>Who gets the tasks given to this person while they are on leave (see <c>Absences</c>); null when nobody does.</summary>
    public Guid? SubstituteId { get; set; }
    public User? Substitute { get; set; }
    /// <summary>
    /// When the latest leave was set. Once it is over or ended, the tasks that reached the substitute since then are the
    /// person's summary on return, until they have seen it (null).
    /// </summary>
    public DateTime? AwaySetAt { get; set; }

    /// <summary>
    /// Since when the inbox tracks what the user read: activity before it counts as read. Accounts that existed before
    /// the inbox start from the moment it was added, so their old tasks do not all show as unread.
    /// </summary>
    public DateTime InboxSince { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// A session is valid only while it carries this value: a new one ends every session opened before. Null until that
    /// happens the first time.
    /// </summary>
    public Guid? SessionStamp { get; set; }
}

public record RegisterRequest(
    [Required, StringLength(StrictEmailAttribute.MaxLength), StrictEmail] string Email,
    [Required, StringLength(128, MinimumLength = 8)] string Password,
    [StringLength(AuthOptions.MaxSetupCodeLength)] string? SetupCode = null);

public record LoginRequest(
    [Required, StringLength(StrictEmailAttribute.MaxLength), SafeText] string Email,
    [Required, StringLength(128)] string Password);

/// <summary>Sign-in with a domain account: <c>user</c>, <c>DOMAIN\user</c> or <c>user@domain</c>.</summary>
public record DirectoryLoginRequest(
    [Required, StringLength(128), SafeText] string Username,
    [Required, StringLength(256)] string Password);

public record UserResponse(
    Guid Id,
    string Email,
    string? DisplayName = null,
    bool IsDirectoryAccount = false,
    UserRole Role = UserRole.User,
    string? Department = null,
    bool IsKeycloakAccount = false,
    bool CanCreateProjects = false,
    bool IsAdmin = false)
{
    /// <param name="role">What the user acts as (<see cref="AuthOptions.EffectiveRole"/>): an administrator may be named in the configuration.</param>
    public static UserResponse From(User user, UserRole role) =>
        new(user.Id, user.Email, user.DisplayName ?? user.Email, user.DirectoryId is not null, user.Role, user.Department,
            user.KeycloakSubject is not null, ProjectRoles.CanCreate(user, role), role == UserRole.Admin);
}

/// <summary>An account as the administrator sees it.</summary>
/// <param name="IsAdmin">An administrator, whatever their role.</param>
/// <param name="AdminIsFixed">True when they are an administrator by the server's configuration, which cannot be changed here.</param>
/// <param name="CanManageProjects">The <b>Proiecte</b> role as given to the account (managers and administrators have it anyway).</param>
public record AdminUserResponse(
    Guid Id, string Email, string DisplayName, UserRole Role, bool IsAdmin, string? Department, bool IsDirectoryAccount, bool AdminIsFixed,
    bool IsKeycloakAccount = false, DateTime? LeftAt = null, bool CanManageProjects = false);

/// <remarks>
/// The role must be sent: left out, it would read as <see cref="UserRole.User"/> and demote the account.
/// </remarks>
/// <param name="Role">User or manager.</param>
/// <param name="CanManageProjects">The <b>Proiecte</b> role; left out, it stays as it is.</param>
/// <param name="IsAdmin">Whether they are an administrator; left out, it stays as it is.</param>
public record UpdateUserRequest(
    [property: JsonRequired][EnumDataType(typeof(UserRole))] UserRole Role,
    [StringLength(User.MaxDepartmentLength), SafeText] string? Department,
    bool? CanManageProjects = null,
    bool? IsAdmin = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        // Also what an interface opened before the change would send.
        if (Role == UserRole.Admin) yield return new ValidationResult("An administrator is set with isAdmin, not as a role.", [nameof(Role)]);
    }
}

/// <summary>What the sign-in screen should offer.</summary>
/// <param name="Keycloak">Whether the "sign in with Keycloak" button is offered.</param>
/// <param name="KeycloakName">The text on that button, e.g. the company's single sign-on name.</param>
/// <param name="AdminSetup">Whether an administrator named in the configuration can create their account with the setup code.</param>
public record AuthOptionsResponse(
    bool LocalRegistration, bool ActiveDirectory, string? ActiveDirectoryDomain, bool Keycloak = false, string? KeycloakName = null,
    bool AdminSetup = false);

/// <param name="LogoutUrl">Where to send the browser to end the Keycloak session too; null for other accounts.</param>
public record LogoutResponse(string? LogoutUrl);

/// <param name="EmailOnNewTask">Whether the user wants an email when a task reaches them.</param>
/// <param name="Address">Where those emails go: the account's address.</param>
/// <param name="Available">Whether the server can send them at all (SMTP configured, notifications not switched off).</param>
public record NotificationSettingsResponse(bool EmailOnNewTask, string Address, bool Available);

public record UpdateNotificationSettingsRequest([property: JsonRequired] bool EmailOnNewTask);
