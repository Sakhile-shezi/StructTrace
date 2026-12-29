using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace StructTrace.Web.Services.Email;

/// <summary>One email waiting to be delivered.</summary>
public sealed record EmailMessage(
    string ToAddress,
    string? ToName,
    string Subject,
    string HtmlBody,
    string TextBody)
{
    /// <summary>Set on emails that belong to an administrator's message to many users.</summary>
    public EmailBroadcast? Broadcast { get; init; }
}


/// <summary>
/// In-memory queue between the pages that ask for an email and the
/// background service that delivers it. Pages never wait for the mail
/// server, so a slow or failing mail server cannot slow down Register or
/// reveal (through timing) whether an email address has an account.
///
/// Account emails (welcome, password reset) and administrator messages wait in
/// separate lines. Account emails always go first, so a message to every user
/// never delays or pushes out somebody's password reset.
/// </summary>
public sealed class EmailQueue
{
    private readonly Channel<EmailMessage> _account =
        Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(500)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

    private readonly Channel<EmailMessage> _broadcast =
        Channel.CreateUnbounded<EmailMessage>(new UnboundedChannelOptions { SingleReader = true });

    private readonly object _lock = new();

    /// <summary>The administrator message sent most recently since the site started, if any.</summary>
    public EmailBroadcast? LatestBroadcast { get; private set; }

    public ValueTask EnqueueAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
        _account.Writer.WriteAsync(message, cancellationToken);

    /// <summary>
    /// Queues one message for many people. Returns false, and queues nothing, while an
    /// earlier one is still being sent (so a double click cannot email everybody twice).
    /// </summary>
    public bool TryEnqueueBroadcast(string subject, IReadOnlyCollection<EmailMessage> messages)
    {
        lock (_lock)
        {
            if (LatestBroadcast is { IsFinished: false }) return false;

            var broadcast = new EmailBroadcast(subject, messages.Count);
            LatestBroadcast = broadcast;

            foreach (var message in messages)
            {
                _broadcast.Writer.TryWrite(message with { Broadcast = broadcast });
            }

            return true;
        }
    }

    public async IAsyncEnumerable<EmailMessage> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_account.Reader.TryRead(out var message) || _broadcast.Reader.TryRead(out message))
            {
                yield return message;
                continue;
            }

            using var stopWaiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            await Task.WhenAny(
                _account.Reader.WaitToReadAsync(stopWaiting.Token).AsTask(),
                _broadcast.Reader.WaitToReadAsync(stopWaiting.Token).AsTask());
            stopWaiting.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}


/// <summary>How far an administrator's message to many users has got.</summary>
public sealed class EmailBroadcast
{
    private int _sent;
    private int _failed;

    public EmailBroadcast(string subject, int total)
    {
        Subject = subject;
        Total = total;
    }

    public string Subject { get; }
    public int Total { get; }
    public DateTime StartedAtUtc { get; } = DateTime.UtcNow;
    public int Sent => Volatile.Read(ref _sent);
    public int Failed => Volatile.Read(ref _failed);
    public bool IsFinished => Sent + Failed >= Total;

    /// <summary>Why the most recent failed email was not sent.</summary>
    public string? LastError { get; private set; }

    public void RecordSent() => Interlocked.Increment(ref _sent);

    public void RecordFailed(string error)
    {
        LastError = error;
        Interlocked.Increment(ref _failed);
    }
}
