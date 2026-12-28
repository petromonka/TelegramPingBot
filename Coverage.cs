internal sealed record Gap(DateTimeOffset Start, DateTimeOffset End);

internal sealed record Coverage(DateTimeOffset? Last, IReadOnlyList<Gap> Gaps)
{
    public Coverage Checkpoint(DateTimeOffset? previous, DateTimeOffset now, out bool interrupted)
    {
        interrupted = now - previous > TimeSpan.FromSeconds(90);
        if (interrupted)
            return new(now, [.. Retained(now), new Gap(previous!.Value, now)]);

        return Last is null || now - Last >= TimeSpan.FromMinutes(1)
            ? new(now, Retained(now)) : this;
    }

    private IReadOnlyList<Gap> Retained(DateTimeOffset now)
    {
        var cutoff = now.AddYears(-1);
        return Gaps.Count > 0 && Gaps[0].End <= cutoff
            ? Gaps.Where(g => g.End > cutoff).ToArray() : Gaps;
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
