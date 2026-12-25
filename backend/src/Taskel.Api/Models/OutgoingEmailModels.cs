using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Taskel.Api.Models;

/// <summary>The notifications that have not left yet, for administrators.</summary>
/// <param name="Sending">Notifications are on and a mail server is set.</param>
/// <param name="Waiting">How many wait to be sent, or to be tried again.</param>
/// <param name="Stuck">Some have waited for over an hour because the mail server does not work.</param>
/// <param name="LastError">What the mail server last said about those that wait.</param>
/// <param name="Failed">How many were given up in the last week.</param>
/// <param name="FailedByServer">How many of those because the mail server did not work, not because of their address.</param>
/// <param name="FailedEmails">The latest of them.</param>
public record OutgoingEmailsResponse(bool Sending, int Waiting, bool Stuck, string? LastError, int Failed, int FailedByServer,
    IReadOnlyList<FailedEmailResponse> FailedEmails);

/// <param name="Reason">In the mail server's words; null when it was never tried.</param>
public record FailedEmailResponse(long Id, string Name, string Email, DateTime CreatedAt, DateTime FailedAt, string? Reason);

/// <param name="Ids">Null means all; it must be said, so that leaving it out is not taken for that.</param>
public record OutgoingEmailsRequest([property: JsonRequired][MaxLength(1000)] IReadOnlyList<long>? Ids);
