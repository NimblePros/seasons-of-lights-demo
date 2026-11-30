namespace SeasonsOfLights.Api.Carbon;

/// <summary>When to run a job, and how clean the grid is expected to be compared with running it now.</summary>
public sealed record CarbonPlan(
    DateTimeOffset StartAt,
    double? ExpectedGramsPerKwh,
    double? RunNowGramsPerKwh,
    string Reason)
{
    /// <summary>How much lower the expected carbon intensity is than running now (0.25 = 25% lower).</summary>
    public double? Reduction =>
        ExpectedGramsPerKwh is { } expected && RunNowGramsPerKwh is > 0 and var now
            ? 1 - expected / now
            : null;
}

/// <summary>Finds the cleanest window for a job that must finish by its deadline.</summary>
public static class CarbonAwarePlanner
{
    public static CarbonPlan Plan(
        DateTimeOffset now,
        DateTimeOffset deadline,
        TimeSpan duration,
        CarbonForecast? forecast)
    {
        var points = forecast?.Points.OrderBy(p => p.Timestamp).ToList() ?? [];
        var runNow = AverageIntensity(points, now, duration);

        // No forecast means no way to do better, so don't risk the deadline by waiting.
        if (runNow is null)
        {
            return new(now, null, null, "No forecast available, so running now.");
        }

        if (now + duration > deadline)
        {
            return new(now, runNow, runNow, "Not enough time before the deadline to wait, so running now.");
        }

        var best = (StartAt: now, Grams: runNow.Value);

        // Try starting at the beginning of each forecast period that lets the job finish before the deadline.
        foreach (var point in points.Where(p => p.Timestamp > now && p.Timestamp + duration <= deadline))
        {
            if (AverageIntensity(points, point.Timestamp, duration) is { } grams && grams < best.Grams)
            {
                best = (point.Timestamp, grams);
            }
        }

        return best.StartAt == now
            ? new(now, runNow, runNow, "Now is already the cleanest time before the deadline.")
            : new(best.StartAt, best.Grams, runNow, "Waiting for a cleaner window before the deadline.");
    }

    /// <summary>Time-weighted average intensity over [start, start + duration), or null if the forecast doesn't cover it.</summary>
    internal static double? AverageIntensity(IReadOnlyList<CarbonIntensityPoint> points, DateTimeOffset start, TimeSpan duration)
    {
        var end = start + duration;
        double weighted = 0;
        TimeSpan covered = TimeSpan.Zero;

        foreach (var point in points)
        {
            var overlapStart = point.Timestamp > start ? point.Timestamp : start;
            var overlapEnd = point.EndsAt < end ? point.EndsAt : end;
            if (overlapEnd > overlapStart)
            {
                var overlap = overlapEnd - overlapStart;
                weighted += point.GramsPerKwh * overlap.TotalMinutes;
                covered += overlap;
            }
        }

        // Require the forecast to cover the whole window (allowing a minute of rounding).
        return covered >= duration - TimeSpan.FromMinutes(1) && covered > TimeSpan.Zero
            ? weighted / covered.TotalMinutes
            : null;
    }
}
