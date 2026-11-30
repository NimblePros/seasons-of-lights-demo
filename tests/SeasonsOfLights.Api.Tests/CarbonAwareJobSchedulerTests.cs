using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SeasonsOfLights.Api.Carbon;
using SeasonsOfLights.Api.Scheduling;

namespace SeasonsOfLights.Api.Tests;

public sealed class CarbonAwareJobSchedulerTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 17, 30, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeJob _job = new();
    private readonly JobLedger _ledger = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly CarbonAwareJobScheduler _scheduler;

    public CarbonAwareJobSchedulerTests()
    {
        // Hourly from 17:00: the cleanest hour before the deadline starts at 20:00.
        var forecasts = Substitute.For<ICarbonForecastSource>();
        forecasts.GetForecastAsync(Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new CarbonForecast("test", "test",
            [
                .. new double[] { 500, 520, 480, 300, 350, 400, 420, 450, 460 }
                    .Select((grams, i) => new CarbonIntensityPoint(Now.AddMinutes(-30).AddHours(i), TimeSpan.FromHours(1), grams)),
            ]));

        _scheduler = new CarbonAwareJobScheduler(
            [_job], forecasts, _ledger, _time,
            _services.GetRequiredService<IMeterFactory>(),
            NullLogger<CarbonAwareJobScheduler>.Instance);
    }

    [Fact]
    public async Task Scheduled_jobs_wait_for_the_cleanest_window()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _scheduler.StartAsync(cancellationToken);

        var run = await _scheduler.ScheduleAsync(FakeJob.JobName, Now.AddHours(8), cancellationToken);
        run.Plan.StartAt.ShouldBe(Now.AddMinutes(150)); // 20:00

        _time.Advance(TimeSpan.FromHours(2)); // 19:30
        await Task.Delay(50, cancellationToken);
        _job.Runs.ShouldBe(0);
        run.Status.ShouldBe(JobStatus.Waiting);

        _time.Advance(TimeSpan.FromMinutes(30)); // 20:00
        await WaitUntil(() => run.Status == JobStatus.Completed);

        _job.Runs.ShouldBe(1);
        run.StartedAt.ShouldBe(Now.AddMinutes(150));
        run.EstimatedGramsCo2e!.Value.ShouldBe(2.0 / 1000 * 300, tolerance: 0.000001);
        run.RunNowGramsCo2e!.Value.ShouldBe(2.0 / 1000 * 510, tolerance: 0.000001);
    }

    [Fact]
    public async Task Run_now_runs_immediately_at_the_current_intensity()
    {
        var run = await _scheduler.RunNowAsync(FakeJob.JobName, TestContext.Current.CancellationToken);

        _job.Runs.ShouldBe(1);
        run.Status.ShouldBe(JobStatus.Completed);
        run.Plan.ExpectedGramsPerKwh.ShouldBe(510);
        run.EstimatedGramsCo2e.ShouldBe(run.RunNowGramsCo2e);
        _ledger.All.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_failing_job_is_recorded_as_failed()
    {
        _job.FailWith = new InvalidOperationException("Ollama is not running");

        var run = await _scheduler.RunNowAsync(FakeJob.JobName, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(JobStatus.Failed);
        run.Error.ShouldBe("Ollama is not running");
    }

    public async ValueTask DisposeAsync()
    {
        await _scheduler.StopAsync(CancellationToken.None);
        _scheduler.Dispose();
        await _services.DisposeAsync();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            DateTime.UtcNow.ShouldBeLessThan(timeout, "Timed out waiting for the job.");
            await Task.Delay(10);
        }
    }

    private sealed class FakeJob : IDeferrableJob
    {
        public const string JobName = "test-job";

        public int Runs { get; private set; }

        public Exception? FailWith { get; set; }

        public string Name => JobName;

        public TimeSpan EstimatedDuration => TimeSpan.FromHours(1);

        public Task<JobOutcome> RunAsync(CancellationToken cancellationToken)
        {
            Runs++;
            return FailWith is null
                ? Task.FromResult(new JobOutcome("Done.", [], Tokens: 1000, EstimatedWattHours: 2.0))
                : Task.FromException<JobOutcome>(FailWith);
        }
    }
}
