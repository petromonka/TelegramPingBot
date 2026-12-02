using System.Text.Json;

internal sealed class OutageTimer(string path)
{
    private sealed record Outage(DateTimeOffset Start, DateTimeOffset? End);
    private DateTimeOffset? firstMiss;
    private readonly Coverage coverage = new(Path.Combine(Path.GetDirectoryName(path)!, "coverage.json"));
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");

    private List<Outage> history = File.Exists(path)
        ? JsonSerializer.Deserialize<List<Outage>>(File.ReadAllText(path))
            ?? throw new JsonException("Expected an array of outages.")
        : [];

    public string? Observe(bool reachable, DateTimeOffset now)
    {
        if (coverage.Observe(now) || reachable) firstMiss = null;
        var cutoff = now.AddYears(-1);
        var latest = history.LastOrDefault();
        bool ongoing = latest is { End: null };
        bool expired = history.Count > 0 && history[0].End <= cutoff;
        bool confirmed = !reachable && !ongoing && firstMiss.HasValue;
        if (!reachable && !ongoing) firstMiss ??= now;
        if (!expired && !confirmed && !(reachable && ongoing)) return null;

        var updated = history.Where(o => o.End is null || o.End > cutoff).ToList();
        string? message = null;
        if (confirmed)
        {
            updated.Add(new Outage(firstMiss!.Value, null));
            firstMiss = null;
            message = "⚠️ The house device is unreachable. Possible power outage.";
        }
        else if (reachable && ongoing)
        {
            updated[^1] = latest! with { End = now };
            var unknown = coverage.Unknown(latest.Start, now);
            message = $"✅ The house device is reachable again. Observed outage: {Duration(now - latest.Start - unknown)}.";
            if (unknown > TimeSpan.Zero) message += $" Monitoring gap: {Duration(unknown)}.";
        }

        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(updated));
        File.Move(path + ".tmp", path, overwrite: true);
        history = updated;
        return message;
    }

    private static DateTimeOffset Midnight(DateTime localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate, DateTimeKind.Unspecified), Kyiv);

    private (int Count, TimeSpan Total, TimeSpan Longest) Summary(DateTimeOffset from, DateTimeOffset to)
    {
        int count = 0;
        TimeSpan total = TimeSpan.Zero, longest = TimeSpan.Zero;
        foreach (var outage in history)
        {
            var start = outage.Start > from ? outage.Start : from;
            var end = outage.End is { } recovered && recovered < to ? recovered : to;
            if (end <= start) continue;
            var duration = end - start - coverage.Unknown(start, end);
            if (duration <= TimeSpan.Zero) continue;
            count++;
            total += duration;
            if (duration > longest) longest = duration;
        }
        return (count, total, longest);
    }

    private static string UADuration(TimeSpan span) => span.TotalSeconds <= 0 ? "0 хв"
        : span.TotalMinutes < 1 ? "менше хвилини"
        : span.TotalHours < 1 ? $"{span.Minutes} хв" : $"{(long)span.TotalHours} год {span.Minutes} хв";

    public string Stats(DateTimeOffset now)
    {
        var today = TimeZoneInfo.ConvertTime(now, Kyiv).Date;
        var from = Midnight(today.AddDays(-29));
        var month = Summary(from, now);
        var day = Summary(Midnight(today), now);
        int affected = Enumerable.Range(0, 30).Count(i =>
            Summary(Midnight(today.AddDays(-i)), i == 0 ? now : Midnight(today.AddDays(1-i))).Count > 0);
        string text = $"Сьогодні: відключень — {day.Count}, без світла — {UADuration(day.Total)}.\nЗа 30 днів: відключень — {month.Count}, без світла — {UADuration(month.Total)}.\nДнів із відключеннями: {affected}. Найдовше: {UADuration(month.Longest)}.";
        if (history.LastOrDefault() is { End: null } active)
            text = $"Триває відключення: {UADuration(now - active.Start - coverage.Unknown(active.Start, now))}.\n" + text;
        var missing = coverage.Unknown(from, now);
        if (missing > TimeSpan.Zero) text += $"\nНемає даних: {UADuration(missing)}.";
        return text;
    }

    public string Week(DateTimeOffset now)
    {
        var today = TimeZoneInfo.ConvertTime(now, Kyiv).Date;
        var lines = new List<string> { "Без світла за останні 7 днів (Київ)" };
        for (int i = 6; i >= 0; i--)
        {
            var date = today.AddDays(-i);
            var start = Midnight(date);
            var end = i == 0 ? now : Midnight(date.AddDays(1));
            var missing = coverage.Unknown(start, end);
            lines.Add($"{date:dd.MM} — {UADuration(Summary(start, end).Total)}" +
                (missing > TimeSpan.Zero ? $" · немає даних: {UADuration(missing)}" : ""));
        }
        return string.Join("\n", lines);
    }
    private static string Duration(TimeSpan elapsed) => elapsed.TotalMinutes < 1 ? "less than a minute"
        : elapsed.TotalHours < 1 ? $"{elapsed.Minutes} min"
        : $"{(long)elapsed.TotalHours} h {elapsed.Minutes} min";
}
