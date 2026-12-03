using System.Net.NetworkInformation;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using Telegram.Bot.Types.Enums;

const int checkIntervalSeconds = 5;
BotSettings settings;
try
{
    settings = BotSettings.Load(Environment.CurrentDirectory);
}
catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    Environment.ExitCode = 1;
    return;
}
var internalAddress = settings.Address;

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) =>
{
    args.Cancel = true;
    shutdown.Cancel();
};
var cancellationToken = shutdown.Token;
var botClient = new TelegramBotClient(settings.Token);
long? legacyChatId = long.TryParse(Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID"), out long id)
    && id != 0 ? id : null;
string subscriptionsPath = Path.Combine(AppContext.BaseDirectory, "subscriptions.json");
SubscriptionService subscriptions;
OutageTimer outageTimer;
try
{
    outageTimer = new OutageTimer(Path.Combine(AppContext.BaseDirectory, "outages.json"));
    var keyboard = new ReplyKeyboardMarkup(new KeyboardButton[][] {
        [SubscriptionService.StatusButton, SubscriptionService.TodayButton],
        [SubscriptionService.WeekButton, SubscriptionService.MonthButton],
        [SubscriptionService.TotalButton]
    }) { ResizeKeyboard = true, IsPersistent = true };
    subscriptions = new SubscriptionService(subscriptionsPath, legacyChatId,
        async () => outageTimer.Status(await PingAddress(internalAddress), DateTimeOffset.UtcNow),
        async (chatId, message) =>
            await botClient.SendMessage(chatId, message, replyMarkup: keyboard, cancellationToken: cancellationToken),
        () => outageTimer.Stats(DateTimeOffset.UtcNow), () => outageTimer.Week(DateTimeOffset.UtcNow),
        () => outageTimer.Today(DateTimeOffset.UtcNow), () => outageTimer.Total(DateTimeOffset.UtcNow));
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine($"Cannot load bot data from {AppContext.BaseDirectory}: {exception.Message}");
    return;
}

Console.WriteLine($"Starting ping monitor. Subscriptions: {subscriptionsPath}");
int offset = 0;
DateTime nextCheck = DateTime.UtcNow;
try
{
    while (!cancellationToken.IsCancellationRequested)
    {
        try
        {
            // Short long-poll keeps monitoring active even when no commands arrive.
            var updates = await botClient.GetUpdates(offset: offset, timeout: 1,
                allowedUpdates: [UpdateType.Message], cancellationToken: cancellationToken);
            foreach (var update in updates)
            {
                if (update.Message is { Text: { } text } message && message.Chat.Type == ChatType.Private)
                {
                    try
                    {
                        await subscriptions.HandleCommand(message.Chat.Id, text);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        Console.Error.WriteLine($"Could not process command for chat {message.Chat.Id}: {exception.GetType().Name}");
                    }
                }
                offset = update.Id + 1;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Telegram polling failed: {exception.GetType().Name}. Retrying in five seconds.");
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        }

        if (DateTime.UtcNow >= nextCheck)
        {
            bool isAlive = await PingAddress(internalAddress);
            var notification = outageTimer.Observe(isAlive, DateTimeOffset.UtcNow);
            if (notification is not null)
                await subscriptions.Broadcast(notification, cancellationToken);
            else if (isAlive)
                Console.WriteLine($"{DateTime.Now}: {internalAddress} is reachable.");
            nextCheck = DateTime.UtcNow.AddSeconds(checkIntervalSeconds);
        }
    }
}
catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
{
    Console.WriteLine("Monitor stopped.");
}

static async Task<bool> PingAddress(System.Net.IPAddress address)
{
    try
    {
        using var ping = new Ping();
        PingReply reply = await ping.SendPingAsync(address, 5000);
        return reply.Status == IPStatus.Success;
    }
    catch (PingException) { return false; }
}
