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
    SubscriptionService Open(long? legacy = null) =>
        new(path, legacy, () => Task.FromResult(reachable), Send);
    void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }

    var service = Open(10);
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
