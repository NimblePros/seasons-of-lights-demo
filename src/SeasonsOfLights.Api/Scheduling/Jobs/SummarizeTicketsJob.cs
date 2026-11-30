using Microsoft.Extensions.AI;
using SeasonsOfLights.Api.Shop;
using SeasonsOfLights.Api.Telemetry;

namespace SeasonsOfLights.Api.Scheduling.Jobs;

/// <summary>
/// Summarizes the day's support tickets. Nobody needs these summaries until morning, so it can wait.
/// A batch job already knows what it's doing, so it calls the small model directly instead of
/// paying for a routing decision on every ticket.
/// </summary>
public sealed class SummarizeTicketsJob(
    [FromKeyedServices(ModelKeys.Lamplighter)] IChatClient smallModel,
    EnergyEstimator energy) : IDeferrableJob
{
    private const string Prompt = "Summarize this support ticket in one short sentence, then add the customer's mood in brackets, like [frustrated].";

    public string Name => "summarize-tickets";

    // A planning estimate for a full day's tickets; the sample set finishes much faster.
    public TimeSpan EstimatedDuration => TimeSpan.FromMinutes(30);

    public async Task<JobOutcome> RunAsync(CancellationToken cancellationToken)
    {
        long tokens = 0;
        double wattHours = 0;
        List<string> summaries = [];

        foreach (var ticket in SampleTickets.Today)
        {
            var response = await smallModel.GetResponseAsync(
                [new(ChatRole.System, Prompt), new(ChatRole.User, ticket.Text)],
                new ChatOptions { Temperature = 0, MaxOutputTokens = 80 },
                cancellationToken);

            tokens += response.Usage?.TotalTokenCount ?? 0;
            wattHours += energy.EstimateWattHours(response.ModelId, response.Usage);
            summaries.Add($"#{ticket.Id}: {response.Text.Trim()}");
        }

        return new($"Summarized {summaries.Count} tickets.", summaries, tokens, wattHours);
    }
}
