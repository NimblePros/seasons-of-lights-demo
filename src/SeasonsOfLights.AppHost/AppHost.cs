var builder = DistributedApplication.CreateBuilder(args);

// The lamplighter: a small model that classifies every request and answers the simple ones.
var lamplighterModel = builder.Configuration["Models:Lamplighter"] ?? "phi4-mini";

// The larger model the lamplighter "lights" when a request needs more.
var largeModel = builder.Configuration["Models:Large"] ?? "llama3.1:8b";
var useCloudForLarge = bool.TryParse(builder.Configuration["Models:UseCloudForLarge"], out var cloud) && cloud;

// Ollama runs in a container by default. Set Ollama:Mode to "Local" to use an Ollama install
// on this machine instead (recommended on macOS, where Docker can't reach the GPU).
IResourceBuilder<IOllamaResource> ollama = builder.Configuration["Ollama:Mode"] == "Local"
    ? builder.AddOllamaLocal("ollama")
    : AddOllamaContainer(builder);

var lamplighter = ollama.AddModel("lamplighter", lamplighterModel);

var api = builder.AddDotnetProject("api", "../SeasonsOfLights.Api")
    .WithReference(lamplighter)
    .WaitFor(lamplighter);

if (useCloudForLarge)
{
    // Any OpenAI-compatible endpoint: OpenAI, Azure OpenAI (v1 API), or Microsoft Foundry.
    var endpoint = builder.AddParameter("cloud-endpoint");
    var apiKey = builder.AddParameter("cloud-api-key", secret: true);
    var model = builder.AddParameter("cloud-model");

    api.WithEnvironment("LargeModel__Provider", "Cloud")
        .WithEnvironment("CloudModel__Endpoint", endpoint)
        .WithEnvironment("CloudModel__ApiKey", apiKey)
        .WithEnvironment("CloudModel__Model", model);
}
else
{
    var large = ollama.AddModel("large", largeModel);
    api.WithReference(large).WaitFor(large);
}

builder.Build().Run();

static IResourceBuilder<OllamaResource> AddOllamaContainer(IDistributedApplicationBuilder builder)
{
    var container = builder.AddOllama("ollama").WithDataVolume();

    // Ollama:Gpu = "Nvidia" or "Amd" passes the GPU through to the container.
    if (Enum.TryParse<OllamaGpuVendor>(builder.Configuration["Ollama:Gpu"], ignoreCase: true, out var vendor))
    {
        container.WithGPUSupport(vendor);
    }

    return container;
}
