using Microsoft.Extensions.AI;
using SeasonsOfLights.Api.Shop;
using SeasonsOfLights.Api.Telemetry;

namespace SeasonsOfLights.Api.Scheduling.Jobs;

/// <summary>
/// Rebuilds the embeddings for the shop's FAQ, the kind of re-indexing a RAG app does after content changes.
/// The old index keeps working until the new one is ready, so this can wait for a cleaner window.
/// </summary>
public sealed class ReembedFaqJob(
    [FromKeyedServices(ModelKeys.Embeddings)] IEmbeddingGenerator<string, Embedding<float>> embeddings,
    FaqIndex index,
    EnergyEstimator energy) : IDeferrableJob
{
    public string Name => "reembed-faq";

    // A planning estimate for a real FAQ or document set; the sample FAQ finishes in seconds.
    public TimeSpan EstimatedDuration => TimeSpan.FromHours(1);

    public async Task<JobOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var generated = await embeddings.GenerateAsync(ShopFacts.All, cancellationToken: cancellationToken);
        index.Replace(ShopFacts.All, [.. generated]);

        var tokens = generated.Usage?.TotalTokenCount ?? generated.Usage?.InputTokenCount ?? 0;
        var modelId = generated.FirstOrDefault()?.ModelId;

        return new(
            $"Embedded {generated.Count} FAQ entries.",
            [$"{generated.Count} vectors, {generated.FirstOrDefault()?.Vector.Length ?? 0} dimensions each"],
            tokens,
            energy.EstimateWattHours(modelId, generated.Usage));
    }
}

/// <summary>The current FAQ embeddings. A stand-in for a real vector store.</summary>
public sealed class FaqIndex
{
    private volatile IReadOnlyList<(string Text, Embedding<float> Embedding)> _entries = [];

    public int Count => _entries.Count;

    public void Replace(IReadOnlyList<string> texts, IReadOnlyList<Embedding<float>> vectors) =>
        _entries = [.. texts.Zip(vectors)];
}
