using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using SeasonsOfLights.Api.Routing;

namespace SeasonsOfLights.Api.Tests;

public class LamplighterChatClientTests
{
    private const string LamplighterAnswer = "We close at 3 p.m. on December 24.";
    private const string LargeAnswer = "Let's troubleshoot that strand.";

    private readonly IChatClient _large = Substitute.For<IChatClient>();

    public LamplighterChatClientTests()
    {
        _large.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, LargeAnswer)));
    }

    [Theory]
    [InlineData(Route.Complex)]
    [InlineData(Route.NeedsTools)]
    public async Task Non_simple_requests_light_the_large_model(Route route)
    {
        var lamplighter = Lamplighter(route);
        var router = Router(lamplighter);

        var response = await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        response.Text.ShouldBe(LargeAnswer);
        response.GetLamplighterRoute().ShouldBe(route.ToString());
        response.WasEscalated().ShouldBeFalse();
    }

    [Fact]
    public async Task Simple_requests_are_answered_by_the_lamplighter()
    {
        var router = Router(Lamplighter(Route.Simple));

        var response = await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        response.Text.ShouldBe(LamplighterAnswer);
        response.GetLamplighterRoute().ShouldBe(nameof(Route.Simple));
        await _large.DidNotReceive().GetResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Simple_requests_are_answered_without_tools()
    {
        var lamplighter = Lamplighter(Route.Simple);
        var router = Router(lamplighter);

        await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        await lamplighter.Received(1).GetResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(),
            Arg.Is<ChatOptions?>(o => !IsClassification(o) && (o == null || o.Tools == null)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Complex_requests_are_answered_without_tools()
    {
        var router = Router(Lamplighter(Route.Complex));

        await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        await _large.Received(1).GetResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(),
            Arg.Is<ChatOptions?>(o => o != null && o.Tools == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Requests_that_need_tools_keep_their_tools()
    {
        var router = Router(Lamplighter(Route.NeedsTools));

        await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        await _large.Received(1).GetResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(),
            Arg.Is<ChatOptions?>(o => o != null && o.Tools != null && o.Tools.Count == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lamplighter_escalates_when_it_cannot_answer_a_simple_request()
    {
        var router = Router(Lamplighter(Route.Simple, answer: "ESCALATE"));

        var response = await router.GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        response.Text.ShouldBe(LargeAnswer);
        response.WasEscalated().ShouldBeTrue();
    }

    [Fact]
    public async Task An_unreadable_classification_fails_safe_to_the_large_model()
    {
        var lamplighter = Substitute.For<IChatClient>();
        lamplighter.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, "I think it's simple?")));

        var response = await Router(lamplighter).GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        response.Text.ShouldBe(LargeAnswer);
        response.GetLamplighterRoute().ShouldBe(nameof(Route.Complex));
    }

    [Fact]
    public async Task A_failed_classification_call_fails_safe_to_the_large_model()
    {
        var lamplighter = Substitute.For<IChatClient>();
        lamplighter.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns<ChatResponse>(_ => throw new HttpRequestException("Ollama is not running"));

        var response = await Router(lamplighter).GetResponseAsync(Question(), Options(), TestContext.Current.CancellationToken);

        response.Text.ShouldBe(LargeAnswer);
    }

    [Fact]
    public async Task Streaming_uses_the_route_the_lamplighter_picks()
    {
        var lamplighter = Lamplighter(Route.Simple);
        lamplighter.GetStreamingResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(Stream("We close ", "at 3 p.m."));

        List<ChatResponseUpdate> updates = [];
        await foreach (var update in Router(lamplighter).GetStreamingResponseAsync(Question(), Options(), TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        string.Concat(updates.Select(u => u.Text)).ShouldBe("We close at 3 p.m.");
        updates.ShouldAllBe(u => (string?)u.AdditionalProperties![LamplighterChatClient.RouteKey] == nameof(Route.Simple));
        _large.DidNotReceive().GetStreamingResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>());
    }

    private LamplighterChatClient Router(IChatClient lamplighter) =>
        new(lamplighter, _large, NullLogger<LamplighterChatClient>.Instance);

    // A fake small model: returns the given route when asked to classify, and the given answer otherwise.
    private static IChatClient Lamplighter(Route route, string answer = LamplighterAnswer)
    {
        var lamplighter = Substitute.For<IChatClient>();
        var decision = JsonSerializer.Serialize(new RouteDecision(route, "test"), AIJsonUtilities.DefaultOptions);

        lamplighter.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Is<ChatOptions?>(o => IsClassification(o)), Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, decision)));
        lamplighter.GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Is<ChatOptions?>(o => !IsClassification(o)), Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));

        return lamplighter;
    }

    private static bool IsClassification(ChatOptions? options) => options?.ResponseFormat is ChatResponseFormatJson;

    private static List<ChatMessage> Question() => [new(ChatRole.User, "What time do you close on Christmas Eve?")];

    private static ChatOptions Options() => new()
    {
        Tools = [AIFunctionFactory.Create((string orderNumber) => "Shipped", "get_order_status")],
    };

    private static async IAsyncEnumerable<ChatResponseUpdate> Stream(params string[] chunks)
    {
        foreach (var chunk in chunks)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
        }
    }
}
