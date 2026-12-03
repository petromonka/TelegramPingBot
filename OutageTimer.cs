using System.Text.Json;

internal sealed class OutageTimer(string path)
{
    private sealed record Outage(DateTimeOffset Start, DateTimeOffset? End);
    private DateTimeOffset? firstMiss;
    private DateTimeOffset? observedRecovery;
    private readonly Coverage coverage = new(Path.Combine(Path.GetDirectoryName(path)!, "coverage.json"));
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "FLE Standard Time" : "Europe/Kyiv");
    private static readonly string[] MonthNames =
    [
        "січень", "лютий", "березень", "квітень", "травень", "червень",
        "липень", "серпень", "вересень", "жовтень", "листопад", "грудень"
    ];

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
            var lostAt = updated[^1].Start;
            message = $"🔴 Пристрій не відповідає з {Clock(lostAt)}. Можливе відключення світла.";
            if (observedRecovery is { } since && coverage.Unknown(since, now) == TimeSpan.Zero)
                message += $" Перед цим світло було {UADuration(lostAt - since)}.";
        }
        else if (reachable && ongoing)
        {
            updated[^1] = latest! with { End = now };
            observedRecovery = now;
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

    private static string Clock(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Kyiv).ToString("HH:mm");

    public string Status(bool reachable, DateTimeOffset now)
    {
        string result = (reachable ? "🟢 Світло є" : "🔴 Пристрій не відповідає") + $" · перевірено о {Clock(now)} (Київ).";
        if (coverage.Gaps.LastOrDefault() is { } gap && now - gap.End < TimeSpan.FromHours(1))
            result += $"\nОстання перерва моніторингу: {Clock(gap.Start)}–{Clock(gap.End)}.";
        return result;
    }

    public string Today(DateTimeOffset now)
    {
        var date = TimeZoneInfo.ConvertTime(now, Kyiv).Date;
        var midnight = Midnight(date);
        var events = new List<(DateTimeOffset Start, string Text)>();
        void Add(DateTimeOffset from, DateTimeOffset to, string label, bool ongoing = false)
        {
            if (to <= from) return;
            events.Add((from, $"{Clock(from)}–{(ongoing ? "зараз" : Clock(to))} · {label} · {UADuration(to - from)}"));
        }
        var gaps = coverage.Gaps.Where(g => g.End > midnight && g.Start < now).ToList();
        foreach (var gap in gaps)
            Add(gap.Start < midnight ? midnight : gap.Start, gap.End > now ? now : gap.End, "немає даних");
        foreach (var outage in history.Where(o => o.End is null || o.End > midnight))
        {
            var from = outage.Start < midnight ? midnight : outage.Start;
            var to = outage.End ?? now;
            foreach (var gap in gaps.Where(g => g.End > from && g.Start < to))
            {
                Add(from, gap.Start, "без світла");
                from = gap.End;
            }
            Add(from, to, "без світла", outage.End is null);
        }
        var lines = events.OrderBy(e => e.Start).Select(e => e.Text).ToList();
        if (lines.Count == 0) lines.Add("Відключень і перерв моніторингу не зафіксовано.");
        if (lines.Count > 60) lines = ["Показано останні 60 проміжків.", .. lines.TakeLast(60)];
        return $"Сьогодні, {date:dd.MM} (Київ)\n" + string.Join("\n", lines);
    }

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

    public string Total(DateTimeOffset now)
    {
        var cutoff = now.AddYears(-1);
        var summary = Summary(cutoff, now);
        var total = summary.Total;
        string duration = total.Days > 0
            ? $"{total.Days} д. {total.Hours} год {total.Minutes} хв"
            : UADuration(total);
        var lines = new List<string> {
            $"⏱ Загалом без світла: {duration}",
            $"За збереженими даними за останній рік. Відключень: {summary.Count}.",
            "", "За місяцями (Київ):"
        };
        var local = TimeZoneInfo.ConvertTime(now, Kyiv);
        var month = new DateTime(local.Year, local.Month, 1);
        var end = now;
        while (end > cutoff)
        {
            var start = Midnight(month);
            var from = start < cutoff ? cutoff : start;
            if (from < end)
                lines.Add($"{MonthNames[month.Month - 1]} {month.Year} — {UADuration(Summary(from, end).Total)}");
            end = start;
            month = month.AddMonths(-1);
        }
        return string.Join("\n", lines);
    }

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
