namespace SeasonsOfLights.Api.Routing;

internal static class LamplighterPrompts
{
    /// <summary>Sentinel the lamplighter replies with when it can't answer a "simple" request after all.</summary>
    public const string EscalateSentinel = "ESCALATE";

    public const string Classifier = """
        You route customer messages for a help desk. Classify the customer's latest message:
        - Simple: a short factual question about store policies (hours, shipping, returns, warranty, payment) that can be answered in one or two sentences.
        - Complex: needs reasoning, troubleshooting, comparisons, recommendations, planning, or several steps.
        - NeedsTools: asks about a specific order, order number, delivery, or tracking.
        Respond with the route and a reason of ten words or fewer.
        """;

    public const string SimpleAnswerGuard = $"""
        Answer in one or two sentences using only the information in this conversation.
        If that information doesn't fully answer the question, reply with exactly: {EscalateSentinel}
        """;
}
