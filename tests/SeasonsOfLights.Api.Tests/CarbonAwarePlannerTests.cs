using SeasonsOfLights.Api.Carbon;

namespace SeasonsOfLights.Api.Tests;

public class CarbonAwarePlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 17, 30, 0, TimeSpan.Zero);
    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);

    // Hourly forecast from 17:00: an evening peak, a clean window at 21:00, then dirtier again.
    private static readonly CarbonForecast Forecast = Hourly(500, 520, 480, 300, 290, 350, 400, 420, 450);

    [Fact]
    public void Waits_for_the_cleanest_window_before_the_deadline()
    {
        var plan = CarbonAwarePlanner.Plan(Now, Now.AddHours(8), OneHour, Forecast);

        plan.StartAt.ShouldBe(At(21));
        plan.ExpectedGramsPerKwh.ShouldBe(290);
        plan.RunNowGramsPerKwh.ShouldBe(510); // half an hour at 500, half an hour at 520
        plan.Reduction!.Value.ShouldBe(1 - 290.0 / 510, tolerance: 0.0001);
    }

    [Fact]
    public void Never_plans_past_the_deadline()
    {
        // The 20:00 and 21:00 windows would finish after a 20:30 deadline.
        var plan = CarbonAwarePlanner.Plan(Now, Now.AddHours(3), OneHour, Forecast);

        plan.StartAt.ShouldBe(At(19));
        plan.ExpectedGramsPerKwh.ShouldBe(480);
    }

    [Fact]
    public void Runs_now_when_now_is_already_the_cleanest()
    {
        var plan = CarbonAwarePlanner.Plan(Now, Now.AddHours(8), OneHour, Hourly(200, 200, 300, 400, 500, 500, 500, 500, 500));

        plan.StartAt.ShouldBe(Now);
        plan.Reduction.ShouldBe(0);
    }

    [Fact]
    public void Runs_now_without_a_forecast()
    {
        var plan = CarbonAwarePlanner.Plan(Now, Now.AddHours(8), OneHour, forecast: null);

        plan.StartAt.ShouldBe(Now);
        plan.ExpectedGramsPerKwh.ShouldBeNull();
        plan.Reason.ShouldContain("No forecast");
    }

    [Fact]
    public void Runs_now_when_there_is_no_time_to_wait()
    {
        var plan = CarbonAwarePlanner.Plan(Now, Now.AddMinutes(45), OneHour, Forecast);

        plan.StartAt.ShouldBe(Now);
    }

    [Fact]
    public void Average_intensity_needs_the_forecast_to_cover_the_whole_window()
    {
        CarbonAwarePlanner.AverageIntensity(Forecast.Points, At(25), OneHour).ShouldBe(450);
        CarbonAwarePlanner.AverageIntensity(Forecast.Points, At(25).AddMinutes(30), OneHour).ShouldBeNull();
    }

    private static DateTimeOffset At(int hour) => new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero).AddHours(hour);

    private static CarbonForecast Hourly(params double[] values) =>
        new("test", "test", [.. values.Select((grams, i) => new CarbonIntensityPoint(At(17 + i), OneHour, grams))]);
}
