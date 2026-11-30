using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Options;
using SeasonsOfLights.Api.Telemetry;

namespace SeasonsOfLights.Api.Tests;

public class EnergyEstimateTests
{
    private static readonly EnergyEstimator Estimator = new(Options.Create(new EnergyEstimateOptions
    {
        Models =
        [
            new() { Model = "phi4-mini", WattHoursPer1KInputTokens = 0.01, WattHoursPer1KOutputTokens = 0.3 },
            new() { Model = "llama3.1:8b", WattHoursPer1KInputTokens = 0.02, WattHoursPer1KOutputTokens = 0.5 },
        ],
        Default = new() { WattHoursPer1KInputTokens = 0.1, WattHoursPer1KOutputTokens = 1.0 },
    }));

    [Theory]
    [InlineData("phi4-mini", 1000, 1000, 0.31)]
    [InlineData("phi4-mini:latest", 1000, 1000, 0.31)]
    [InlineData("llama3.1:8b", 2000, 1000, 0.54)]
    [InlineData("some-other-model", 1000, 500, 0.6)]
    [InlineData(null, 1000, 500, 0.6)]
    [InlineData("phi4-mini", 0, 0, 0)]
    public void Output_tokens_and_input_tokens_are_estimated_separately(string? model, long input, long output, double expected) =>
        Estimator.EstimateWattHours(model, input, output).ShouldBe(expected, tolerance: 0.000001);

    [Fact]
    public void A_total_without_a_breakdown_counts_as_input() =>
        Estimator.EstimateWattHours("phi4-mini", new UsageDetails { TotalTokenCount = 2000 }).ShouldBe(0.02, tolerance: 0.000001);

    [Fact]
    public async Task Every_model_call_records_its_estimated_energy()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = services.GetRequiredService<IMeterFactory>();
        using var collector = new MetricCollector<double>(meterFactory, SeasonsTelemetry.Name, EnergyEstimatingChatClient.EnergyMetricName);

        var model = Substitute.For<IChatClient>();
        model.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"))
            {
                ModelId = "phi4-mini",
                Usage = new UsageDetails { InputTokenCount = 1500, OutputTokenCount = 500, TotalTokenCount = 2000 },
            });

        var client = new EnergyEstimatingChatClient(model, Estimator, meterFactory);
        await client.GetResponseAsync("Classify this", new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, TestContext.Current.CancellationToken);

        var measurement = collector.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1.5 * 0.01 + 0.5 * 0.3, tolerance: 0.000001);
        measurement.Tags["gen_ai.request.model"].ShouldBe("phi4-mini");
        measurement.Tags["seasons.operation"].ShouldBe("classify");
    }
}
