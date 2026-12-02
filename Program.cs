using System.Net.NetworkInformation;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;

const string internalAddress = "192.168.3.21";
const int checkIntervalSeconds = 5;
string? telegramToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN");

if (string.IsNullOrWhiteSpace(telegramToken))
{
    Console.Error.WriteLine("Set the TELEGRAM_BOT_TOKEN environment variable.");
    return;
}

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) =>
{
    args.Cancel = true;
    shutdown.Cancel();
};
var cancellationToken = shutdown.Token;
var botClient = new TelegramBotClient(telegramToken);
long? legacyChatId = long.TryParse(Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID"), out long id)
    && id != 0 ? id : null;
string subscriptionsPath = Path.Combine(AppContext.BaseDirectory, "subscriptions.json");
SubscriptionService subscriptions;
try
{
    subscriptions = new SubscriptionService(subscriptionsPath, legacyChatId,
        () => PingAddress(internalAddress),
        async (chatId, message) =>
            await botClient.SendMessage(chatId, message, cancellationToken: cancellationToken));
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine($"Cannot load or save subscriptions at {subscriptionsPath}: {exception.Message}");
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
            if (!isAlive)
                await subscriptions.Broadcast($"⚠️ Service at {internalAddress} is unreachable!", cancellationToken);
            else
                Console.WriteLine($"{DateTime.Now}: {internalAddress} is reachable.");
            nextCheck = DateTime.UtcNow.AddSeconds(checkIntervalSeconds);
        }
    }
}
catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
{
    Console.WriteLine("Monitor stopped.");
}

static async Task<bool> PingAddress(string address)
{
    try
    {
        using var ping = new Ping();
        PingReply reply = await ping.SendPingAsync(address, 5000);
        return reply.Status == IPStatus.Success;
    }
    catch (PingException) { return false; }
}
