namespace Aero.Shared.Messaging.Tests;

public class DatasetRequestClientTests
{
    private static DatasetRequestClient<string> Client(TimeSpan? timeout = null) => new(TimeProvider.System, timeout ?? TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_reply_completed_while_publishing_is_read()
    {
        var client = Client();
        var result = await client.RequestAsync("r1", "T1",
            _ => { Assert.True(client.Complete("r1", "T1", "answer")); return Task.FromResult(true); },
            reply => reply, (f, _) => f.ToString(), CancellationToken.None);

        Assert.Equal("answer", result);
        Assert.Equal(0, client.PendingCount);
    }

    [Fact]
    public async Task No_reply_times_out_and_other_tenants_or_ids_are_ignored()
    {
        var client = Client(TimeSpan.FromMilliseconds(100));
        var result = await client.RequestAsync("r1", "T1",
            _ =>
            {
                Assert.False(client.Complete("r1", "OTHER", "x"));
                Assert.False(client.Complete("r2", "T1", "x"));
                return Task.FromResult(true);
            },
            reply => reply, (f, _) => f.ToString(), CancellationToken.None);

        Assert.Equal(nameof(DatasetRequestFailure.Timeout), result);
        Assert.False(client.Complete("r1", "T1", "late"));
    }

    [Fact]
    public async Task Send_failures_are_reported_and_cleaned_up()
    {
        var client = Client();
        Exception? seen = null;
        var thrown = await client.RequestAsync("r1", null, _ => throw new InvalidOperationException(),
            reply => reply, (f, ex) => { seen = ex; return f.ToString(); }, CancellationToken.None);
        var none = await client.RequestAsync("r2", null, _ => Task.FromResult(false),
            reply => reply, (f, _) => f.ToString(), CancellationToken.None);

        Assert.Equal(nameof(DatasetRequestFailure.SendFailed), thrown);
        Assert.IsType<InvalidOperationException>(seen);
        Assert.Equal(nameof(DatasetRequestFailure.NoTransport), none);
        Assert.Equal(0, client.PendingCount);
    }
}
