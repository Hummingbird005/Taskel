using System.Globalization;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// A project's report (idea g): its tasks, one per row, and its milestones with their progress, as the sheets of an
/// Excel workbook or (the tasks alone) a CSV file. The headings are in Romanian, like the application.
/// </summary>
public static class ProjectReport
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public static readonly string[] TaskHeader =
    [
        "Titlu", "Etapă", "Stare", "Responsabil", "Grup", "Creat de", "Departament", "Prioritate", "Început", "Termen",
        "Întârziat", "Creat pe", "Finalizat pe", "Etichete", "Răspuns", "Preluat de la", "Preluat pe",
    ];

    public static SheetData Tasks(IEnumerable<TaskItem> tasks, DateOnly today) => new("Task-uri", TaskHeader, tasks
        .OrderBy(t => t.Milestone?.DueDate is null).ThenBy(t => t.Milestone?.DueDate).ThenBy(t => t.Milestone?.Name)
        .ThenBy(t => t.IsCompleted).ThenBy(t => t.DueDate is null).ThenBy(t => t.DueDate).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
        .Select(t => (IReadOnlyList<string?>)
        [
            t.Title,
            t.Milestone?.Name,
            t.State switch { TaskState.Completed => "Finalizat", TaskState.Waiting => "În așteptare", _ => "Deschis" },
            Name(t.Assignee ?? (t.GroupId is null ? t.Owner : null)),
            t.AssigneeId is null ? t.Group?.Name : null,
            Name(t.Owner),
            t.Department,
            t.Priority switch { TaskPriority.High => "Ridicată", TaskPriority.Low => "Scăzută", _ => "Medie" },
            Date(t.StartDate),
            Date(t.DueDate),
            !t.IsCompleted && t.DueDate < today ? "Da" : "",
            Moment(t.CreatedAt),
            t.CompletedAt is { } done ? Moment(done) : null,
            string.Join(", ", t.Tags),
            t.CompletionResponse,
            Name(t.TakenOverFrom),
            t.TakenOverFrom is not null && t.TakenOverAt is { } taken ? Moment(taken) : null,
        ])
        .ToList());

    public static SheetData Milestones(IEnumerable<MilestoneProgress> milestones) => new("Etape",
        ["Etapă", "Termen", "Stare", "Deschise", "Finalizate", "Întârziate", "Progres (%)"],
        milestones.Select(m => (IReadOnlyList<string?>)
        [
            m.Name, Date(m.DueDate),
            m.State switch { MilestoneState.Late => "Întârziată", MilestoneState.Done => "Finalizată", _ => "În lucru" },
            Number(m.Open), Number(m.Completed), Number(m.Overdue), Number(m.Progress),
        ]).ToList(),
        new HashSet<int> { 3, 4, 5, 6 });

    /// <summary>A file name for the report: the project's name, safe on every system, and the day.</summary>
    public static string FileName(string projectName, DateOnly today, string extension)
    {
        var safe = new string(projectName.Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : ' ').ToArray());
        safe = string.Join('-', safe.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (safe.Length == 0) safe = "proiect";
        if (safe.Length > 60) safe = safe[..60];
        return $"{safe}-{today:yyyy-MM-dd}.{extension}";
    }

    private static string? Name(User? user) => user is null ? null : user.DisplayName ?? user.Email;
    private static string? Date(DateOnly? date) => date?.ToString("dd.MM.yyyy", Romanian);
    private static string Moment(DateTime utc) => utc.ToString("dd.MM.yyyy", Romanian);
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
