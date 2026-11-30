using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace SeasonsOfLights.Api.Telemetry;

/// <summary>
/// Estimated energy per 1,000 tokens for each model, in watt-hours. Output tokens cost far more than input
/// tokens (each one is a full pass through the model), so they're estimated separately.
/// These are estimates, not measurements of your hardware: see the README for how the defaults were
/// measured and how to measure your own.
/// </summary>
public sealed class EnergyEstimateOptions
{
    public const string SectionName = "EnergyEstimates";

    // A list rather than a dictionary: model names like "llama3.1:8b" contain ':', the configuration path separator.
    public List<ModelEnergyEstimate> Models { get; set; } = [];

    /// <summary>Used for any model that isn't listed.</summary>
    public ModelEnergyEstimate Default { get; set; } = new();
}

public sealed class ModelEnergyEstimate
{
    public string Model { get; set; } = "";

    public double WattHoursPer1KInputTokens { get; set; }

    public double WattHoursPer1KOutputTokens { get; set; }
}

public sealed class EnergyEstimator(IOptions<EnergyEstimateOptions> options)
{
    private readonly EnergyEstimateOptions _options = options.Value;

    public double EstimateWattHours(string? modelId, long inputTokens, long outputTokens)
    {
        var estimate = _options.Models.FirstOrDefault(m => SameModel(m.Model, modelId)) ?? _options.Default;

        return Math.Max(inputTokens, 0) / 1000.0 * estimate.WattHoursPer1KInputTokens
            + Math.Max(outputTokens, 0) / 1000.0 * estimate.WattHoursPer1KOutputTokens;
    }

    /// <summary>
    /// Estimates from a model's reported usage. If only a total is reported (as with embeddings),
    /// all of it counts as input.
    /// </summary>
    public double EstimateWattHours(string? modelId, UsageDetails? usage)
    {
        if (usage is null)
        {
            return 0;
        }

        var output = usage.OutputTokenCount ?? 0;
        var input = usage.InputTokenCount ?? Math.Max((usage.TotalTokenCount ?? 0) - output, 0);
        return EstimateWattHours(modelId, input, output);
    }

    // Ollama reports "phi4-mini:latest" for a model pulled as "phi4-mini", so treat those as the same model.
    private static bool SameModel(string configured, string? reported) =>
        reported is not null
        && string.Equals(WithoutLatestTag(configured), WithoutLatestTag(reported), StringComparison.OrdinalIgnoreCase);

    private static string WithoutLatestTag(string model) =>
        model.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) ? model[..^":latest".Length] : model;
}
