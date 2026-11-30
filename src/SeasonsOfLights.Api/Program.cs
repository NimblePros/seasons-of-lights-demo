using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;
using SeasonsOfLights.Api;
using SeasonsOfLights.Api.Carbon;
using SeasonsOfLights.Api.Routing;
using SeasonsOfLights.Api.Scheduling;
using SeasonsOfLights.Api.Scheduling.Jobs;
using SeasonsOfLights.Api.Shop;
using SeasonsOfLights.Api.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

builder.Services.AddSingleton(TimeProvider.System);

// The Yule log: estimated energy for every model call, from the token counts each model reports.
builder.Services.Configure<EnergyEstimateOptions>(builder.Configuration.GetSection(EnergyEstimateOptions.SectionName));
builder.Services.AddSingleton<EnergyEstimator>();

// The lamplighter is always a small local model.
builder.AddKeyedOllamaApiClient(ModelKeys.Lamplighter).AddKeyedChatClient().UseEnergyEstimates();

// The larger model is local by default, or any OpenAI-compatible cloud endpoint.
if (builder.Configuration["LargeModel:Provider"] == "Cloud")
{
    var cloud = builder.Configuration.GetSection("CloudModel");
    builder.Services
        .AddKeyedChatClient(ModelKeys.Large, _ =>
            new OpenAIClient(
                    new ApiKeyCredential(Required(cloud, "ApiKey")),
                    new OpenAIClientOptions { Endpoint = new Uri(Required(cloud, "Endpoint")) })
                .GetChatClient(Required(cloud, "Model"))
                .AsIChatClient())
        .UseFunctionInvocation()
        .UseOpenTelemetry()
        .UseEnergyEstimates();
}
else
{
    builder.AddKeyedOllamaApiClient(ModelKeys.Large).AddKeyedChatClient().UseFunctionInvocation().UseEnergyEstimates();
}

// A small embedding model for the reembed-faq job.
builder.AddKeyedOllamaApiClient(ModelKeys.Embeddings).AddKeyedEmbeddingGenerator();

// Callers just ask for an IChatClient. They never know which model answered.
builder.Services.AddChatClient(services => new LamplighterChatClient(
    services.GetRequiredKeyedService<IChatClient>(ModelKeys.Lamplighter),
    services.GetRequiredKeyedService<IChatClient>(ModelKeys.Large),
    services.GetRequiredService<ILogger<LamplighterChatClient>>()));

// Carbon forecasts: an illustrative sample by default, or the Carbon Aware SDK when the AppHost runs it.
builder.Services.Configure<CarbonAwareOptions>(builder.Configuration.GetSection(CarbonAwareOptions.SectionName));
if (builder.Configuration[$"{CarbonAwareOptions.SectionName}:Source"] == "Sdk")
{
    builder.Services.AddHttpClient<ICarbonForecastSource, CarbonAwareSdkForecastSource>(
        http => http.BaseAddress = new Uri("http://carbon-aware"));
}
else
{
    builder.Services.AddSingleton<ICarbonForecastSource, SampleForecastSource>();
}

// Deferrable jobs and the scheduler that waits for the cleanest window to run them.
builder.Services.AddSingleton<FaqIndex>();
builder.Services.AddSingleton<IDeferrableJob, SummarizeTicketsJob>();
builder.Services.AddSingleton<IDeferrableJob, ReembedFaqJob>();
builder.Services.AddSingleton<JobLedger>();
builder.Services.AddSingleton<CarbonAwareJobScheduler>();
builder.Services.AddHostedService(services => services.GetRequiredService<CarbonAwareJobScheduler>());

builder.Services.AddSingleton<OrderLookup>();

var app = builder.Build();
app.MapDefaultEndpoints();

app.MapPost("/ask", async (AskRequest request, IChatClient chatClient, OrderLookup orders, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
    {
        return Results.BadRequest("Ask a question.");
    }

    List<ChatMessage> messages =
    [
        new(ChatRole.System, ShopPrompts.Assistant),
        new(ChatRole.User, request.Question),
    ];

    var options = new ChatOptions
    {
        Tools = [AIFunctionFactory.Create(orders.GetOrderStatus)],
        MaxOutputTokens = 400,
    };

    var response = await chatClient.GetResponseAsync(messages, options, cancellationToken);

    return Results.Ok(new AskResponse(
        response.Text,
        response.GetLamplighterRoute(),
        response.WasEscalated(),
        response.ModelId));
});

app.MapGet("/orders/{orderNumber}", (string orderNumber, OrderLookup orders) =>
    orders.Find(orderNumber) is { } order ? Results.Ok(order) : Results.NotFound());

app.MapGet("/carbon/forecast", async (ICarbonForecastSource forecasts, TimeProvider time, CancellationToken cancellationToken) =>
{
    var now = time.GetUtcNow();
    return await forecasts.GetForecastAsync(now, now.AddHours(24), cancellationToken) is { } forecast
        ? Results.Ok(forecast)
        : Results.Problem("No carbon forecast is available.", statusCode: StatusCodes.Status503ServiceUnavailable);
});

var jobs = app.MapGroup("/jobs");

jobs.MapGet("/", (JobLedger ledger) => ledger.All);

jobs.MapGet("/{id:guid}", (Guid id, JobLedger ledger) =>
    ledger.Find(id) is { } run ? Results.Ok(run) : Results.NotFound());

// Waits for the cleanest window that still finishes before the deadline (default: 8 hours from now).
jobs.MapPost("/{name}/schedule", async (string name, int? deadlineHours, CarbonAwareJobScheduler scheduler, TimeProvider time, CancellationToken cancellationToken) =>
{
    if (!scheduler.IsKnownJob(name))
    {
        return Results.NotFound($"Unknown job. Try one of: {string.Join(", ", scheduler.JobNames)}");
    }

    var deadline = time.GetUtcNow().AddHours(Math.Clamp(deadlineHours ?? 8, 1, 24));
    return Results.Accepted(value: await scheduler.ScheduleAsync(name, deadline, cancellationToken));
});

// The baseline: run immediately, whatever the grid looks like right now.
jobs.MapPost("/{name}/run-now", async (string name, CarbonAwareJobScheduler scheduler, CancellationToken cancellationToken) =>
    scheduler.IsKnownJob(name)
        ? Results.Ok(await scheduler.RunNowAsync(name, cancellationToken))
        : Results.NotFound($"Unknown job. Try one of: {string.Join(", ", scheduler.JobNames)}"));

app.Run();

static string Required(IConfiguration section, string key) =>
    section[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Missing configuration: CloudModel:{key}. See the README for cloud setup.");
