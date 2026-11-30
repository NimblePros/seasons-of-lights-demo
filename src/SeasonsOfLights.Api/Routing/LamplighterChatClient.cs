using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace SeasonsOfLights.Api.Routing;

/// <summary>
/// Before streetlights were electric, a lamplighter walked the streets at dusk with a small flame and lit the big lamps.
/// This client works the same way. A small model (the inner client) classifies every request and answers
/// the simple ones itself. It only "lights" the larger model when a request needs reasoning or tools.
/// </summary>
public sealed class LamplighterChatClient(
    IChatClient lamplighter,
    IChatClient largeModel,
    ILogger<LamplighterChatClient> logger) : DelegatingChatClient(lamplighter)
{
    public const string RouteKey = "lamplighter.route";
    public const string EscalatedKey = "lamplighter.escalated";

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var history = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var route = await ClassifyAsync(history, cancellationToken);

        if (route == Route.Simple)
        {
            var answer = await base.GetResponseAsync(WithGuard(history), WithoutTools(options), cancellationToken);
            if (!NeedsEscalation(answer))
            {
                return Tag(answer, route, escalated: false);
            }

            logger.LogInformation("Lamplighter couldn't answer a simple request; escalating to the large model.");
            return Tag(await largeModel.GetResponseAsync(history, WithoutTools(options), cancellationToken), route, escalated: true);
        }

        return Tag(await largeModel.GetResponseAsync(history, ToolsOnlyWhenNeeded(route, options), cancellationToken), route, escalated: false);
    }

    /// <remarks>
    /// Streaming can't take back tokens that were already sent, so there's no escalation here:
    /// the route the lamplighter picks up front is final.
    /// </remarks>
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var history = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var route = await ClassifyAsync(history, cancellationToken);

        var updates = route == Route.Simple
            ? base.GetStreamingResponseAsync(history, WithoutTools(options), cancellationToken)
            : largeModel.GetStreamingResponseAsync(history, ToolsOnlyWhenNeeded(route, options), cancellationToken);

        await foreach (var update in updates.WithCancellation(cancellationToken))
        {
            update.AdditionalProperties ??= [];
            update.AdditionalProperties[RouteKey] = route.ToString();
            yield return update;
        }
    }

    /// <summary>Asks the lamplighter where a request should go. Any failure routes to the large model.</summary>
    internal async Task<Route> ClassifyAsync(IReadOnlyList<ChatMessage> history, CancellationToken cancellationToken)
    {
        var latest = history.LastOrDefault(m => m.Role == ChatRole.User)?.Text;
        if (string.IsNullOrWhiteSpace(latest))
        {
            return Route.Complex;
        }

        try
        {
            var response = await InnerClient.GetResponseAsync<RouteDecision>(
                [new(ChatRole.System, LamplighterPrompts.Classifier), new(ChatRole.User, latest)],
                // Keep the classification call as cheap as possible: deterministic and tiny.
                new ChatOptions { Temperature = 0, MaxOutputTokens = 60 },
                useJsonSchemaResponseFormat: true,
                cancellationToken);

            if (response.TryGetResult(out var decision) && decision is not null)
            {
                logger.LogInformation("Lamplighter routed request to {Route}: {Reason}", decision.Route, decision.Reason);
                return decision.Route;
            }

            logger.LogWarning("Lamplighter returned an unreadable route; using the large model.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Lamplighter classification failed; using the large model.");
        }

        return Route.Complex;
    }

    private static List<ChatMessage> WithGuard(IReadOnlyList<ChatMessage> history) =>
        [new(ChatRole.System, LamplighterPrompts.SimpleAnswerGuard), .. history];

    // The lamplighter already decided whether tools are needed. Offering tools anyway invites
    // unnecessary tool calls (and the extra tokens that come with them).
    private static ChatOptions? ToolsOnlyWhenNeeded(Route route, ChatOptions? options) =>
        route == Route.NeedsTools ? options : WithoutTools(options);

    // Simple requests never need tools, and small models are the least reliable at calling them.
    private static ChatOptions? WithoutTools(ChatOptions? options)
    {
        if (options?.Tools is not { Count: > 0 })
        {
            return options;
        }

        var copy = options.Clone();
        copy.Tools = null;
        return copy;
    }

    private static bool NeedsEscalation(ChatResponse answer) =>
        string.IsNullOrWhiteSpace(answer.Text)
        || answer.Text.Contains(LamplighterPrompts.EscalateSentinel, StringComparison.OrdinalIgnoreCase);

    private static ChatResponse Tag(ChatResponse response, Route route, bool escalated)
    {
        response.AdditionalProperties ??= [];
        response.AdditionalProperties[RouteKey] = route.ToString();
        response.AdditionalProperties[EscalatedKey] = escalated;

        Activity.Current?.SetTag(RouteKey, route.ToString());
        Activity.Current?.SetTag(EscalatedKey, escalated);

        return response;
    }
}

public static class LamplighterChatResponseExtensions
{
    public static string? GetLamplighterRoute(this ChatResponse response) =>
        response.AdditionalProperties?.TryGetValue(LamplighterChatClient.RouteKey, out var route) == true
            ? route?.ToString()
            : null;

    public static bool WasEscalated(this ChatResponse response) =>
        response.AdditionalProperties?.TryGetValue(LamplighterChatClient.EscalatedKey, out var escalated) == true
        && escalated is true;
}
