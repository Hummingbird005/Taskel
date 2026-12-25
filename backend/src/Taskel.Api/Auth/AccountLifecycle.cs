using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Auth;

/// <summary>Someone leaving the organization, or coming back: by an administrator's hand or by the directory sync.</summary>
public class AccountLifecycle(TaskelDbContext db, AccountStatus accounts, DepartmentMoveNotifier notifier)
{
    /// <summary>
    /// Shuts the person out at once and leaves everything they had behind, like a move (<see cref="DepartmentMoves"/>):
    /// their open tasks wait in their department's <b>De realocat</b> list. Returns the move, or null when they had
    /// already left.
    /// </summary>
    /// <param name="notify">Emails the managers now; false when the caller sends several moves together.</param>
    public async Task<DepartmentMove?> LeaveAsync(User user, bool byDirectory, bool notify, CancellationToken ct)
    {
        if (user.LeftAt is not null) return null;
        user.LeftAt = DateTime.UtcNow;
        // Should they come back, they sign in again: a session from before does not come back with them.
        user.SessionStamp = Guid.NewGuid();
        user.LeftByDirectory = byDirectory;
        DepartmentMove move;
        // Shut out with everything left behind, or neither.
        await using (var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null)
        {
            await db.SaveChangesAsync(ct);
            move = await DepartmentMoves.LeaveAsync(db, user, ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        accounts.Forget(user.Id);
        if (notify) await notifier.MovedAsync(db, [move], ct);
        return move;
    }

    /// <summary>
    /// A local account becomes one of Active Directory or Keycloak. Its address was never verified, so whoever made it
    /// may not be the person signing in now: the password, the sessions and the API tokens from before stop working.
    /// The caller saves, then calls <see cref="TakenOver"/>.
    /// </summary>
    public async Task TakeOverAsync(User user, CancellationToken ct)
    {
        user.PasswordHash = string.Empty;
        user.SessionStamp = Guid.NewGuid();
        // Not a bulk delete: the audit log records each revocation from the save.
        db.ApiTokens.RemoveRange(await db.ApiTokens.Where(t => t.UserId == user.Id).ToListAsync(ct));
    }

    /// <summary>After the save of <see cref="TakeOverAsync"/>: the old sessions end now, not in a few seconds.</summary>
    public void TakenOver(User user) => accounts.Forget(user.Id);

    /// <summary>Emails the managers about several departures at once.</summary>
    public Task NotifyAsync(IReadOnlyList<DepartmentMove> moves, CancellationToken ct) => notifier.MovedAsync(db, moves, ct);

    /// <summary>Brings the person back: they can sign in again, with a fresh start.</summary>
    /// <param name="save">False when the caller saves later, with other changes.</param>
    public async Task ReactivateAsync(User user, bool save, CancellationToken ct)
    {
        user.LeftAt = null;
        user.LeftByDirectory = false;
        if (save) await db.SaveChangesAsync(ct);
        accounts.Forget(user.Id);
    }
}
