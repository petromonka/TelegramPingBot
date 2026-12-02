using System.Text.Json;

public sealed class SubscriptionService
{
    private readonly string path;
    private readonly Func<Task<bool>> checkStatus;
    private readonly Func<string> stats;
    private readonly Func<string> week;
    private readonly Func<long, string, Task> send;
    private HashSet<long> chats;

    // Called serially by the polling loop, so updates and broadcasts cannot race.
    public SubscriptionService(string path, long? legacyChatId,
        Func<Task<bool>> checkStatus, Func<long, string, Task> send, Func<string> stats, Func<string> week)
    {
        this.path = path;
        this.checkStatus = checkStatus;
        this.send = send;
        this.stats = stats;
        this.week = week;
        if (File.Exists(path))
        {
            chats = JsonSerializer.Deserialize<HashSet<long>>(File.ReadAllText(path))
                ?? throw new JsonException("Subscription file must contain an array of chat IDs.");
        }
        else
        {
            chats = legacyChatId is { } id && id != 0 ? [id] : [];
            Save(chats);
        }
    }

    public async Task HandleCommand(long chatId, string text)
    {
        var command = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Split('@')[0].ToLowerInvariant();
        switch (command)
        {
            case "/start":
                ChangeSubscription(chatId, subscribe: true);
                await send(chatId, "Subscribed to house alerts.\n" + await Status());
                break;
            case "/stop":
                ChangeSubscription(chatId, subscribe: false);
                await send(chatId, "Unsubscribed. Send /start to receive alerts again.");
                break;
            case "/status":
                await send(chatId, await Status());
                break;
            case "/stats":
                await send(chatId, stats());
                break;
            case "/week":
                await send(chatId, week());
                break;
            default:
                await send(chatId, "Use /start to subscribe, /status to check the house, /stats for monthly totals, /week for daily totals, or /stop to unsubscribe.");
                break;
        }
    }

    public async Task Broadcast(string message, CancellationToken cancellationToken = default)
    {
        foreach (long chatId in chats)
        {
            try { await send(chatId, message); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Could not notify chat {chatId}: {exception.GetType().Name}");
            }
        }
    }

    private async Task<string> Status() => await checkStatus()
        ? "✅ The house device is reachable."
        : "⚠️ The house device is unreachable (power or network may be down).";

    private void ChangeSubscription(long chatId, bool subscribe)
    {
        var updated = new HashSet<long>(chats);
        bool changed = subscribe ? updated.Add(chatId) : updated.Remove(chatId);
        if (!changed) return;
        Save(updated);
        chats = updated;
    }

    private void Save(HashSet<long> updated)
    {
        // Replace only after writing succeeds; keep the previous file on failure.
        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(updated));
        File.Move(temporaryPath, path, overwrite: true);
    }
}
