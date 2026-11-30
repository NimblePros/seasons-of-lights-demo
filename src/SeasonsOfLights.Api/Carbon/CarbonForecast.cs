namespace SeasonsOfLights.Api.Carbon;

/// <summary>Forecast carbon intensity for one period, in grams of CO2-equivalent per kWh.</summary>
public sealed record CarbonIntensityPoint(DateTimeOffset Timestamp, TimeSpan Duration, double GramsPerKwh)
{
    public DateTimeOffset EndsAt => Timestamp + Duration;
}

public sealed record CarbonForecast(string Location, string Source, IReadOnlyList<CarbonIntensityPoint> Points);

public interface ICarbonForecastSource
{
    /// <summary>Returns forecast points covering <paramref name="from"/> to <paramref name="to"/>, or null if none are available.</summary>
    Task<CarbonForecast?> GetForecastAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}

public sealed class CarbonAwareOptions
{
    public const string SectionName = "CarbonAware";

    /// <summary>"Sample" (the default, no account needed) or "Sdk" (the Carbon Aware SDK container).</summary>
    public string Source { get; set; } = "Sample";

    /// <summary>A location the SDK understands, such as an Azure region name.</summary>
    public string Location { get; set; } = "westus";
}
