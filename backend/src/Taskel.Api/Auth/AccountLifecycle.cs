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
        user.LeftByDirectory = byDirectory;
        await db.SaveChangesAsync(ct);
        accounts.Forget(user.Id);
        var move = await DepartmentMoves.LeaveAsync(db, user, ct);
        if (notify) await notifier.MovedAsync(db, [move], ct);
        return move;
    }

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
