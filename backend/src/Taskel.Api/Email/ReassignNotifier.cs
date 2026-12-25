using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Email;

/// <summary>
/// Tells people that a manager moved open tasks from one of them to another. One email each, however many tasks; a
/// single task received is announced by <see cref="TaskNotifier"/>, with its details.
/// </summary>
public class ReassignNotifier(TaskelDbContext db, NotificationQueue queue, IntegrationSettings settings, ILogger<ReassignNotifier> logger)
{
    /// <summary>Tells whoever held the tasks who has them now.</summary>
    /// <param name="tasks">Each task's title, and the name of the person it is with now.</param>
    /// <param name="someTheirs">Whether they created any of them, and so still see it.</param>
    public Task TakenAsync(User from, User manager, IReadOnlyList<(string Title, string To)> tasks, string? note, bool someTheirs) =>
        SendAsync(from, manager, url => ComposeTaken(from, manager, tasks, note, someTheirs, url));

    /// <summary>Tells the new holder which tasks they got.</summary>
    /// <param name="onLeave">Who the tasks were given to, when they went to their substitute instead.</param>
    public Task GivenAsync(User to, User manager, IReadOnlyList<string> titles, string? note, User? onLeave) =>
        SendAsync(to, manager, url => ComposeGiven(to, manager, titles, note, onLeave, url));

    // Never throws: the tasks have moved, whether or not the email can be prepared.
    private async Task SendAsync(User to, User manager, Func<string?, EmailMessage> compose)
    {
        try
        {
            if (to.Id == manager.Id || !settings.Notifications.Enabled || !settings.Smtp.IsConfigured || !to.EmailNotifications) return;
            await queue.AddAsync(db, new Notice(to.Id, compose(settings.Notifications.PublicUrl)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The email about reassigned tasks to {UserId} failed", to.Id);
        }
    }

    public static EmailMessage ComposeTaken(User from, User manager, IReadOnlyList<(string Title, string To)> tasks, string? note,
        bool someTheirs, string? publicUrl)
    {
        var by = ProjectNotifier.NameOf(manager);
        var subject = tasks.Count == 1 ? $"Task realocat: {tasks[0].Title}" : $"{by} a realocat {Count(tasks.Count)} de la tine";
        return AbsenceNotifier.Build(from, ProjectNotifier.NameOf(from), $"{by} a dat altcuiva {Count(tasks.Count)} la care lucrai.",
            "Nu mai lucrezi la",
            [.. Listed(tasks.Select(t => $"{t.Title} (acum la {t.To})").ToList()), .. NoteLine(by, note),
                .. someTheirs ? new[] { "Ce ai creat tu găsești în continuare în Taskel, la Delegate." } : []],
            subject, publicUrl, null, "Deschide Taskel", "Realocat");
    }

    public static EmailMessage ComposeGiven(User to, User manager, IReadOnlyList<string> titles, string? note, User? onLeave, string? publicUrl)
    {
        var by = ProjectNotifier.NameOf(manager);
        var what = $"{by} ți-a dat {Count(titles.Count)} care erau la un coleg. De acum răspunzi tu de ele.";
        if (onLeave is { AwayUntil: { } until })
            what += $" Ajung la tine pentru că {ProjectNotifier.NameOf(onLeave)} e în concediu până pe {AbsenceNotifier.Day(until)} și ești înlocuitorul.";
        return AbsenceNotifier.Build(to, ProjectNotifier.NameOf(to), what, "Task-uri realocate ție",
            [.. Listed(titles), .. NoteLine(by, note), "Le găsești în Taskel, printre task-urile tale."],
            $"{by} ți-a dat {Count(titles.Count)}", publicUrl, null, "Deschide Taskel", "Realocat");
    }

    private static string[] NoteLine(string by, string? note) => note is null ? [] : [$"Mesaj de la {by}: {note}"];

    /// <summary>"un task", "5 task-uri", "20 de task-uri".</summary>
    internal static string Count(int n) => n == 1 ? "un task" : n % 100 is >= 1 and <= 19 ? $"{n} task-uri" : $"{n} de task-uri";

    /// <summary>The first few, one per line, and how many more.</summary>
    internal static List<string> Listed(IReadOnlyList<string> titles)
    {
        var lines = titles.Take(ProjectNotifier.ListedPerPart).Select(t => $"• {t}").ToList();
        if (titles.Count > lines.Count) lines.Add($"… și încă {titles.Count - lines.Count}");
        return lines;
    }
}
