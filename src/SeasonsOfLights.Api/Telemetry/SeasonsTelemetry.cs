using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace SeasonsOfLights.Api.Telemetry;

/// <summary>The app's own meter and activity source, registered in ServiceDefaults.</summary>
public static class SeasonsTelemetry
{
    public const string Name = "SeasonsOfLights";

    /// <summary>The name Microsoft.Extensions.AI uses for its GenAI traces and metrics (gen_ai.client.*).</summary>
    public const string MicrosoftExtensionsAI = "Experimental.Microsoft.Extensions.AI";

    public static readonly ActivitySource ActivitySource = new(Name);
}
