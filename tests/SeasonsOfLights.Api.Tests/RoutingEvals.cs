using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;
using SeasonsOfLights.Api.Routing;

namespace SeasonsOfLights.Api.Tests;

/// <summary>
/// Runs evals/routing-prompts.json against a real small model to measure how well the lamplighter routes.
/// Skipped unless SEASONS_OLLAMA_ENDPOINT is set (for example, http://localhost:11434), so CI never needs a model.
/// </summary>
public class RoutingEvals(ITestOutputHelper output)
{
    private const double MinimumRightModelRate = 0.85;

    [Fact]
    [Trait("Category", "Evals")]
    public async Task Lamplighter_sends_requests_to_the_right_model()
    {
        var endpoint = Environment.GetEnvironmentVariable("SEASONS_OLLAMA_ENDPOINT");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(endpoint), "Set SEASONS_OLLAMA_ENDPOINT to run routing evals against a real model.");

        var model = Environment.GetEnvironmentVariable("SEASONS_LAMPLIGHTER_MODEL") ?? "phi4-mini";
        using var lamplighter = new OllamaApiClient(new Uri(endpoint!), model);
        var router = new LamplighterChatClient(lamplighter, Substitute.For<IChatClient>(), NullLogger<LamplighterChatClient>.Instance);

        var cases = JsonSerializer.Deserialize<List<EvalCase>>(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "evals", "routing-prompts.json"), TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;

        int exact = 0, rightModel = 0;
        foreach (var evalCase in cases)
        {
            var actual = await router.ClassifyAsync([new(ChatRole.User, evalCase.Prompt)], TestContext.Current.CancellationToken);

            // Complex and NeedsTools both light the large model, so mixing them up costs nothing.
            var sameModel = (actual == Route.Simple) == (evalCase.Expected == Route.Simple);
            exact += actual == evalCase.Expected ? 1 : 0;
            rightModel += sameModel ? 1 : 0;

            output.WriteLine($"{(sameModel ? "ok  " : "MISS")} expected {evalCase.Expected,-10} got {actual,-10} {evalCase.Prompt}");
        }

        var rightModelRate = (double)rightModel / cases.Count;
        output.WriteLine($"Model: {model}");
        output.WriteLine($"Exact route:  {exact}/{cases.Count} ({(double)exact / cases.Count:P0})");
        output.WriteLine($"Right model:  {rightModel}/{cases.Count} ({rightModelRate:P0})");

        rightModelRate.ShouldBeGreaterThanOrEqualTo(MinimumRightModelRate);
    }

    private sealed record EvalCase(string Prompt, Route Expected);
}
