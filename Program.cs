using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

using var shutdown = new CancellationTokenSource();
using var termination = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    shutdown.Cancel();
});
Console.CancelKeyPress += (_, args) =>
{
    args.Cancel = true;
    shutdown.Cancel();
};

try
{
    var settings = BotSettings.Load(Environment.CurrentDirectory);
    var client = new TelegramBotClient(settings.Token);
    var keyboard = new ReplyKeyboardMarkup(new KeyboardButton[][] {
        [SubscriptionService.StatusButton, SubscriptionService.TodayButton],
        [SubscriptionService.WeekButton, SubscriptionService.MonthButton],
        [SubscriptionService.TotalButton]
    }) { ResizeKeyboard = true, IsPersistent = true };

    async Task<bool> PingDevice(CancellationToken token)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(settings.Address, TimeSpan.FromSeconds(5), cancellationToken: token);
            return reply.Status == IPStatus.Success;
        }
        catch (PingException) { return false; }
    }

    var directory = AppContext.BaseDirectory;
    var timer = new OutageTimer(Path.Combine(directory, "outages.json"));
    long.TryParse(Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID"), out var legacyId);
    var subscriptions = new SubscriptionService(Path.Combine(directory, "subscriptions.json"),
        legacyId, timer, PingDevice, (chat, text, token) =>
            client.SendMessage(chat, text, replyMarkup: keyboard, cancellationToken: token));

    Console.WriteLine($"Monitoring {settings.Address} for {subscriptions.Subscribers.Count} subscribers.");
    var monitor = new DeviceMonitor(timer, subscriptions, PingDevice);
    await monitor.Run(token => Poll(client, subscriptions, token), shutdown.Token);
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    Console.WriteLine("Monitor stopped.");
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
{
    Console.Error.WriteLine($"Cannot run monitor: {ex.Message}");
    Environment.ExitCode = 1;
}

static async Task Poll(TelegramBotClient client, SubscriptionService subscriptions, CancellationToken token)
{
    int offset = 0;
    while (!token.IsCancellationRequested)
    {
        Telegram.Bot.Types.Update[] updates;
        try
        {
            updates = await client.GetUpdates(offset: offset, timeout: 30,
                allowedUpdates: [UpdateType.Message], cancellationToken: token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Telegram polling failed: {ex.GetType().Name}. Retrying in five seconds.");
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            continue;
        }

        foreach (var update in updates)
        {
            token.ThrowIfCancellationRequested();
            if (update.Message is { Text: { } text, Chat.Type: ChatType.Private } message)
            {
                try { await subscriptions.HandleCommand(message.Chat.Id, text, token); }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Console.Error.WriteLine($"Could not process command for chat {message.Chat.Id}: {ex.GetType().Name}");
                }
            }
            offset = update.Id + 1;
        }
    }
}
