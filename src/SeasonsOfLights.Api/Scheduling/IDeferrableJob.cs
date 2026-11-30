namespace SeasonsOfLights.Api.Scheduling;

/// <summary>AI work that doesn't need to happen right now, so it can wait for a cleaner grid.</summary>
public interface IDeferrableJob
{
    /// <summary>The name used in the API, such as "summarize-tickets".</summary>
    string Name { get; }

    /// <summary>How long to plan for when looking for a clean window.</summary>
    TimeSpan EstimatedDuration { get; }

    Task<JobOutcome> RunAsync(CancellationToken cancellationToken);
}

public sealed record JobOutcome(
    string Summary,
    IReadOnlyList<string> Details,
    long Tokens,
    double EstimatedWattHours);
