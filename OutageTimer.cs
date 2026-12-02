using System.Text.Json;

internal sealed class OutageTimer(string path)
{
    private sealed record Outage(DateTimeOffset Start, DateTimeOffset? End);

    private List<Outage> history = File.Exists(path)
        ? JsonSerializer.Deserialize<List<Outage>>(File.ReadAllText(path))
            ?? throw new JsonException("Expected an array of outages.")
        : [];

    public string? Observe(bool reachable, DateTimeOffset now)
    {
        var cutoff = now.AddYears(-1);
        var latest = history.LastOrDefault();
        bool ongoing = latest is { End: null };
        bool expired = history.Count > 0 && history[0].End <= cutoff;
        if (!expired && reachable != ongoing) return null;

        var updated = history.Where(o => o.End is null || o.End > cutoff).ToList();
        string? message = null;
        if (!reachable && !ongoing)
        {
            updated.Add(new Outage(now, null));
            message = "⚠️ The house device is unreachable. Possible power outage.";
        }
        else if (reachable && ongoing)
        {
            updated[^1] = latest! with { End = now };
            message = $"✅ The house device is reachable again. Observed outage: {Duration(now - latest.Start)}.";
        }

        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(updated));
        File.Move(path + ".tmp", path, overwrite: true);
        history = updated;
        return message;
    }

    public string Stats(DateTimeOffset now)
    {
        var cutoff = now.AddDays(-30);
        var durations = history.Where(o => o.End > cutoff || o.End is null)
            .Select(o => (o.End ?? now) - (o.Start < cutoff ? cutoff : o.Start)).ToList();
        if (durations.Count == 0) return "No recorded outages in the last 30 days.";
        string result = $"Last 30 days: {durations.Count} recorded outage(s). Total downtime: {Duration(TimeSpan.FromTicks(durations.Sum(d => d.Ticks)))}.";
        if (history[^1].End is null)
            result += $" Current outage: {Duration(now - history[^1].Start)} so far.";
        return result;
    }

    private static string Duration(TimeSpan elapsed) => elapsed.TotalMinutes < 1 ? "less than a minute"
        : elapsed.TotalHours < 1 ? $"{elapsed.Minutes} min"
        : $"{(long)elapsed.TotalHours} h {elapsed.Minutes} min";
}
