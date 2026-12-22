using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// Who is in a project and who may see or change it: the rules shared by the projects themselves and by the tasks in
/// them. A project's people are its lead, its members and the members of its groups, for as long as they are in them.
/// </summary>
public class ProjectPeople(TaskelDbContext db)
{
    /// <summary>The projects a user is in: as lead, by name, or through one of the project's groups.</summary>
    public static IQueryable<Guid> ProjectsOf(TaskelDbContext db, Guid userId) =>
        db.Projects.Where(p => p.LeadId == userId).Select(p => p.Id)
            .Union(db.ProjectMembers.Where(m => m.UserId == userId).Select(m => m.ProjectId))
            .Union(from pg in db.ProjectGroups
                   join gm in db.GroupMembers on pg.GroupId equals gm.GroupId
                   where gm.UserId == userId
                   select pg.ProjectId);

    /// <summary>
    /// The projects someone may see: all for an administrator; otherwise those they lead, created or are in (by name or
    /// through a group), and for a manager those with people of their department.
    /// </summary>
    public IQueryable<Project> Visible(User user, UserRole role)
    {
        if (role == UserRole.Admin) return db.Projects;
        var myId = user.Id;
        var department = DepartmentOf(user, role);
        return db.Projects.Where(p =>
            p.LeadId == myId
            || p.CreatedById == myId
            || p.Members.Any(m => m.UserId == myId)
            || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId && m.UserId == myId))
            || (department != null
                && (db.Users.Any(u => u.Id == p.LeadId && Like.Lower(u.Department) == Like.Lower(department))
                    || p.Members.Any(m => db.Users.Any(u => u.Id == m.UserId && Like.Lower(u.Department) == Like.Lower(department)))
                    || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId
                        && db.Users.Any(u => u.Id == m.UserId && Like.Lower(u.Department) == Like.Lower(department)))))));
    }

    /// <summary>Who changes a project: its lead, whoever created it while they keep the role, and administrators.</summary>
    public static bool CanManage(Project project, User user, UserRole role) =>
        role == UserRole.Admin
        || project.LeadId == user.Id
        || (project.CreatedById == user.Id && ProjectRoles.CanCreate(user, role));

    /// <summary>Whether someone is one of the project's people.</summary>
    public Task<bool> IsPersonAsync(Guid projectId, Guid userId, CancellationToken ct) =>
        db.Projects.AnyAsync(p => p.Id == projectId
            && (p.LeadId == userId
                || p.Members.Any(m => m.UserId == userId)
                || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId && m.UserId == userId))), ct);

    /// <summary>
    /// Which of a project's tasks someone may list: all of them for its people, whoever created it and administrators;
    /// for a manager who sees it otherwise, those of their department; null when they may not see the project.
    /// </summary>
    public async Task<TaskScope?> TaskScopeAsync(Guid projectId, User user, UserRole role, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return null;
        if (role == UserRole.Admin || project.CreatedById == user.Id || await IsPersonAsync(projectId, user.Id, ct))
            return new TaskScope(null);
        if (!await Visible(user, role).AnyAsync(p => p.Id == projectId, ct)) return null;
        return DepartmentOf(user, role) is { } department ? new TaskScope(department) : null;
    }

    /// <param name="Department">Null: every task of the project; otherwise only those of this department.</param>
    public record TaskScope(string? Department);

    /// <summary>
    /// Why a task cannot go into this project for this person, or null when it can: the project must exist and be
    /// active, and they must be in it or have created it.
    /// </summary>
    public async Task<string?> CannotJoinAsync(Guid projectId, Guid userId, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return "The project does not exist.";
        if (project.Status == ProjectStatus.Closed) return "The project is closed: it takes no new tasks.";
        if (project.CreatedById != userId && !await IsPersonAsync(projectId, userId, ct)) return "You are not in this project.";
        return null;
    }

    /// <summary>
    /// Why a project's task cannot go to this person or group, or null when it can: only the project's people and its
    /// own groups get its tasks.
    /// </summary>
    public async Task<string?> CannotReceiveAsync(Guid projectId, Guid? assigneeId, Guid? groupId, CancellationToken ct)
    {
        if (groupId is { } group && !await db.ProjectGroups.AnyAsync(g => g.ProjectId == projectId && g.GroupId == group, ct))
            return "The group is not one of the project's groups.";
        if (assigneeId is { } person && !await IsPersonAsync(projectId, person, ct))
            return "The person is not in the task's project.";
        return null;
    }

    private static string? DepartmentOf(User user, UserRole role) =>
        role == UserRole.Manager && !string.IsNullOrWhiteSpace(user.Department) ? user.Department.Trim() : null;
}
