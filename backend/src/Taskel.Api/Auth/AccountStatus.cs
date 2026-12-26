using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Auth;

/// <summary>
/// Whether an account, or a session of it, may still be used. Checked on every request made with a session or an API
/// token, so someone who left is out at once; the answer is kept for a few seconds per account, and dropped when the
/// account changes.
/// </summary>
public class AccountStatus
{
    private static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(30);
    private const int MaxKnownSessions = 10_000;
    private readonly ConcurrentDictionary<Guid, Known> _known = new();

    private readonly ConcurrentDictionary<Guid, DateTime> _openSessions = new();

    private sealed record Known(bool Active, Guid? Stamp, DateTime CheckedAt);

    /// <summary>The account exists and its person has not left the organization.</summary>
    public async Task<bool> IsActiveAsync(TaskelDbContext db, Guid userId, CancellationToken ct) =>
        (await GetAsync(db, userId, ct)).Active;

    /// <summary>
    /// The account is active and the session was opened since its sessions were last ended
    /// (<see cref="User.SessionStamp"/>).
    /// </summary>
    public async Task<bool> IsSessionValidAsync(TaskelDbContext db, ClaimsPrincipal session, CancellationToken ct)
    {
        // Without an id it is not a session of an account; the endpoints refuse it themselves.
        if (!Guid.TryParse(session.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return true;
        var stamp = Guid.TryParse(session.FindFirst(SessionClaims.Stamp)?.Value, out var given) ? given : (Guid?)null;
        var known = await GetAsync(db, userId, ct);
        if (known.Active && known.Stamp != stamp)
        {
            // Either an old session, or a new one opened through another server, which this one has not heard of yet.
            known = await ReadAsync(db, userId, ct);
        }
        return known.Active && known.Stamp == stamp
            // One opened before sessions had an id could not be ended: signing in again gives it one.
            && Guid.TryParse(session.FindFirst(SessionClaims.Id)?.Value, out var id) && await IsOpenAsync(db, id, ct);
    }

    /// <summary>Nobody signed out of this session. Another server may take <see cref="KeptFor"/> to hear that someone did.</summary>
    private async Task<bool> IsOpenAsync(TaskelDbContext db, Guid id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (_openSessions.TryGetValue(id, out var checkedAt) && now - checkedAt < KeptFor) return true;
        if (await db.EndedSessions.AnyAsync(s => s.Id == id, ct))
        {
            _openSessions.TryRemove(id, out _);
            return false;
        }
        if (_openSessions.Count > MaxKnownSessions)
        {
            foreach (var (old, at) in _openSessions)
                if (now - at >= KeptFor) _openSessions.TryRemove(old, out _);
        }
        _openSessions[id] = now;
        return true;
    }

    /// <summary>Ends a session, for every copy of its cookie. Saves.</summary>
    public async Task EndSessionAsync(TaskelDbContext db, ClaimsPrincipal session, CancellationToken ct)
    {
        if (!Guid.TryParse(session.FindFirst(SessionClaims.Id)?.Value, out var id)) return;
        var until = DateTime.UtcNow + EndedSession.KeptFor;
        // Signing out twice at once ends it once.
        await db.Database.ExecuteSqlAsync(
            $"""INSERT INTO ended_sessions ("Id", "ForgetAt") VALUES ({id}, {until}) ON CONFLICT DO NOTHING""", ct);
        _openSessions.TryRemove(id, out _);
    }

    /// <summary>The account changed: ask the database next time.</summary>
    public void Forget(Guid userId) => _known.TryRemove(userId, out _);

    private async Task<Known> GetAsync(TaskelDbContext db, Guid userId, CancellationToken ct) =>
        _known.TryGetValue(userId, out var known) && DateTime.UtcNow - known.CheckedAt < KeptFor ? known : await ReadAsync(db, userId, ct);

    private async Task<Known> ReadAsync(TaskelDbContext db, Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var account = await db.Users.Where(u => u.Id == userId).Select(u => new { u.LeftAt, u.SessionStamp }).FirstOrDefaultAsync(ct);
        return _known[userId] = new Known(account is { LeftAt: null }, account?.SessionStamp, now);
    }
}
