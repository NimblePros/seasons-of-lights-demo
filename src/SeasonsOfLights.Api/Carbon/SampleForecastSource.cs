using Microsoft.Extensions.Options;

namespace SeasonsOfLights.Api.Carbon;

/// <summary>
/// An offline forecast so the demo runs without a WattTime or Electricity Maps account.
/// The values are ILLUSTRATIVE, not real grid data: a daily curve shaped like a typical grid,
/// with cleaner power overnight and midday and dirtier power during the evening peak.
/// Configure the Carbon Aware SDK (see the README) for real forecasts.
/// </summary>
public sealed class SampleForecastSource(TimeProvider timeProvider, IOptions<CarbonAwareOptions> options) : ICarbonForecastSource
{
    // gCO2e/kWh for each hour of the day, 00:00 to 23:00 (local time of the machine running the demo).
    internal static readonly double[] HourlyGramsPerKwh =
    [
        310, 295, 285, 280, 285, 300, 345, 400, // overnight low, then the morning ramp
        430, 410, 375, 345, 330, 335, 355, 395, // midday dip
        455, 505, 530, 520, 480, 430, 380, 340, // evening peak, easing toward midnight
    ];

    public Task<CarbonForecast?> GetForecastAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        // Start at the top of the current local hour, so the first point covers "now".
        var offset = timeProvider.LocalTimeZone.GetUtcOffset(from);
        var local = from.ToOffset(offset);
        var start = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, offset);

        List<CarbonIntensityPoint> points = [];
        for (var hour = start; hour < to; hour = hour.AddHours(1))
        {
            // The curve follows local hours; report times in UTC like the Carbon Aware SDK does.
            points.Add(new(hour.ToUniversalTime(), TimeSpan.FromHours(1), HourlyGramsPerKwh[hour.Hour]));
        }

        return Task.FromResult<CarbonForecast?>(new(options.Value.Location, "Sample (illustrative)", points));
    }
}
