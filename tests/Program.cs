using System.Text.Json;

var directory = Path.Combine(Path.GetTempPath(), "TelegramPingBotTests-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "subscriptions.json");
    var messages = new List<(long Chat, string Text)>();
    bool reachable = true;
    long? failingChat = null;
    bool deliveryTimeout = false;
    Task Send(long chat, string text)
    {
        if (chat == failingChat)
        {
            if (deliveryTimeout) throw new TaskCanceledException("Simulated HTTP timeout");
            throw new IOException("Simulated delivery failure");
        }
        messages.Add((chat, text));
        return Task.CompletedTask;
    }
    var historyPath = Path.Combine(directory, "outages.json");
    var timer = new OutageTimer(historyPath);
    var start = DateTimeOffset.UnixEpoch;
    SubscriptionService Open(long? legacy = null) =>
        new(path, legacy, () => Task.FromResult(reachable), Send, () => timer.Stats(start.AddMinutes(81)));
    void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }

    Check(timer.Observe(true, start) is null, "healthy startup is quiet");
    Check(timer.Observe(false, start)!.Contains("unreachable"), "first missed check opens outage");
    timer = new OutageTimer(historyPath);
    Check(timer.Observe(false, start.AddMinutes(32)) is null, "ongoing outage stays quiet after restart");
    Check(timer.Stats(start.AddMinutes(32)).Contains("Current outage: 32 min"), "ongoing outage counted on demand");
    Check(timer.Observe(true, start.AddMinutes(72))!.Contains("1 h 12 min"), "recovery reports full observed outage");
    Check(timer.Observe(true, start.AddMinutes(73)) is null, "recovery is announced once");
    timer.Observe(false, start.AddMinutes(80));
    Check(timer.Observe(true, start.AddMinutes(81))!.Contains("1 min"), "next outage has its own timer");

    var service = Open(10);
    await service.HandleCommand(30, "/stats");
    Check(messages.Last().Chat == 30 && messages.Last().Text.Contains("1 h 13 min"), "stats command sums both outages");
    Check(timer.Stats(start.AddDays(30).AddMinutes(70)).Contains("Total downtime: 3 min"), "window clips partially overlapping outages");
    timer.Observe(true, start.AddDays(31));
    Check(JsonDocument.Parse(File.ReadAllText(historyPath)).RootElement.GetArrayLength() == 2, "history survives the monthly reporting window");
    Check(timer.Stats(start.AddDays(31)).StartsWith("No recorded outages"), "older history excluded from monthly stats");
    timer.Observe(true, start.AddYears(1).AddMinutes(81));
    Check(File.ReadAllText(historyPath) == "[]", "expired history removed from disk");
    await service.HandleCommand(20, "/start");
    Check(messages.Last().Chat == 20 && messages.Last().Text.Contains("reachable"), "start replies with current status");
    await service.HandleCommand(20, "/start");
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Select(m => m.Chat).Order().SequenceEqual(new long[] { 10, 20 }), "legacy and new accounts receive alerts without duplicates");

    service = Open(10);
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Count == 2, "subscriptions survive restart");
    await service.HandleCommand(10, "/stop");
    service = Open(10);
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Single().Chat == 20, "stopped legacy chat is not reimported on restart");

    reachable = false;
    await service.HandleCommand(30, "/status");
    Check(messages.Last().Chat == 30 && messages.Last().Text.Contains("unreachable"), "status reports failed ping");
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Single().Chat == 20, "status does not subscribe");

    await service.HandleCommand(30, "/start");
    failingChat = 20;
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Single().Chat == 30, "one failed recipient does not block others");
    deliveryTimeout = true;
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Single().Chat == 30, "delivery timeout does not terminate monitoring");
    failingChat = null;
    await service.HandleCommand(20, "/stop");
    await service.HandleCommand(30, "/stop");
    service = Open(10);
    messages.Clear();
    await service.Broadcast("outage");
    Check(messages.Count == 0, "empty subscriptions persist across restart");

    File.WriteAllText(path, "broken json");
    try { Open(); throw new Exception("Corrupt storage was silently discarded"); }
    catch (JsonException) { Console.WriteLine("PASS: corrupt storage is not silently overwritten"); }
    Check(File.ReadAllText(path) == "broken json", "corrupt file preserved");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
