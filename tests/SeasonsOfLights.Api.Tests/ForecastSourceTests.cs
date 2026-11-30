using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using SeasonsOfLights.Api.Carbon;

namespace SeasonsOfLights.Api.Tests;

public class ForecastSourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 17, 30, 0, TimeSpan.Zero);
    private static readonly IOptions<CarbonAwareOptions> Options = Microsoft.Extensions.Options.Options.Create(new CarbonAwareOptions { Location = "westus" });

    [Fact]
    public async Task Sample_forecast_has_hourly_points_starting_with_the_current_hour()
    {
        var time = new FakeTimeProvider(Now);
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        var source = new SampleForecastSource(time, Options);

        var forecast = await source.GetForecastAsync(Now, Now.AddHours(24), TestContext.Current.CancellationToken);

        forecast.ShouldNotBeNull();
        forecast.Source.ShouldContain("illustrative");
        forecast.Points[0].Timestamp.ShouldBe(new DateTimeOffset(2026, 12, 21, 17, 0, 0, TimeSpan.Zero));
        forecast.Points[0].GramsPerKwh.ShouldBe(SampleForecastSource.HourlyGramsPerKwh[17]);
        forecast.Points.ShouldAllBe(p => p.Duration == TimeSpan.FromHours(1));
        forecast.Points[^1].EndsAt.ShouldBeGreaterThanOrEqualTo(Now.AddHours(24));
    }

    [Fact]
    public async Task Sdk_forecast_reads_the_forecast_data_points()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            [{
              "generatedAt": "2026-12-21T17:25:00Z",
              "requestedAt": "2026-12-21T17:30:00Z",
              "location": "westus",
              "windowSize": 60,
              "optimalDataPoints": [{ "location": "westus", "timestamp": "2026-12-21T17:35:00Z", "duration": 5, "value": 398.2 }],
              "forecastData": [
                { "location": "westus", "timestamp": "2026-12-21T17:30:00Z", "duration": 5, "value": 410.5 },
                { "location": "westus", "timestamp": "2026-12-21T17:35:00Z", "duration": 5, "value": 398.2 }
              ]
            }]
            """);
        var source = Sdk(handler);

        var forecast = await source.GetForecastAsync(Now, Now.AddHours(8), TestContext.Current.CancellationToken);

        forecast.ShouldNotBeNull();
        forecast.Points.Count.ShouldBe(2);
        forecast.Points[1].ShouldBe(new CarbonIntensityPoint(Now.AddMinutes(5), TimeSpan.FromMinutes(5), 398.2));

        var query = handler.LastRequest!.RequestUri!.Query;
        handler.LastRequest.RequestUri.AbsolutePath.ShouldBe("/emissions/forecasts/current");
        query.ShouldContain("location=westus");
        query.ShouldContain("dataStartAt=2026-12-21T17%3A30%3A00.0000000%2B00%3A00");
        query.ShouldContain("dataEndAt=2026-12-22T01%3A30%3A00.0000000%2B00%3A00");
    }

    [Fact]
    public async Task Sdk_errors_mean_no_forecast()
    {
        // What the SDK returns when no forecast provider is configured.
        var handler = new StubHandler(HttpStatusCode.BadRequest, """{ "title": "ArgumentException", "detail": "ForecastDataSource is not configured" }""");

        var forecast = await Sdk(handler).GetForecastAsync(Now, Now.AddHours(8), TestContext.Current.CancellationToken);

        forecast.ShouldBeNull();
    }

    private static CarbonAwareSdkForecastSource Sdk(StubHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://carbon-aware") }, Options, NullLogger<CarbonAwareSdkForecastSource>.Instance);

    private sealed class StubHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
