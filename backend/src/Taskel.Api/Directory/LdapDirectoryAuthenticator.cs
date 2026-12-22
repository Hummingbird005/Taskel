using Novell.Directory.Ldap;
using Novell.Directory.Ldap.Controls;
using Taskel.Api.Integrations;
using Taskel.Api.Validation;

namespace Taskel.Api.Directory;

/// <summary>
/// Signs users in against Active Directory over LDAP. It binds as the user themselves
/// (user@domain plus their password), so no service account is needed, then reads the
/// user's own entry for the email, display name and objectGUID. The sync (<see cref="IDirectorySource"/>)
/// binds with the configured service account and reads every account, a page at a time.
/// </summary>
public class LdapDirectoryAuthenticator(IntegrationSettings settings, ILogger<LdapDirectoryAuthenticator> logger)
    : IDirectoryAuthenticator, IDirectorySource
{
    private static readonly string[] BaseAttributes = ["objectGUID", "mail", "userPrincipalName", "displayName", "memberOf"];
    private const string AllUsersFilter = "(&(objectCategory=person)(objectClass=user))";
    private const int PageSize = 500;
    /// <summary>The userAccountControl flag of a disabled account.</summary>
    private const int AccountDisabled = 0x2;

    public Task<DirectoryUser?> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
        AuthenticateAsync(settings.Directory, username, password, ct);

    public async Task<DirectoryUser?> AuthenticateAsync(
        DirectoryOptions directory, string username, string password, CancellationToken ct = default)
    {
        if (!directory.IsUsable) throw new DirectoryUnavailableException("Active Directory sign-in is not configured.");

        // An empty password makes an LDAP server treat the bind as anonymous and report success.
        if (string.IsNullOrEmpty(password)) return null;
        if (!DirectoryNames.TryParse(username, directory.Domain!, out var login)) return null;

        return await WithConnectionAsync(directory, TimeSpan.FromSeconds(Math.Clamp(directory.TimeoutSeconds, 1, 60)), async (connection, token) =>
        {
            try
            {
                await connection.BindAsync(login.UserPrincipalName, password, token);
            }
            catch (LdapException ex) when (ex.ResultCode == LdapException.InvalidCredentials)
            {
                return null;
            }

            var entry = await FindOwnEntryAsync(connection, directory, login, token);
            if (entry is null) return null;
            var (state, user) = Read(entry, directory, login.UserPrincipalName, login.UserPrincipalName);
            if (state == DirectoryAccountState.NotInRequiredGroup)
                logger.LogWarning("{User} signed in to the directory but is not in the required group", login.UserPrincipalName);
            return state == DirectoryAccountState.Active ? user : null;
        }, ct);
    }

    public async Task<IReadOnlyList<DirectoryAccount>> ReadAccountsAsync(DirectoryOptions directory, CancellationToken ct = default)
    {
        if (!directory.CanSync) throw new DirectoryUnavailableException("The directory sync has no service account.");
        if (!DirectoryNames.TryParse(directory.SyncUsername!, directory.Domain!, out var service))
            throw new DirectoryUnavailableException("The service account's name is not valid.");

        // Reading a large directory takes longer than a sign-in.
        var timeout = TimeSpan.FromSeconds(Math.Clamp(directory.TimeoutSeconds * 60, 60, 1800));
        return await WithConnectionAsync(directory, timeout, async (connection, token) =>
        {
            try
            {
                await connection.BindAsync(service.UserPrincipalName, directory.SyncPassword, token);
            }
            catch (LdapException ex) when (ex.ResultCode == LdapException.InvalidCredentials)
            {
                throw new DirectoryUnavailableException("The directory refused the service account's name or password.", ex);
            }

            string[] attributes = DepartmentAttributeOf(directory) is { } department
                ? [.. BaseAttributes, "userAccountControl", department]
                : [.. BaseAttributes, "userAccountControl"];
            var accounts = new List<DirectoryAccount>();
            byte[] cookie = [];
            do
            {
                var constraints = connection.SearchConstraints;
                constraints.SetControls(new SimplePagedResultsControl(PageSize, cookie));
                var results = await connection.SearchAsync(
                    directory.BaseDn, LdapConnection.ScopeSub, AllUsersFilter, attributes, false, constraints, token);
                while (await results.HasMoreAsync(token))
                {
                    LdapEntry entry;
                    try
                    {
                        entry = await results.NextAsync(token);
                    }
                    catch (LdapReferralException)
                    {
                        continue; // Referrals to other partitions are not followed.
                    }
                    var (state, user) = Read(entry, directory, entry.Dn, null);
                    if (user is not null || state == DirectoryAccountState.Unusable)
                    {
                        var id = user?.DirectoryId ?? GuidOf(entry);
                        if (id is not null) accounts.Add(new DirectoryAccount(id, state, user));
                    }
                }
                cookie = results.ResponseControls?.OfType<SimplePagedResultsControl>().FirstOrDefault()?.Cookie ?? [];
            } while (cookie.Length > 0);
            return (IReadOnlyList<DirectoryAccount>)accounts;
        }, ct);
    }

    /// <summary>Connects as the settings say and runs <paramref name="work"/>, turning failures into <see cref="DirectoryUnavailableException"/>.</summary>
    private async Task<T> WithConnectionAsync<T>(
        DirectoryOptions directory, TimeSpan limit, Func<LdapConnection, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);

        try
        {
            var connectionOptions = new LdapConnectionOptions();
            if (directory.Security == DirectorySecurity.Ldaps) connectionOptions.UseSsl();

            using var connection = new LdapConnection(connectionOptions);
            await connection.ConnectAsync(directory.Host, directory.Port, timeout.Token);
            if (directory.Security == DirectorySecurity.StartTls) await connection.StartTlsAsync(timeout.Token);
            return await work(connection, timeout.Token);
        }
        catch (DirectoryUnavailableException)
        {
            throw;
        }
        catch (LdapException ex)
        {
            logger.LogError(ex, "Active Directory request to {Host}:{Port} failed", directory.Host, directory.Port);
            throw new DirectoryUnavailableException("Active Directory could not be reached.", ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Active Directory request to {Host}:{Port} timed out", directory.Host, directory.Port);
            throw new DirectoryUnavailableException("Active Directory did not answer in time.", ex);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException
                                       or System.Security.Authentication.AuthenticationException)
        {
            logger.LogError(ex, "Connecting to Active Directory at {Host}:{Port} failed", directory.Host, directory.Port);
            throw new DirectoryUnavailableException("Active Directory could not be reached.", ex);
        }
    }

    private static async Task<LdapEntry?> FindOwnEntryAsync(
        LdapConnection connection, DirectoryOptions directory, DirectoryLogin login, CancellationToken ct)
    {
        var filter = "(&(objectCategory=person)(objectClass=user)(|"
                     + $"(userPrincipalName={DirectoryNames.EscapeFilterValue(login.UserPrincipalName)})"
                     + $"(sAMAccountName={DirectoryNames.EscapeFilterValue(login.AccountName)})))";

        string[] attributes = DepartmentAttributeOf(directory) is { } department
            ? [.. BaseAttributes, department]
            : BaseAttributes;
        var results = await connection.SearchAsync(directory.BaseDn, LdapConnection.ScopeSub, filter, attributes, false, ct);
        LdapEntry? found = null;
        while (await results.HasMoreAsync(ct))
        {
            LdapEntry entry;
            try
            {
                entry = await results.NextAsync(ct);
            }
            catch (LdapReferralException)
            {
                continue; // Referrals to other partitions are not followed.
            }
            if (found is not null) return null; // Ambiguous: refuse rather than pick one.
            found = entry;
        }
        return found;
    }

    /// <summary>What an entry says: whether it may use Taskel, and what Taskel takes from it.</summary>
    /// <param name="name">How the account is named in the logs.</param>
    /// <param name="fallbackEmail">The address to use when the entry has none (the name the user signed in with).</param>
    private (DirectoryAccountState State, DirectoryUser? User) Read(
        LdapEntry entry, DirectoryOptions directory, string name, string? fallbackEmail)
    {
        var groups = entry.GetOrDefault("memberOf", null)?.StringValueArray ?? [];
        bool? MemberOf(string? groupDn) => string.IsNullOrWhiteSpace(groupDn)
            ? null
            : groups.Any(group => string.Equals(group, groupDn.Trim(), StringComparison.OrdinalIgnoreCase));

        var id = GuidOf(entry);
        if (id is null)
        {
            logger.LogError("The directory entry for {User} has no objectGUID", name);
            return (DirectoryAccountState.Unusable, null);
        }

        var email = FirstValidEmail(
            entry.GetOrDefault("mail", null)?.StringValue,
            entry.GetOrDefault("userPrincipalName", null)?.StringValue,
            fallbackEmail);
        if (email is null)
        {
            logger.LogWarning("{User} has no usable email address in the directory", name);
            return (DirectoryAccountState.Unusable, null);
        }

        var displayName = SafeText.Clean(entry.GetOrDefault("displayName", null)?.StringValue, multiline: false).Trim();
        var department = DepartmentAttributeOf(directory) is { } attribute
            ? SafeText.Clean(entry.GetOrDefault(attribute, null)?.StringValue, multiline: false).Trim()
            : string.Empty;
        var user = new DirectoryUser(
            id,
            email,
            displayName.Length is > 0 and <= 256 ? displayName : null,
            department.Length is > 0 and <= Models.User.MaxDepartmentLength ? department : null,
            MemberOf(directory.ManagerGroupDn),
            MemberOf(directory.AdminGroupDn),
            directory.SyncGroups ? DirectoryNames.TaskGroups(groups, directory.GroupsBaseDn) : null);

        var control = entry.GetOrDefault("userAccountControl", null)?.StringValue;
        if (int.TryParse(control, out var flags) && (flags & AccountDisabled) != 0) return (DirectoryAccountState.Disabled, user);
        if (!string.IsNullOrWhiteSpace(directory.RequiredGroupDn) && MemberOf(directory.RequiredGroupDn) != true)
            return (DirectoryAccountState.NotInRequiredGroup, user);
        return (DirectoryAccountState.Active, user);
    }

    private static string? GuidOf(LdapEntry entry) =>
        entry.GetOrDefault("objectGUID", null)?.ByteValue is { Length: 16 } bytes ? new Guid(bytes).ToString() : null;

    /// <summary>The department attribute to read, or null when it is not a plain attribute name.</summary>
    private static string? DepartmentAttributeOf(DirectoryOptions directory)
    {
        var name = directory.DepartmentAttribute?.Trim();
        return !string.IsNullOrEmpty(name) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? name : null;
    }

    private static string? FirstValidEmail(params string?[] candidates) =>
        candidates
            .Select(candidate => candidate?.Trim().ToLowerInvariant())
            .FirstOrDefault(StrictEmailAttribute.IsValidAddress);
}
