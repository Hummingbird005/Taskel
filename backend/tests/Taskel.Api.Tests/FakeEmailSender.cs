using System.Collections.Concurrent;
using Taskel.Api.Email;

namespace Taskel.Api.Tests;

/// <summary>Records replies instead of sending them. Failures are set up per recipient, so parallel tests do not interfere.</summary>
public class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<ReplyEmail> _sent = new();
    private readonly ConcurrentDictionary<string, Func<Exception>> _failures = new();

    public IReadOnlyList<ReplyEmail> SentTo(string address) => _sent.Where(m => m.To == address).ToList();

    public void FailFor(string address, Func<Exception> failure) => _failures[address] = failure;

    public void StopFailingFor(string address) => _failures.TryRemove(address, out _);

    private readonly ConcurrentQueue<EmailMessage> _notifications = new();

    /// <summary>Notifications sent to an address so far. They are sent in the background, so tests wait for them.</summary>
    public IReadOnlyList<EmailMessage> NotificationsTo(string address) => _notifications.Where(m => m.To == address).ToList();

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (_failures.TryGetValue(message.To, out var failure)) throw failure();
        _notifications.Enqueue(message);
        return Task.CompletedTask;
    }

    private readonly ConcurrentQueue<(EmailMessage Message, SmtpOptions Smtp)> _tests = new();

    /// <summary>Test messages sent from the administrator's settings page, with the server settings they were sent through.</summary>
    public IReadOnlyList<(EmailMessage Message, SmtpOptions Smtp)> TestsTo(string address) =>
        _tests.Where(t => t.Message.To == address).ToList();

    public Task SendTestAsync(EmailMessage message, SmtpOptions smtp, CancellationToken ct = default)
    {
        if (!smtp.IsConfigured) throw new EmailNotConfiguredException();
        if (_failures.TryGetValue(message.To, out var failure)) throw failure();
        _tests.Enqueue((message, smtp));
        return Task.CompletedTask;
    }

    private readonly ConcurrentDictionary<string, TimeSpan> _delays = new();

    /// <summary>Makes sending a reply to an address take this long.</summary>
    public void DelayRepliesTo(string address, TimeSpan delay) => _delays[address] = delay;

    public async Task SendReplyAsync(ReplyEmail reply, CancellationToken ct = default)
    {
        if (_delays.TryGetValue(reply.To, out var delay)) await Task.Delay(delay, ct);
        if (_failures.TryGetValue(reply.To, out var failure)) throw failure();
        _sent.Enqueue(reply);
    }
}
