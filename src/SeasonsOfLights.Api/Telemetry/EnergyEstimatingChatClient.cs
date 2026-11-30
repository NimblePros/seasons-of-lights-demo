using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace SeasonsOfLights.Api.Telemetry;

/// <summary>
/// The Yule log: records the estimated energy of every model call, using the token counts the model reports.
/// Wrap each model client with this (not the router), so the lamplighter's classification calls get counted too.
/// </summary>
public sealed class EnergyEstimatingChatClient : DelegatingChatClient
{
    public const string EnergyMetricName = "seasons.ai.energy.estimated";

    private readonly EnergyEstimator _estimator;
    private readonly Counter<double> _energy;

    public EnergyEstimatingChatClient(IChatClient innerClient, EnergyEstimator estimator, IMeterFactory meterFactory)
        : base(innerClient)
    {
        _estimator = estimator;
        _energy = meterFactory.Create(SeasonsTelemetry.Name).CreateCounter<double>(
            EnergyMetricName,
            unit: "Wh",
            description: "Estimated energy used by model calls, from reported token counts.");
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        Record(response.ModelId ?? options?.ModelId, response.Usage, options);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? modelId = null;
        UsageDetails? usage = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            modelId ??= update.ModelId;
            foreach (var content in update.Contents.OfType<UsageContent>())
            {
                (usage ??= new()).Add(content.Details);
            }

            yield return update;
        }

        Record(modelId ?? options?.ModelId, usage, options);
    }

    private void Record(string? modelId, UsageDetails? usage, ChatOptions? options)
    {
        var wattHours = _estimator.EstimateWattHours(modelId, usage);
        if (wattHours <= 0)
        {
            return;
        }

        // Structured output (a JSON response format) is how the lamplighter classifies, so tag it separately.
        var operation = options?.ResponseFormat is ChatResponseFormatJson ? "classify" : "chat";

        _energy.Add(
            wattHours,
            new KeyValuePair<string, object?>("gen_ai.request.model", modelId ?? "unknown"),
            new KeyValuePair<string, object?>("seasons.operation", operation));
    }
}

public static class EnergyEstimatingChatClientBuilderExtensions
{
    public static ChatClientBuilder UseEnergyEstimates(this ChatClientBuilder builder) =>
        builder.Use((inner, services) => new EnergyEstimatingChatClient(
            inner,
            services.GetRequiredService<EnergyEstimator>(),
            services.GetRequiredService<IMeterFactory>()));
}
