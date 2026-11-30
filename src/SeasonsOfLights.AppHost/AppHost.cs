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

// A small embedding model for the reembed-faq job.
var embeddings = ollama.AddModel("embeddings", builder.Configuration["Models:Embeddings"] ?? "all-minilm");
api.WithReference(embeddings).WaitFor(embeddings);

// Carbon forecasts. "Sample" (the default) needs no account. "WattTime" or "ElectricityMaps" runs the
// Green Software Foundation's Carbon Aware SDK container with your account for real forecasts.
var carbonSource = builder.Configuration["CarbonAware:DataSource"] ?? "Sample";
api.WithEnvironment("CarbonAware__Location", builder.Configuration["CarbonAware:Location"] ?? "westus");

if (carbonSource is "WattTime" or "ElectricityMaps")
{
    var carbonAware = builder.AddContainer("carbon-aware", "ghcr.io/green-software-foundation/carbon-aware-sdk", "v1.8.0")
        .WithHttpEndpoint(targetPort: 8080, name: "http")
        .WithHttpHealthCheck("/health")
        .WithEnvironment("DataSources__EmissionsDataSource", carbonSource)
        .WithEnvironment("DataSources__ForecastDataSource", carbonSource)
        .WithEnvironment($"DataSources__Configurations__{carbonSource}__Type", carbonSource);

    if (carbonSource == "WattTime")
    {
        carbonAware
            .WithEnvironment("DataSources__Configurations__WattTime__Username", builder.AddParameter("watttime-username"))
            .WithEnvironment("DataSources__Configurations__WattTime__Password", builder.AddParameter("watttime-password", secret: true));
    }
    else
    {
        carbonAware
            .WithEnvironment("DataSources__Configurations__ElectricityMaps__APITokenHeader", "auth-token")
            .WithEnvironment("DataSources__Configurations__ElectricityMaps__APIToken", builder.AddParameter("electricitymaps-token", secret: true));
    }

    api.WithReference(carbonAware.GetEndpoint("http"))
        .WithEnvironment("CarbonAware__Source", "Sdk")
        .WaitFor(carbonAware);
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
