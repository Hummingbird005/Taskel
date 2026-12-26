namespace Taskel.Api.Models;

/// <summary>A browser session someone signed out of, so that a copy of its cookie is of no use.</summary>
public class EndedSession
{
    /// <summary>How long a session's cookie is accepted after its last renewal.</summary>
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(14);
    /// <summary>A day longer than any copy of the cookie: an ended session is never renewed.</summary>
    public static readonly TimeSpan KeptFor = CookieLifetime + TimeSpan.FromDays(1);

    public Guid Id { get; set; }
    /// <summary>When every copy of the cookie has expired by itself, and this can be deleted.</summary>
    public DateTime ForgetAt { get; set; }
}
