using System.Collections.Concurrent;

namespace Aero.Shared.Messaging;

/// <summary>Why a request did not get a reply to read.</summary>
public enum DatasetRequestFailure
{
    /// <summary>The transport had nothing to send on (no broker connection). Nothing was published.</summary>
    NoTransport,

    /// <summary>Publishing threw. The exception is given to the failure callback.</summary>
    SendFailed,

    /// <summary>No reply with the id of the request arrived in time.</summary>
    Timeout,
}

/// <summary>
/// The transport independent half of a request-reply over a message broker: it registers the request before it is
/// published (so a fast reply is not lost), waits for the reply with the same request id for the timeout, and removes the
/// registration again. The caller sends the request, reads the reply and maps failures to its own result type, and the
/// reply consumer hands every reply it receives to <see cref="Complete"/>.
/// </summary>
/// <typeparam name="TResponse">The raw reply as the consumer gives it (the body, or the body with its properties).</typeparam>
public sealed class DatasetRequestClient<TResponse>(TimeProvider clock, TimeSpan timeout)
{
    private readonly ConcurrentDictionary<string, Pending> _pending = new(StringComparer.OrdinalIgnoreCase);

    public TimeSpan Timeout => timeout;

    public int PendingCount => _pending.Count;

    /// <summary>
    /// Registers <paramref name="requestId"/>, calls <paramref name="send"/> (true: published, false: no transport), waits for the
    /// reply and passes it to <paramref name="read"/>. Never throws except when <paramref name="ct"/> is cancelled.
    /// </summary>
    public async Task<TResult> RequestAsync<TResult>(
        string requestId, string? tenantId,
        Func<CancellationToken, Task<bool>> send,
        Func<TResponse, TResult> read,
        Func<DatasetRequestFailure, Exception?, TResult> failed,
        CancellationToken ct)
    {
        var pending = new Pending(tenantId);
        // Registered before publishing, so that a fast reply is not missed.
        _pending[requestId] = pending;
        try
        {
            try
            {
                if (!await send(ct))
                    return failed(DatasetRequestFailure.NoTransport, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return failed(DatasetRequestFailure.SendFailed, ex);
            }

            TResponse reply;
            try
            {
                reply = await pending.Reply.Task.WaitAsync(timeout, clock, ct);
            }
            catch (TimeoutException)
            {
                return failed(DatasetRequestFailure.Timeout, null);
            }

            return read(reply);
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    /// <summary>
    /// Completes the request the reply belongs to. A late reply, one nobody waits for, or one for another tenant than the one
    /// that asked (when the request has a tenant and <paramref name="tenantId"/> is given) is ignored: false then.
    /// </summary>
    public bool Complete(string requestId, string? tenantId, TResponse reply)
    {
        if (!_pending.TryGetValue(requestId, out var pending))
            return false;
        if (tenantId is not null && pending.TenantId is not null
            && !string.Equals(pending.TenantId, tenantId, StringComparison.OrdinalIgnoreCase))
            return false;

        return pending.Reply.TrySetResult(reply);
    }

    /// <summary>True when a request with this id waits.</summary>
    public bool IsWaiting(string requestId) => _pending.ContainsKey(requestId);

    private sealed class Pending(string? tenantId)
    {
        public string? TenantId { get; } = tenantId;
        public TaskCompletionSource<TResponse> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
