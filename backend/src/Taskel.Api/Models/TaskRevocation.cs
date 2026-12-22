namespace Taskel.Api.Models;

/// <summary>
/// A task a person no longer sees, although they took part in it: they moved to another department, and everything
/// they had before the move stays behind. Removed when the task is given to them again.
/// </summary>
public class TaskRevocation
{
    public Guid UserId { get; set; }
    public Guid TaskId { get; set; }
    public DateTime RevokedAt { get; set; } = DateTime.UtcNow;
}
