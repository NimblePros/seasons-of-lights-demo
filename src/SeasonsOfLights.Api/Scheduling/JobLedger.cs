using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using SeasonsOfLights.Api.Carbon;

namespace SeasonsOfLights.Api.Scheduling;

[JsonConverter(typeof(JsonStringEnumConverter<JobStatus>))]
public enum JobStatus
{
    Waiting,
    Running,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>One scheduled (or run-now) execution of a job, and what it's estimated to have emitted.</summary>
public sealed class JobRun(string jobName, DateTimeOffset requestedAt, DateTimeOffset deadline, CarbonPlan plan)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string JobName { get; } = jobName;
    public DateTimeOffset RequestedAt { get; } = requestedAt;
    public DateTimeOffset Deadline { get; } = deadline;
    public CarbonPlan Plan { get; } = plan;

    public JobStatus Status { get; private set; } = JobStatus.Waiting;
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public JobOutcome? Outcome { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Estimated grams of CO2e for this run: estimated energy x expected grid intensity.</summary>
    public double? EstimatedGramsCo2e => Grams(Plan.ExpectedGramsPerKwh);

    /// <summary>What the same run would have emitted if it had started when it was requested.</summary>
    public double? RunNowGramsCo2e => Grams(Plan.RunNowGramsPerKwh);

    internal void MarkStarted(DateTimeOffset at) => (Status, StartedAt) = (JobStatus.Running, at);

    internal void MarkCompleted(DateTimeOffset at, JobOutcome outcome) =>
        (Status, CompletedAt, Outcome) = (JobStatus.Completed, at, outcome);

    internal void MarkFailed(DateTimeOffset at, string error) =>
        (Status, CompletedAt, Error) = (JobStatus.Failed, at, error);

    internal void MarkCancelled() => Status = JobStatus.Cancelled;

    private double? Grams(double? gramsPerKwh) =>
        Outcome is { } outcome && gramsPerKwh is { } intensity
            ? outcome.EstimatedWattHours / 1000 * intensity
            : null;
}

/// <summary>An in-memory record of job runs, so the API can show plans and results.</summary>
public sealed class JobLedger
{
    private readonly ConcurrentDictionary<Guid, JobRun> _runs = new();

    public JobRun Add(JobRun run)
    {
        _runs[run.Id] = run;
        return run;
    }

    public JobRun? Find(Guid id) => _runs.GetValueOrDefault(id);

    public IReadOnlyList<JobRun> All => [.. _runs.Values.OrderByDescending(r => r.RequestedAt)];
}
