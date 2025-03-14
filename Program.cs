
using System.Net.NetworkInformation;
using Telegram.Bot;

string internalAddress = "192.168.3.21";
string telegramToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN");
long chatId = long.Parse(Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID"));
int checkIntervalSeconds = 5;

if (string.IsNullOrEmpty(telegramToken) || chatId == 0)
{
    Console.WriteLine("Telegram bot token or chat ID is not set in environment variables.");
    return;
}

var botClient = new TelegramBotClient(telegramToken);

Console.WriteLine("Starting ping monitor...");

while (true)
{
    bool isAlive = PingAddress(internalAddress);

    if (!isAlive)
    {
        string message = $"⚠️ Service at {internalAddress} is unreachable!";
        using var _ = botClient.SendMessage(chatId, message);
        Console.WriteLine("Alert sent to Telegram.");
    }
    else
    {
        Console.WriteLine($"{DateTime.Now}: {internalAddress} is reachable.");
    }

    await Task.Delay(checkIntervalSeconds * 1000);
}

static bool PingAddress(string address)
{
    try
    {
        using var ping = new Ping();
        PingReply reply = ping.Send(address, 5000); // 5-second timeout
        return reply.Status == IPStatus.Success;
    }
    catch
    {
        return false;
    }
}
