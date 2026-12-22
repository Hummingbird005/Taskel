using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;

namespace Taskel.Api.Auth;

/// <summary>
/// Whether an account may still be used: it exists and its person has not left the organization. Checked on every
/// request made with a session or an API token, so someone who left is out at once; the answer is kept for a few
/// seconds per account, and dropped when an administrator changes it.
/// </summary>
public class AccountStatus
{
    private static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<Guid, (bool Active, DateTime CheckedAt)> _known = new();

    public async Task<bool> IsActiveAsync(TaskelDbContext db, Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (_known.TryGetValue(userId, out var known) && now - known.CheckedAt < KeptFor) return known.Active;
        var active = await db.Users.AnyAsync(u => u.Id == userId && u.LeftAt == null, ct);
        _known[userId] = (active, now);
        return active;
    }

    /// <summary>The account changed: ask the database next time.</summary>
    public void Forget(Guid userId) => _known.TryRemove(userId, out _);
}
