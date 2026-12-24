using System.ComponentModel.DataAnnotations;
using Taskel.Api.Audit;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

/// <summary>Which entries of the audit log to list or export. All parts are optional and narrow the list together.</summary>
public class AuditFilter
{
    /// <summary>What the person did, and what was done to their account.</summary>
    public Guid? Person { get; set; }
    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public string? Action { get; set; }
    /// <summary><c>succeeded</c>, or <c>unsuccessful</c>: failed or refused.</summary>
    [RegularExpression("succeeded|unsuccessful")]
    public string? Result { get; set; }
    /// <summary>The first and last day, in <see cref="TimeZone"/>.</summary>
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>The time zone of the days, and of the times in an export, e.g. <c>Europe/Bucharest</c>; UTC when left out.</summary>
    [StringLength(100)]
    public string? TimeZone { get; set; }
    /// <summary>In the names, the changed values and the address; case and diacritics do not matter.</summary>
    [StringLength(200), SafeText]
    public string? Search { get; set; }
}

/// <param name="Label">The field's name in the interface.</param>
/// <param name="Secret">For a secret, only that it was changed or removed, in words.</param>
public record AuditChangeResponse(string Label, string? From, string? To, string? Secret);

/// <summary>An entry of the log, in the words of the interface (<see cref="AuditText"/>).</summary>
public record AuditEntryResponse(
    long Id, DateTime At, AuditActor Actor, string ActorName, string Action, string ActionText, AuditResult Result, string ResultText,
    string? Reason, string? Via, string? Target, IReadOnlyList<AuditChangeResponse> Changes, string? IpAddress)
{
    public static AuditEntryResponse From(AuditEntry e) => new(
        e.Id, e.At, e.Actor, AuditText.Actor(e), e.Action, AuditText.Action(e.Action), e.Result, AuditText.Result(e.Result),
        AuditText.Reason(e.Reason), AuditText.Via(e.Via), AuditText.Target(e),
        AuditTrail.ReadChanges(e.Changes).Select(c => new AuditChangeResponse(
            AuditText.Field(c.Field), AuditText.Value(c.Field, c.From), AuditText.Value(c.Field, c.To), AuditText.Secret(c.Secret))).ToList(),
        e.IpAddress);
}

/// <param name="Next">Pass as <c>before</c> for the next page; null on the last one.</param>
/// <param name="Total">How many entries match in all; only on the first page.</param>
public record AuditPageResponse(IReadOnlyList<AuditEntryResponse> Entries, long? Next, int? Total);

/// <summary>What the page's filters offer.</summary>
public record AuditOptionsResponse(IReadOnlyList<AuditActionGroup> Actions, IReadOnlyList<AuditPerson> People);
public record AuditActionGroup(string Group, IReadOnlyList<AuditActionOption> Actions);
public record AuditActionOption(string Action, string Text);
public record AuditPerson(Guid Id, string DisplayName, string Email, bool HasLeft);

/// <param name="KeepMonths">For how many months entries are kept; null when they are never deleted.</param>
public record AuditSettingsResponse(int? KeepMonths, int DefaultKeepMonths, int MaxKeepMonths);

/// <param name="KeepMonths">Required, so that leaving it out is not taken for "never": null must be said.</param>
public record UpdateAuditSettingsRequest(
    [property: System.Text.Json.Serialization.JsonRequired][Range(1, AuditRetention.MaxMonths)] int? KeepMonths);
