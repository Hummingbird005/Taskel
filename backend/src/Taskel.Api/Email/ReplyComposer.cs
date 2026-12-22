using System.Globalization;
using System.Net;
using System.Text;
using Taskel.Api.Models;

namespace Taskel.Api.Email;

/// <summary>
/// The reply sent for an email task, written as a mail program writes one: the answer on top, then what came before
/// it, quoted, newest first ("Pe 24 nov. 2026, la 11:30, Andrei Stan a scris:"), down to the original email. In plain
/// text and in HTML. Written in Romanian, like the interface.
/// </summary>
/// <remarks>
/// What was said in Taskel is internal: it is quoted only in a reply to a colleague inside the company. The email's
/// sender gets the answer and their own email back, as with any reply.
/// </remarks>
public static class ReplyComposer
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    /// <summary>The time zone dates are written in. Falls back to UTC where the zone is not known.</summary>
    private static readonly TimeZoneInfo Zone = FindZone();

    /// <summary>
    /// One message quoted under the answer: the line a mail program writes above it, and the same in parts (who, when,
    /// in what role) for the HTML version. <paramref name="Original"/> marks the email the task came from.
    /// </summary>
    private sealed record Quote(DateTime At, string Header, string Text, string Who, string? When, string? Role, bool Original = false);

    /// <param name="task">The task being answered, with its people and forwards loaded.</param>
    /// <param name="closedBy">Who answers; named in the first line when the reply goes to a colleague.</param>
    /// <param name="response">The answer.</param>
    /// <param name="messages">The task's conversation, with authors and copies loaded; quoted only with the history.</param>
    /// <param name="withHistory">Whether the reply goes inside the company and may quote what was said in Taskel.</param>
    /// <param name="attached">Names of the files sent with the reply.</param>
    /// <param name="tooLarge">Names of answer files too large to send, kept in Taskel.</param>
    /// <param name="completed">False for an answer sent while the task stays open.</param>
    /// <param name="link">The address that opens the task in Taskel; offered only in a reply to a colleague.</param>
    public static (string Text, string Html) Compose(TaskItem task, User closedBy, string response,
        IReadOnlyList<TaskMessage> messages, bool withHistory, IReadOnlyList<string> attached, IReadOnlyList<string> tooLarge,
        bool completed = true, string? link = null)
    {
        var intro = !withHistory ? null
            : completed ? $"{NameOf(closedBy)} a finalizat în Taskel task-ul „{task.Title}”."
            : $"{NameOf(closedBy)} a răspuns în Taskel la task-ul „{task.Title}”, care rămâne deschis.";
        var quotes = withHistory ? History(task, messages) : [];
        var original = OriginalEmail.Parse(task.Description, task.SourceEmailAddress);
        if (original is not null && original.Body.Length > 0)
        {
            var when = original.Received is { } received ? $"Pe {Day(received)}, la {received:HH:mm}, " : "";
            var who = original.Who ?? "expeditorul";
            quotes.Add(new Quote(DateTime.MinValue, $"{Capital(when)}{who} a scris:", original.Body, who,
                original.Received is { } at ? $"{Day(at)}, {at:HH:mm}" : null, null, Original: true));
        }

        var text = new StringBuilder();
        if (intro is not null) text.Append("✓ ").Append(intro).Append("\n\n");
        text.Append(response.Trim()).Append('\n');
        if (attached.Count > 0) text.Append("\nFișiere atașate: ").Append(string.Join(", ", attached)).Append('\n');
        if (tooLarge.Count > 0)
            text.Append("Prea mari pentru email, găsiți-le în Taskel: ").Append(string.Join(", ", tooLarge)).Append('\n');
        foreach (var quote in quotes)
        {
            text.Append('\n').Append(quote.Header).Append('\n');
            foreach (var line in quote.Text.Trim().Split('\n')) text.Append("> ").Append(line).Append('\n');
        }

        var actor = intro is null ? null : NameOf(closedBy);
        return (text.ToString(), Html(intro, actor, withHistory ? link : null, response, attached, tooLarge, quotes, withHistory));
    }

    /// <summary>What was written in Taskel before the answer, newest first; events without text are left out.</summary>
    private static List<Quote> History(TaskItem task, IReadOnlyList<TaskMessage> messages)
    {
        var quotes = new List<Quote>();
        if (task.Instructions is { } instructions && task.Owner is { } owner)
            quotes.Add(Said(task.CreatedAt, NameOf(owner), "indicații", instructions));

        foreach (var step in task.Forwards.Where(f => !string.IsNullOrWhiteSpace(f.Note)))
        {
            var to = step.ToUser is not null ? NameOf(step.ToUser) : step.ToGroup is not null ? $"grupul {step.ToGroup.Name}" : "—";
            quotes.Add(Said(step.At, step.From is null ? "—" : NameOf(step.From),
                step.IsReturn ? $"rezolvat, trimis înapoi lui {to}" : $"direcționat către {to}", step.Note!));
        }

        // A distribution to several people is one message.
        foreach (var group in messages.Where(m => !string.IsNullOrWhiteSpace(m.Text))
                     .GroupBy(m => m.Kind == TaskMessageKind.Distributed ? $"d|{m.AuthorId}|{m.Text}" : m.Id.ToString()))
        {
            var message = group.First();
            var who = message.Author is null ? "Taskel" : NameOf(message.Author);
            var to = string.Join(", ", group.Select(m => m.RelatedTask is { } copy
                ? copy.Assignee is not null ? NameOf(copy.Assignee) : copy.Group?.Name ?? "—"
                : null).Where(n => n is not null));
            var role = message.Kind switch
            {
                TaskMessageKind.Distributed => $"distribuit către {to}",
                TaskMessageKind.Answered => "răspuns în Taskel",
                TaskMessageKind.Replied when message.SentTo is not null => $"trimis pe email către {Addressee(task, message.SentTo)}",
                TaskMessageKind.Replied => "răspuns în Taskel",
                TaskMessageKind.SentBack => $"trimis înapoi lui {to}",
                TaskMessageKind.Rescheduled or TaskMessageKind.DueDateChanged => "replanificare",
                TaskMessageKind.Reassigned => "realocare",
                TaskMessageKind.CreatorChanged => "creator nou",
                _ => to.Length > 0 && to != who ? $"către {to}" : "notă în Taskel"
            };
            quotes.Add(Said(message.At, who, role, message.Text!));
        }
        return [.. quotes.OrderByDescending(q => q.At)];
    }

    /// <summary>The colleague an address belongs to, by name; the address itself for anyone else.</summary>
    private static string Addressee(TaskItem task, string address) =>
        task.Owner is { } owner && string.Equals(owner.Email, address, StringComparison.OrdinalIgnoreCase) ? NameOf(owner) : address;

    private static Quote Said(DateTime utc, string who, string role, string text)
    {
        var local = Local(utc);
        return new Quote(utc, $"Pe {Day(local)}, la {local:HH:mm}, {who} a scris ({role}):", text, who, $"{Day(local)}, {local:HH:mm}", role);
    }

    /// <summary>
    /// The reply in HTML, in the Soft style. To a colleague: the "finalizat" note as a pill with a link to the task,
    /// then each quoted message as a small card naming who, when and in what role. To the email's sender: a plain
    /// reply, with the files as pills and their email quoted on a cream background, without anything about Taskel.
    /// </summary>
    private static string Html(string? intro, string? actor, string? link, string response, IReadOnlyList<string> attached,
        IReadOnlyList<string> tooLarge, IReadOnlyList<Quote> quotes, bool withHistory)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><body style=\"margin:0;").Append(SoftMail.Font)
            .Append(";font-size:14px;line-height:1.6;color:").Append(SoftMail.Ink).Append("\">");
        if (intro is not null)
        {
            // The actor's name, in bold, starts the note.
            var rest = actor is not null && intro.StartsWith(actor, StringComparison.Ordinal) ? intro[actor.Length..] : null;
            html.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 18px;background:").Append(SoftMail.Cream)
                .Append(";border:1px solid ").Append(SoftMail.Edge).Append(";border-radius:18px;").Append(SoftMail.RaisedXs).Append("\"><tr>")
                .Append("<td style=\"padding:10px 4px 10px 14px;vertical-align:middle\"><span style=\"display:inline-block;width:22px;height:22px;line-height:22px;border-radius:50%;background:")
                .Append(SoftMail.Go).Append(";color:#ffffff;text-align:center;font-size:12px\">&#10003;</span></td>")
                .Append("<td style=\"padding:10px 16px 10px 8px;font-size:13px;line-height:1.5;color:").Append(SoftMail.Muted).Append(";vertical-align:middle\">");
            if (rest is not null)
                html.Append("<b style=\"color:").Append(SoftMail.Ink).Append(";font-weight:600\">").Append(E(actor!)).Append("</b>").Append(E(rest));
            else html.Append(E(intro));
            if (link is not null)
            {
                html.Append(" <a href=\"").Append(E(link)).Append("\" style=\"color:").Append(SoftMail.CoralInk)
                    .Append(";font-weight:600;text-decoration:none;white-space:nowrap\">Vezi în Taskel &rarr;</a>");
            }
            html.Append("</td></tr></table>");
        }
        html.Append("<div style=\"margin:0 0 14px\">").Append(Paragraphs(response)).Append("</div>");
        if (attached.Count > 0)
        {
            html.Append("<p style=\"margin:0 0 8px;line-height:2.2\">")
                .Append(string.Join(" ", attached.Select(name => SoftMail.Pill(name)))).Append("</p>");
        }
        if (tooLarge.Count > 0)
        {
            html.Append("<p style=\"margin:0 0 8px;color:#8a5300;font-size:13px\">Prea mari pentru email, găsiți-le în Taskel: ")
                .Append(E(string.Join(", ", tooLarge))).Append("</p>");
        }

        if (!withHistory)
        {
            foreach (var quote in quotes)
            {
                html.Append("<p style=\"margin:22px 0 6px;color:").Append(SoftMail.Muted).Append(";font-size:12.5px\">").Append(E(quote.Header)).Append("</p>")
                    .Append("<blockquote style=\"margin:0;padding:10px 16px;border-left:3px solid #d9d6cf;border-radius:0 14px 14px 0;background:")
                    .Append(SoftMail.Paper).Append(";color:#4a4844\">").Append(Paragraphs(quote.Text)).Append("</blockquote>");
            }
        }
        else if (quotes.Count > 0)
        {
            html.Append("<p style=\"margin:26px 0 10px;font-size:11.5px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:")
                .Append(SoftMail.Faint).Append("\">Istoricul din Taskel</p>");
            for (var i = 0; i < quotes.Count; i++)
            {
                var quote = quotes[i];
                var (edge, tone, role) = quote.Original
                    ? (SoftMail.Mail, SoftMail.Tone.Email, "emailul original")
                    : (i == 0 ? SoftMail.Coral : "#d9d6cf",
                        quote.Role is { } r && (r.StartsWith("rezolvat", StringComparison.Ordinal) || r.StartsWith("răspuns", StringComparison.Ordinal))
                            ? SoftMail.Tone.Done : SoftMail.Tone.Quiet,
                        quote.Role);
                html.Append("<blockquote style=\"margin:0 0 10px;padding:12px 16px;border-radius:18px;background:").Append(SoftMail.Paper)
                    .Append(";border-left:3px solid ").Append(edge).Append("\">")
                    .Append("<div style=\"margin:0 0 4px;font-size:12.5px;line-height:1.9;color:").Append(SoftMail.Muted).Append("\">")
                    .Append("<b style=\"color:").Append(SoftMail.Ink).Append(";font-weight:600\">").Append(E(quote.Who)).Append("</b>");
                if (quote.When is not null) html.Append(" · ").Append(E(quote.When));
                if (role is not null) html.Append(' ').Append(SoftMail.Pill(role, tone, small: true));
                html.Append("</div><div style=\"color:#3a3936\">").Append(Paragraphs(quote.Text)).Append("</div></blockquote>");
            }
        }
        html.Append("</body></html>");
        return html.ToString();
    }

    private static string Paragraphs(string text) => E(text.Trim()).Replace("\r\n", "\n").Replace("\n", "<br>");

    private static string E(string text) => WebUtility.HtmlEncode(text);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Romanian) + text[1..];

    /// <summary>"24 nov. 2026".</summary>
    private static string Day(DateTime local) => local.ToString("d MMM yyyy", Romanian);

    private static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    private static string NameOf(User user) => string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email : user.DisplayName;

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
