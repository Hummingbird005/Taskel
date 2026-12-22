using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

public enum ProjectStatus
{
    /// <summary>Takes new tasks.</summary>
    Active = 0,
    /// <summary>Takes no new tasks; everything done in it stays.</summary>
    Closed = 1
}

/// <summary>
/// A larger piece of work that tasks can belong to. Its people and groups are the ones its tasks go to; they see all of
/// its tasks. Created by people with the <b>Proiecte</b> role (see <see cref="ProjectRoles"/>).
/// </summary>
public class Project
{
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 4000;
    public const int MaxMembers = 500;
    public const int MaxGroups = 50;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public ProjectStatus Status { get; set; }
    /// <summary>Who runs the project: they manage it and see all of it. Null when they left.</summary>
    public Guid? LeadId { get; set; }
    public User? Lead { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public List<ProjectMember> Members { get; set; } = [];
    public List<ProjectGroup> Groups { get; set; } = [];
}

public class ProjectMember
{
    public Guid ProjectId { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
}

/// <summary>A group in a project: all its members, as they are now, are in the project.</summary>
public class ProjectGroup
{
    public Guid ProjectId { get; set; }
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
}

/// <summary>Who may create projects.</summary>
public static class ProjectRoles
{
    /// <summary>
    /// The <b>Proiecte</b> role: given on its own (<see cref="User.CanManageProjects"/>), and implied for managers and
    /// administrators.
    /// </summary>
    public static bool CanCreate(User user, UserRole role) => role != UserRole.User || user.CanManageProjects;
}

/// <summary>A project in the list.</summary>
/// <param name="IsMember">The caller is in it: as its lead, by name, or through one of its groups.</param>
/// <param name="CanManage">The caller may edit it, change its people, close or delete it.</param>
public record ProjectListItem(
    Guid Id, string Name, string? Description, ProjectStatus Status, UserSummary? Lead, DateOnly? StartDate, DateOnly? EndDate,
    int MemberCount, int GroupCount, bool IsMember, bool CanManage);

/// <summary>A project with its people.</summary>
/// <param name="People">Everyone in it, as it is now: its lead, its members and the members of its groups.</param>
public record ProjectDetail(
    Guid Id, string Name, string? Description, ProjectStatus Status, UserSummary? Lead, DateOnly? StartDate, DateOnly? EndDate,
    IReadOnlyList<UserSummary> Members, IReadOnlyList<GroupSummary> Groups, int PeopleCount,
    UserSummary? CreatedBy, DateTime CreatedAt, DateTime? ClosedAt, bool IsMember, bool CanManage,
    /// <summary>Everyone in it as it is now, by name: the people its tasks can be given to.</summary>
    IReadOnlyList<UserSummary>? People = null,
    /// <summary>
    /// After a change: how many open tasks the people taken out of the project left behind, now in <b>De realocat</b>;
    /// after replacing a member, how many tasks went to the new one.
    /// </summary>
    int TasksMoved = 0);

/// <summary>
/// Replaces someone in a project: whoever comes in takes over everything the other held and created in it, and their
/// place (as lead, or a member by name).
/// </summary>
public record ReplaceMemberRequest(
    [property: System.Text.Json.Serialization.JsonRequired] Guid FromId,
    [property: System.Text.Json.Serialization.JsonRequired] Guid ToId,
    [StringLength(500), SafeText(Multiline = true)] string? Note = null);

public record SaveProjectRequest(
    [Required, StringLength(Project.MaxNameLength, MinimumLength = 1), SafeText] string Name,
    [StringLength(Project.MaxDescriptionLength), SafeText(Multiline = true)] string? Description,
    Guid? LeadId,
    DateOnly? StartDate,
    DateOnly? EndDate,
    [Required, MaxLength(Project.MaxMembers)] List<Guid> MemberIds,
    [Required, MaxLength(Project.MaxGroups)] List<Guid> GroupIds) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate is { } start && EndDate is { } end && end < start)
            yield return new ValidationResult("The end date cannot be before the start date.", [nameof(EndDate)]);
    }
}

/// <summary>A project as shown on a task.</summary>
public record ProjectSummary(Guid Id, string Name, ProjectStatus Status)
{
    public static ProjectSummary From(Project project) => new(project.Id, project.Name, project.Status);
}

/// <summary>Which projects to list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectFilter { Active, Closed, All }
