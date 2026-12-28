internal sealed record Outage(DateTimeOffset Start, DateTimeOffset? End);

internal sealed class OutageTimer
{
    private readonly string path;
    private readonly string coveragePath;
    private DateTimeOffset? previous;
    private DateTimeOffset? firstMiss;
    private DateTimeOffset? observedRecovery;
    private Coverage coverage;
    private IReadOnlyList<Outage> history;
    private volatile OutageReports reports;

    public OutageTimer(string path)
    {
        this.path = path;
        coveragePath = Path.Combine(Path.GetDirectoryName(path)!, "coverage.json");
        history = JsonFile.Read<Outage[]>(path, []);
        coverage = JsonFile.Read<Coverage>(coveragePath, new(null, []));
        previous = coverage.Last;
        reports = new(history, coverage);
    }

    // Only the monitor writes. Commands read one complete snapshot, even during a save.
    public OutageReports Reports => reports;

    public string? Observe(bool reachable, DateTimeOffset now)
    {
        var checkpoint = coverage.Checkpoint(previous, now, out var interrupted);
        bool gapsChanged = checkpoint.Gaps != coverage.Gaps;
        if (checkpoint != coverage)
        {
            JsonFile.Save(coveragePath, checkpoint);
            if (interrupted)
            {
                firstMiss = null;
                observedRecovery = null;
            }
            coverage = checkpoint;
        }
        previous = now;

        var cutoff = now.AddYears(-1);
        bool active = history.LastOrDefault() is { End: null };
        var lostAt = !reachable && !active ? firstMiss : null;
        firstMiss = !reachable && !active && lostAt is null ? now : null;
        bool recovered = reachable && active;
        bool expired = history.FirstOrDefault()?.End <= cutoff;
        if (lostAt is null && !recovered && !expired)
        {
            if (gapsChanged) reports = new(history, coverage);
            return null;
        }
        var updated = history.Where(o => o.End is null || o.End > cutoff).ToList();
        if (lostAt is { } start) updated.Add(new(start, null));
        if (recovered) updated[^1] = updated[^1] with { End = now };
        JsonFile.Save(path, updated);
        history = updated;
        reports = new(history, coverage);

        if (lostAt.HasValue) return OutageReports.Loss(lostAt.Value, observedRecovery);
        if (!recovered) return null;
        observedRecovery = now;
        return reports.Recovery(history[^1].Start, now);
    }
}
