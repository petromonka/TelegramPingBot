using System.Text.Json;

public sealed class SubscriptionService
{
    private readonly string path;
    public const string StatusButton = "💡 Чи є світло?";
    public const string TodayButton = "🕒 Сьогодні";
    public const string WeekButton = "📅 За тиждень";
    public const string MonthButton = "📊 За місяць";
    public const string TotalButton = "⏱ Загалом без світла";
    private readonly Func<string> total;
    private readonly Func<Task<string>> checkStatus;
    private readonly Func<string> today;
    private readonly Func<string> stats;
    private readonly Func<string> week;
    private readonly Func<long, string, Task> send;
    private HashSet<long> chats;

    // Called serially by the polling loop, so updates and broadcasts cannot race.
    public SubscriptionService(string path, long? legacyChatId,
        Func<Task<string>> checkStatus, Func<long, string, Task> send, Func<string> stats, Func<string> week, Func<string> today, Func<string> total)
    {
        this.path = path;
        this.checkStatus = checkStatus;
        this.send = send;
        this.stats = stats;
        this.week = week;
        this.today = today;
        this.total = total;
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
        var command = text.Trim() switch
        {
            StatusButton => "/status",
            TodayButton => "/today",
            WeekButton => "/week",
            MonthButton => "/stats",
            TotalButton => "/total",
            var input => input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Split('@')[0].ToLowerInvariant()
        };
        switch (command)
        {
            case "/start":
                ChangeSubscription(chatId, subscribe: true);
                await send(chatId, "Сповіщення увімкнено.\n" + await checkStatus());
                break;
            case "/stop":
                ChangeSubscription(chatId, subscribe: false);
                await send(chatId, "Сповіщення вимкнено. Щоб увімкнути знову, надішли /start.");
                break;
            case "/status":
                await send(chatId, await checkStatus());
                break;
            case "/today":
                await send(chatId, today());
                break;
            case "/stats":
                await send(chatId, stats());
                break;
            case "/total":
                await send(chatId, total());
                break;
            case "/week":
                await send(chatId, week());
                break;
            default:
                await send(chatId, "Обери кнопку нижче. Команди: /status, /today, /week, /stats, /total. Сповіщення: /start або /stop.");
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
