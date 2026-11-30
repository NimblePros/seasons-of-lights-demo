using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;
using SeasonsOfLights.Api;
using SeasonsOfLights.Api.Routing;
using SeasonsOfLights.Api.Shop;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

// The lamplighter is always a small local model.
builder.AddKeyedOllamaApiClient(ModelKeys.Lamplighter).AddKeyedChatClient();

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
        .UseOpenTelemetry();
}
else
{
    builder.AddKeyedOllamaApiClient(ModelKeys.Large).AddKeyedChatClient().UseFunctionInvocation();
}

// Callers just ask for an IChatClient. They never know which model answered.
builder.Services.AddChatClient(services => new LamplighterChatClient(
    services.GetRequiredKeyedService<IChatClient>(ModelKeys.Lamplighter),
    services.GetRequiredKeyedService<IChatClient>(ModelKeys.Large),
    services.GetRequiredService<ILogger<LamplighterChatClient>>()));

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

app.Run();

static string Required(IConfiguration section, string key) =>
    section[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Missing configuration: CloudModel:{key}. See the README for cloud setup.");
