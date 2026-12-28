using System.Threading.Channels;

internal sealed class DeviceMonitor(OutageTimer timer, SubscriptionService subscriptions,
    Func<CancellationToken, Task<bool>> ping)
{
    private readonly Channel<Alert> alerts = Channel.CreateUnbounded<Alert>(
        new UnboundedChannelOptions { SingleWriter = true, SingleReader = true });

    private sealed record Alert(string Text, IReadOnlySet<long> Recipients);

    public async Task Run(Func<CancellationToken, Task> poll, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task[] workers = [Monitor(lifetime.Token), Deliver(lifetime.Token), poll(lifetime.Token)];
        await Task.WhenAny(workers);
        await lifetime.CancelAsync();
        await Task.WhenAll(workers);
    }

    private async Task Monitor(CancellationToken token)
    {
        using var ticks = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            await Check(token);
        } while (await ticks.WaitForNextTickAsync(token));
    }

    internal async Task Check(CancellationToken token)
    {
        var reachable = await ping(token);
        var message = timer.Observe(reachable, DateTimeOffset.UtcNow);
        if (message != null)
            await alerts.Writer.WriteAsync(new(message, subscriptions.Subscribers), token);
    }

    internal async Task Deliver(CancellationToken token)
    {
        await foreach (var alert in alerts.Reader.ReadAllAsync(token))
            await subscriptions.Broadcast(alert.Text, alert.Recipients, token);
    }
}
