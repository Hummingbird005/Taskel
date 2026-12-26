using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Taskel.Api.Directory;

namespace Taskel.Api.Auth;

/// <summary>
/// Slows down guessing the password of one local account from many addresses, which the limit per address does not see.
/// After <see cref="AuthOptions.FailedAttemptsPerAccount"/> wrong passwords, the account's password is not checked until
/// <see cref="Window"/> has passed since the first of them; whoever is signed in stays signed in.
/// </summary>
/// <remarks>
/// Kept in memory, on each server. An address without an account is counted too, so that the refusal does not tell which
/// addresses have one.
/// </remarks>
public class SignInGuard(IOptions<AuthOptions> options, TimeProvider clock)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int MaxKnown = 10_000;
    private readonly ConcurrentDictionary<string, Attempts> _known = new();

    private sealed record Attempts(int Count, DateTimeOffset Since);

    /// <summary>
    /// Counts an attempt before its password is checked, so that attempts made at the same time count as well. False when
    /// there were too many: the password must not be checked.
    /// </summary>
    public bool TryBegin(string email)
    {
        var now = clock.GetUtcNow();
        if (_known.Count > MaxKnown)
        {
            foreach (var (old, attempts) in _known)
                if (now - attempts.Since >= Window) _known.TryRemove(old, out _);
        }
        var limit = Math.Max(1, options.Value.FailedAttemptsPerAccount);
        var mine = _known.AddOrUpdate(email, _ => new Attempts(1, now), (_, had) =>
            now - had.Since >= Window ? new Attempts(1, now) : had with { Count = Math.Min(had.Count + 1, limit + 1) });
        return mine.Count <= limit;
    }

    /// <summary>The password was right: earlier mistakes no longer count.</summary>
    public void Succeeded(string email) => _known.TryRemove(email, out _);
}
