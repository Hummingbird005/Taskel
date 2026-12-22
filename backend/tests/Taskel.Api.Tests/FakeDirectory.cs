using System.Collections.Concurrent;
using Taskel.Api.Directory;

namespace Taskel.Api.Tests;

/// <summary>Stands in for Active Directory: accounts are registered by the tests that need them.</summary>
public class FakeDirectory : IDirectoryAuthenticator, IDirectorySource
{
    private readonly ConcurrentDictionary<string, (string Password, DirectoryUser User)> _accounts = new();

    public bool Unavailable { get; set; }

    // How the sync sees accounts other than active ones, by user name; and accounts removed from the directory.
    private readonly ConcurrentDictionary<string, DirectoryAccountState> _states = new();
    private readonly ConcurrentDictionary<string, bool> _removed = new();

    /// <summary>The settings the last sync read the directory with.</summary>
    public DirectoryOptions? LastSyncedWith { get; private set; }

    /// <summary>The directory sync reads nothing, as with a wrong place to look for users.</summary>
    public bool Empty { get; set; }

    public void SetState(string username, DirectoryAccountState state) => _states[username] = state;
    public void Remove(string username) => _removed[username] = true;
    public void Restore(string username)
    {
        _removed.TryRemove(username, out _);
        _states.TryRemove(username, out _);
    }

    public Task<IReadOnlyList<DirectoryAccount>> ReadAccountsAsync(DirectoryOptions directory, CancellationToken ct = default)
    {
        LastSyncedWith = directory;
        if (Unavailable) throw new DirectoryUnavailableException("down");
        if (Empty) return Task.FromResult<IReadOnlyList<DirectoryAccount>>([]);
        IReadOnlyList<DirectoryAccount> accounts = _accounts
            .Where(a => !_removed.ContainsKey(a.Key))
            .Select(a => new DirectoryAccount(a.Value.User.DirectoryId, _states.GetValueOrDefault(a.Key, DirectoryAccountState.Active), a.Value.User))
            .ToList();
        return Task.FromResult(accounts);
    }

    public DirectoryUser AddAccount(string username, string password, string? email = null, string? displayName = null,
        string? department = null, bool? isManager = null, bool? isAdmin = null, params string[] groups)
    {
        var user = new DirectoryUser(
            Guid.NewGuid().ToString(), email ?? $"{username}@corp.example.com", displayName, department, isManager, isAdmin,
            groups.Select(name => new DirectoryGroup($"CN={name},OU=Groups,DC=corp,DC=example,DC=com", name)).ToList());
        _accounts[username] = (password, user);
        return user;
    }

    public void Replace(string username, string password, DirectoryUser user) => _accounts[username] = (password, user);

    /// <summary>The settings the last test sign-in was made with.</summary>
    public DirectoryOptions? LastTestedWith { get; private set; }

    public Task<DirectoryUser?> AuthenticateAsync(DirectoryOptions directory, string username, string password, CancellationToken ct = default)
    {
        LastTestedWith = directory;
        return AuthenticateAsync(username, password, ct);
    }

    public Task<DirectoryUser?> AuthenticateAsync(string username, string password, CancellationToken ct = default)
    {
        if (Unavailable) throw new DirectoryUnavailableException("down");
        // As a directory would: a removed or disabled account cannot bind, one out of the required group is refused.
        if (_removed.ContainsKey(username) || _states.ContainsKey(username)) return Task.FromResult<DirectoryUser?>(null);
        return Task.FromResult(
            _accounts.TryGetValue(username, out var account) && account.Password == password ? account.User : null);
    }
}
