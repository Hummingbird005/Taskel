using Microsoft.EntityFrameworkCore;
using Taskel.Api.Auth;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Directory;

/// <summary>Keeps Taskel accounts in step with the directory accounts that sign in.</summary>
public class DirectoryAccounts(TaskelDbContext db, ExternalAccounts external, AccountLifecycle lifecycle)
{
    /// <summary>
    /// Returns the Taskel account for a directory user, creating it on first sign-in.
    /// A local account with the same email is taken over by the directory account: it keeps its
    /// tasks, and its local password, sessions and API tokens stop working. Returns null when the email belongs to a
    /// different directory account.
    /// </summary>
    public async Task<User?> GetOrCreateAsync(DirectoryUser directoryUser, CancellationToken ct = default)
    {
        db.Audit.Following = AuditVia.Directory;
        var user = await db.Users.FirstOrDefaultAsync(u => u.DirectoryId == directoryUser.DirectoryId, ct);
        var sameEmail = await db.Users.FirstOrDefaultAsync(u => u.Email == directoryUser.Email, ct);
        // Deactivated by the directory sync, and the directory lets them in again: they are back.
        if (user is { LeftAt: not null, LeftByDirectory: true }) await lifecycle.ReactivateAsync(user, save: false, ct);
        // Someone who left is refused by the caller; their account is not touched (department, groups).
        if (user?.LeftAt is not null) return user;
        if (user is null && sameEmail is { LeftAt: not null, IsExternal: false }) return sameEmail;

        if (user is null)
        {
            // An address already used by another directory account, or by a Keycloak account, is not taken over.
            if (sameEmail is not null && sameEmail.IsExternal) return null;

            user = sameEmail ?? new User { Email = directoryUser.Email };
            user.DirectoryId = directoryUser.DirectoryId;
            if (sameEmail is null) db.Users.Add(user);
            else await lifecycle.TakeOverAsync(user, ct);
        }
        else if (sameEmail is null)
        {
            // The address changed in the directory and is free here: follow it.
            user.Email = directoryUser.Email;
        }

        Apply(user, directoryUser);
        await db.SaveChangesAsync(ct);
        lifecycle.TakenOver(user);
        if (directoryUser.Groups is not null)
        {
            await external.SyncGroupsAsync(user, GroupKind.Directory,
                directoryUser.Groups.Select(g => new ExternalGroup(g.Dn.ToLowerInvariant(), g.Name)).ToList(), ct);
        }
        return user;
    }

    /// <summary>
    /// What the directory decides: the name, the department when it has one (a change is a move, see
    /// <see cref="DepartmentMoves"/>), and the role when a group is configured. Not the email, which must be free.
    /// </summary>
    public static void Apply(User user, DirectoryUser directoryUser)
    {
        user.DisplayName = directoryUser.DisplayName;
        if (directoryUser.Department is not null) user.Department = directoryUser.Department;
        user.Role = ExternalAccounts.Role(user.Role, directoryUser.IsManager, directoryUser.IsAdmin);
    }
}
