using System.ComponentModel;
using System.Text.Json.Serialization;

namespace SeasonsOfLights.Api.Routing;

/// <summary>Where the lamplighter sends a request.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Route>))]
public enum Route
{
    /// <summary>The lamplighter can answer this itself.</summary>
    Simple,

    /// <summary>Needs reasoning, troubleshooting, or several steps: light a larger model.</summary>
    Complex,

    /// <summary>Needs a tool call (for example, looking up an order): light a larger model.</summary>
    NeedsTools,
}

/// <summary>The structured output the lamplighter returns when it classifies a request.</summary>
public sealed record RouteDecision(
    [property: Description("Simple, Complex, or NeedsTools")] Route Route,
    [property: Description("Why, in ten words or fewer")] string Reason);
