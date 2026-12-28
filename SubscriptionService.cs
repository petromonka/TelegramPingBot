using System.Collections.Immutable;

internal sealed class SubscriptionService
{
    public const string StatusButton = "💡 Чи є світло?";
    public const string TodayButton = "🕒 Сьогодні";
    public const string WeekButton = "📅 За тиждень";
    public const string MonthButton = "📊 За місяць";
    public const string TotalButton = "⏱ Загалом без світла";

    private readonly string path;
    private readonly OutageTimer timer;
    private readonly Func<CancellationToken, Task<bool>> ping;
    private readonly Func<long, string, CancellationToken, Task> send;
    private readonly TimeProvider clock;
    private volatile ImmutableHashSet<long> chats;

    public SubscriptionService(string path, long? legacyChatId, OutageTimer timer,
        Func<CancellationToken, Task<bool>> ping, Func<long, string, CancellationToken, Task> send,
        TimeProvider? clock = null)
    {
        this.path = path;
        this.timer = timer;
        this.ping = ping;
        this.send = send;
        this.clock = clock ?? TimeProvider.System;
        var initial = legacyChatId is { } id && id != 0 ? ImmutableHashSet.Create(id) : ImmutableHashSet<long>.Empty;
        chats = JsonFile.Read(path, initial);
        if (!File.Exists(path)) JsonFile.Save(path, chats);
    }

    public async Task HandleCommand(long chatId, string text, CancellationToken token = default)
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
        if (command is "/start" or "/stop")
        {
            var updated = command == "/start" ? chats.Add(chatId) : chats.Remove(chatId);
            if (updated != chats)
            {
                JsonFile.Save(path, updated);
                chats = updated;
            }
        }

        var reports = timer.Reports;
        var now = clock.GetUtcNow();
        var reply = command switch
        {
            "/start" => "Сповіщення увімкнено.\n" + await Status(),
            "/stop" => "Сповіщення вимкнено. Щоб увімкнути знову, надішли /start.",
            "/status" => await Status(),
            "/today" => reports.Today(now),
            "/stats" => reports.Stats(now),
            "/total" => reports.Total(now),
            "/week" => reports.Week(now),
            _ => "Обери кнопку нижче. Команди: /status, /today, /week, /stats, /total. Сповіщення: /start або /stop."
        };
        await send(chatId, reply, token);

        async Task<string> Status()
        {
            var reachable = await ping(token);
            return timer.Reports.Status(reachable, clock.GetUtcNow());
        }
    }

    public ImmutableHashSet<long> Subscribers => chats;

    public async Task Broadcast(string message, IEnumerable<long> recipients, CancellationToken cancellationToken = default)
    {
        foreach (long chatId in recipients)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!chats.Contains(chatId)) continue;
            try { await send(chatId, message, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Could not notify chat {chatId}: {exception.GetType().Name}");
            }
        }
    }

}
