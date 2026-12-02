using System.Text.Json;

internal sealed class Coverage(string path)
{
    internal sealed record Gap(DateTimeOffset Start, DateTimeOffset End);
    private sealed record Snapshot(DateTimeOffset? Last, List<Gap> Gaps);
    private Snapshot saved = File.Exists(path)
        ? JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path)) ?? throw new JsonException("Invalid monitoring checkpoint")
        : new(null, []);
    private DateTimeOffset? last;
    public IReadOnlyList<Gap> Gaps => saved.Gaps;

    public bool Observe(DateTimeOffset now)
    {
        var previous = last ?? saved.Last;
        bool gap = previous.HasValue && now - previous.Value > TimeSpan.FromSeconds(90);
        if (gap || saved.Last is null || now - saved.Last >= TimeSpan.FromMinutes(1))
        {
            var gaps = saved.Gaps.Where(g => g.End > now.AddYears(-1)).ToList();
            if (gap) gaps.Add(new(previous!.Value, now));
            var updated = new Snapshot(now, gaps);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(updated));
            File.Move(path + ".tmp", path, true);
            saved = updated;
        }
        last = now;
        return gap;
    }

    public TimeSpan Unknown(DateTimeOffset start, DateTimeOffset end)
    {
        long ticks = 0;
        foreach (var gap in Gaps)
        {
            var from = gap.Start > start ? gap.Start : start;
            var to = gap.End < end ? gap.End : end;
            if (to > from) ticks += (to - from).Ticks;
        }
        return TimeSpan.FromTicks(ticks);
    }
}
