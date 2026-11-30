namespace SeasonsOfLights.Api;

public static class ModelKeys
{
    /// <summary>Connection name and DI key for the small model that routes every request.</summary>
    public const string Lamplighter = "lamplighter";

    /// <summary>Connection name and DI key for the larger model the lamplighter escalates to.</summary>
    public const string Large = "large";

    /// <summary>Connection name and DI key for the embedding model used by the reembed-faq job.</summary>
    public const string Embeddings = "embeddings";
}

public sealed record AskRequest(string Question);

public sealed record AskResponse(string Answer, string? Route, bool Escalated, string? ModelId);
