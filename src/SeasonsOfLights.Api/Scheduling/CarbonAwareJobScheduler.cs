using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using SeasonsOfLights.Api.Carbon;
using SeasonsOfLights.Api.Telemetry;

namespace SeasonsOfLights.Api.Scheduling;

/// <summary>
/// Runs deferrable AI jobs in the cleanest forecast window before their deadline.
/// The deadline always wins: with no forecast, or no time to wait, a job runs right away.
/// </summary>
public sealed class CarbonAwareJobScheduler : BackgroundService
{
    public const string EmissionsMetricName = "seasons.jobs.emissions.estimated";
    public const string AvoidedMetricName = "seasons.jobs.emissions.avoided";

    private readonly Dictionary<string, IDeferrableJob> _jobs;
    private readonly ICarbonForecastSource _forecasts;
    private readonly JobLedger _ledger;
    private readonly TimeProvider _time;
    private readonly ILogger<CarbonAwareJobScheduler> _logger;
    private readonly Channel<JobRun> _queue = Channel.CreateUnbounded<JobRun>();
    private readonly Counter<double> _emissions;
    private readonly Counter<double> _avoided;

    public CarbonAwareJobScheduler(
        IEnumerable<IDeferrableJob> jobs,
        ICarbonForecastSource forecasts,
        JobLedger ledger,
        TimeProvider time,
        IMeterFactory meterFactory,
        ILogger<CarbonAwareJobScheduler> logger)
    {
        _jobs = jobs.ToDictionary(j => j.Name, StringComparer.OrdinalIgnoreCase);
        _forecasts = forecasts;
        _ledger = ledger;
        _time = time;
        _logger = logger;

        var meter = meterFactory.Create(SeasonsTelemetry.Name);
        _emissions = meter.CreateCounter<double>(EmissionsMetricName, "g", "Estimated CO2e emitted by deferrable jobs.");
        _avoided = meter.CreateCounter<double>(AvoidedMetricName, "g", "Estimated CO2e avoided by waiting for a cleaner window.");
    }

    public IReadOnlyCollection<string> JobNames => _jobs.Keys;

    public bool IsKnownJob(string name) => _jobs.ContainsKey(name);

    /// <summary>Plans the job for the cleanest window before <paramref name="deadline"/> and queues it.</summary>
    public async Task<JobRun> ScheduleAsync(string jobName, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        var job = _jobs[jobName];
        var now = _time.GetUtcNow();
        var forecast = await _forecasts.GetForecastAsync(now, deadline, cancellationToken);
        var plan = CarbonAwarePlanner.Plan(now, deadline, job.EstimatedDuration, forecast);

        var run = _ledger.Add(new JobRun(job.Name, now, deadline, plan));
        _logger.LogInformation(
            "Scheduled {Job} for {StartAt:u} ({Reason}) Expected {Expected} gCO2e/kWh vs. {Now} now.",
            job.Name, plan.StartAt, plan.Reason, plan.ExpectedGramsPerKwh, plan.RunNowGramsPerKwh);

        await _queue.Writer.WriteAsync(run, cancellationToken);
        return run;
    }

    /// <summary>Runs the job immediately: the baseline to compare scheduled runs against.</summary>
    public async Task<JobRun> RunNowAsync(string jobName, CancellationToken cancellationToken)
    {
        var job = _jobs[jobName];
        var now = _time.GetUtcNow();
        var forecast = await _forecasts.GetForecastAsync(now, now + job.EstimatedDuration, cancellationToken);
        var intensityNow = CarbonAwarePlanner.AverageIntensity(forecast?.Points ?? [], now, job.EstimatedDuration);

        var run = _ledger.Add(new JobRun(
            job.Name, now, now + job.EstimatedDuration,
            new CarbonPlan(now, intensityNow, intensityNow, "Run now requested, without carbon-aware scheduling.")));

        await RunJobAsync(job, run, scheduled: false, cancellationToken);
        return run;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        List<Task> waiting = [];
        try
        {
            await foreach (var run in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                waiting.RemoveAll(t => t.IsCompleted);
                waiting.Add(RunWhenCleanestAsync(run, stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        await Task.WhenAll(waiting);
    }

    private async Task RunWhenCleanestAsync(JobRun run, CancellationToken stoppingToken)
    {
        try
        {
            var wait = run.Plan.StartAt - _time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, _time, stoppingToken);
            }

            await RunJobAsync(_jobs[run.JobName], run, scheduled: true, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            run.MarkCancelled();
        }
    }

    private async Task RunJobAsync(IDeferrableJob job, JobRun run, bool scheduled, CancellationToken cancellationToken)
    {
        using var activity = SeasonsTelemetry.ActivitySource.StartActivity($"job {job.Name}");
        activity?.SetTag("seasons.job.scheduled", scheduled);
        activity?.SetTag("seasons.job.expected_gco2e_per_kwh", run.Plan.ExpectedGramsPerKwh);

        run.MarkStarted(_time.GetUtcNow());
        try
        {
            var outcome = await job.RunAsync(cancellationToken);
            run.MarkCompleted(_time.GetUtcNow(), outcome);
            RecordEmissions(run, scheduled);

            _logger.LogInformation(
                "{Job} finished: {Tokens} tokens, ~{WattHours:F3} Wh, ~{Grams:F3} gCO2e.",
                job.Name, outcome.Tokens, outcome.EstimatedWattHours, run.EstimatedGramsCo2e);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.MarkFailed(_time.GetUtcNow(), ex.Message);
            _logger.LogError(ex, "{Job} failed.", job.Name);
        }
    }

    private void RecordEmissions(JobRun run, bool scheduled)
    {
        var tags = new TagList { { "seasons.job", run.JobName }, { "seasons.job.scheduled", scheduled } };

        if (run.EstimatedGramsCo2e is { } grams)
        {
            _emissions.Add(grams, tags);
        }

        if (scheduled && run.RunNowGramsCo2e is { } baseline && run.EstimatedGramsCo2e is { } actual)
        {
            _avoided.Add(baseline - actual, tags);
        }
    }
}
