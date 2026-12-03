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
        new(path, legacy, () => Task.FromResult(timer.Status(reachable, start)), Send, () => timer.Stats(start.AddMinutes(81)), () => timer.Week(start.AddMinutes(81)), () => timer.Today(start.AddMinutes(81)), () => timer.Total(start.AddMinutes(81)));
    void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }

    Check(timer.Observe(true, start) is null, "healthy startup is quiet");
    Check(timer.Observe(false, start.AddSeconds(1)) is null && timer.Observe(true, start.AddSeconds(2)) is null, "isolated failure is quiet");
    timer.Observe(false, start.AddSeconds(3));
    Check(timer.Observe(false, start.AddSeconds(8))!.Contains("не відповідає"), "second missed check confirms outage");
    timer = new OutageTimer(historyPath);
    for (int minute = 1; minute < 72; minute++) timer.Observe(false, start.AddMinutes(minute));
    Check(timer.Observe(false, start.AddMinutes(71).AddSeconds(5)) is null, "ongoing outage stays quiet after restart");
    Check(timer.Stats(start.AddMinutes(72)).Contains("Триває відключення: 1 год 11 хв"), "ongoing outage counted on demand");
    Check(timer.Observe(true, start.AddMinutes(72).AddSeconds(3)) == "✅ Світло повернулося. Без світла: 1 год 12 хв.", "recovery is in Ukrainian and counts from first missed check");
    Check(timer.Observe(true, start.AddMinutes(73)) is null, "recovery is announced once");
    timer.Observe(false, start.AddMinutes(80));
    timer.Observe(false, start.AddMinutes(80).AddSeconds(5));
    Check(timer.Observe(true, start.AddMinutes(81))!.Contains("1 хв"), "next outage has its own timer");

    var service = Open(10);
    await service.HandleCommand(30, SubscriptionService.TotalButton);
    Check(messages.Last().Text.Contains("1 год 13 хв") && messages.Last().Text.Contains("Відключень: 2"), "total button sums stored outages");
    Check(timer.Total(start.AddYears(1).AddMinutes(80)).Contains("1 хв"), "annual total clips to the retained year");
    await service.HandleCommand(30, "/stats");
    Check(messages.Last().Chat == 30 && messages.Last().Text.Contains("1 год 13 хв"), "stats command sums both outages");
    await service.HandleCommand(30, "/week");
    Check(messages.Last().Text.Split('\n').Length == 8 && messages.Last().Text.Contains("немає даних"), "week shows seven days and gap");
    timer.Observe(true, start.AddDays(31));
    Check(JsonDocument.Parse(File.ReadAllText(historyPath)).RootElement.GetArrayLength() == 2, "history survives the monthly reporting window");
    Check(timer.Stats(start.AddDays(31)).Contains("За 30 днів: відключень — 0"), "older history excluded from monthly stats");
    timer.Observe(true, start.AddYears(1).AddMinutes(81));
    Check(File.ReadAllText(historyPath) == "[]", "expired history removed from disk");
    var subdir = Directory.CreateDirectory(Path.Combine(directory, "midnight"));
    var secondPath = Path.Combine(subdir.FullName, "outages.json");
    var midnight = new DateTimeOffset(2026, 12, 1, 22, 0, 0, TimeSpan.Zero);
    var second = new OutageTimer(secondPath);
    second.Observe(false, midnight.AddMinutes(-1));
    second.Observe(false, midnight.AddSeconds(-55));
    second.Observe(false, midnight);
    second.Observe(false, midnight.AddMinutes(1));
    Check(second.Week(midnight.AddMinutes(1)).Contains("01.12 — 1 хв\n02.12 — 1 хв"), "outage splits at Kyiv midnight");
    second = new OutageTimer(secondPath);
    var recovery = second.Observe(true, midnight.AddMinutes(61));
    Check(recovery!.Contains("Без світла: 2 хв") && recovery.Contains("Перерва в моніторингу: 1 год 0 хв"), "restart gap excluded from recovery");
    Check(second.Stats(midnight.AddMinutes(61)).Contains("Немає даних: 1 год 0 хв"), "monthly report identifies missing coverage");
    Check(second.Total(midnight.AddMinutes(61)).Contains("2 хв"), "annual total excludes monitoring gap");
    var monthBoundary = new DateTimeOffset(2027, 1, 31, 22, 0, 0, TimeSpan.Zero);
    var monthly = new OutageTimer(Path.Combine(Directory.CreateDirectory(Path.Combine(directory, "months")).FullName, "outages.json"));
    monthly.Observe(false, monthBoundary.AddMinutes(-1));
    monthly.Observe(false, monthBoundary.AddSeconds(-55));
    monthly.Observe(false, monthBoundary);
    var monthlyReport = monthly.Total(monthBoundary.AddMinutes(1));
    Check(monthlyReport.Contains("Загалом без світла: 2 хв") && monthlyReport.Contains("лютий 2027 — 1 хв\nсічень 2027 — 1 хв") && monthlyReport.Contains("грудень 2026 — 0 хв"), "monthly totals split ongoing outages at Kyiv midnight and include empty months");
    var timeline = second.Today(midnight.AddMinutes(61));
    Check(timeline.Contains("00:00–00:01 · без світла") && timeline.Contains("00:01–01:01 · немає даних"), "timeline splits outage at midnight and excludes missing coverage");
    Check(second.Status(true, midnight.AddMinutes(61)).Contains("перевірено о 01:01") && second.Status(true, midnight.AddMinutes(61)).Contains("00:01–01:01"), "fresh status shows Kyiv time and recent gap");
    second.Observe(false, midnight.AddMinutes(62));
    Check(second.Observe(false, midnight.AddMinutes(62).AddSeconds(5))!.Contains("світло було 1 хв"), "outage includes continuously observed powered interval");
    second.Observe(true, midnight.AddMinutes(63));
    second.Observe(false, midnight.AddMinutes(80));
    Check(!second.Observe(false, midnight.AddMinutes(80).AddSeconds(5))!.Contains("світло було"), "unknown period suppresses powered interval");
    foreach (var (button, command) in new[] { (SubscriptionService.StatusButton, "/status"), (SubscriptionService.TodayButton, "/today"), (SubscriptionService.WeekButton, "/week"), (SubscriptionService.MonthButton, "/stats") })
    {
        await service.HandleCommand(30, command);
        var expected = messages.Last();
        await service.HandleCommand(30, button);
        Check(messages.Last() == expected, $"{button} matches {command}");
    }
    await service.HandleCommand(20, "/start");
    Check(messages.Last().Chat == 20 && messages.Last().Text.Contains("Світло є"), "start replies with current status");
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
    Check(messages.Last().Chat == 30 && messages.Last().Text.Contains("не відповідає"), "status reports failed ping");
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
