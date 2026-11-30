using System.Globalization;
using Microsoft.Extensions.Options;

namespace SeasonsOfLights.Api.Carbon;

/// <summary>
/// Reads forecasts from the Green Software Foundation's Carbon Aware SDK Web API
/// (GET /emissions/forecasts/current). The SDK handles the provider (WattTime or Electricity Maps),
/// authentication, and mapping cloud region names to grid regions.
/// </summary>
public sealed class CarbonAwareSdkForecastSource(
    HttpClient http,
    IOptions<CarbonAwareOptions> options,
    ILogger<CarbonAwareSdkForecastSource> logger) : ICarbonForecastSource
{
    public async Task<CarbonForecast?> GetForecastAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var location = options.Value.Location;
        var url = "/emissions/forecasts/current"
            + $"?location={Uri.EscapeDataString(location)}"
            + $"&dataStartAt={Uri.EscapeDataString(from.ToString("O", CultureInfo.InvariantCulture))}"
            + $"&dataEndAt={Uri.EscapeDataString(to.ToString("O", CultureInfo.InvariantCulture))}";

        try
        {
            var forecasts = await http.GetFromJsonAsync<List<EmissionsForecastDto>>(url, cancellationToken);
            var points = forecasts?.FirstOrDefault()?.ForecastData;
            if (points is not { Count: > 0 })
            {
                logger.LogWarning("The Carbon Aware SDK returned no forecast data for {Location}.", location);
                return null;
            }

            return new CarbonForecast(
                location,
                "Carbon Aware SDK",
                [.. points.Select(p => new CarbonIntensityPoint(p.Timestamp, TimeSpan.FromMinutes(p.Duration), p.Value))]);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Couldn't get a forecast from the Carbon Aware SDK for {Location}.", location);
            return null;
        }
    }

    // The subset of the SDK's EmissionsForecastDTO and EmissionsDataDTO that the scheduler needs.
    private sealed record EmissionsForecastDto(List<EmissionsDataDto>? ForecastData);

    private sealed record EmissionsDataDto(DateTimeOffset Timestamp, int Duration, double Value);
}
