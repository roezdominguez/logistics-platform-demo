extern alias InternalApi;
using System.Text.Json;
using System.Text.Json.Nodes;
using LogiFlow.ExternalApi.Ai;
using Carrier = InternalApi::LogiFlow.InternalApi.Sync.MockCarrierClient;

namespace LogiFlow.Tests;

public class MockLlmClientTests
{
    private static readonly IReadOnlyList<ToolDefinition> AllTools =
    [
        new(AgentTools.GetShipment, "", new JsonObject()),
        new(AgentTools.ListDelayed, "", new JsonObject()),
        new(AgentTools.Summary, "", new JsonObject()),
    ];

    private readonly MockLlmClient _llm = new();

    [Fact]
    public async Task Asks_for_get_shipment_when_the_message_has_a_tracking_code()
    {
        var response = await _llm.CompleteAsync([ChatMessage.User("¿dónde está el lf-000042?")], AllTools, default);

        var call = Assert.Single(response.ToolCalls);
        Assert.Equal(AgentTools.GetShipment, call.Name);
        Assert.Equal("LF-000042", JsonDocument.Parse(call.ArgumentsJson).RootElement.GetProperty("tracking_code").GetString());
    }

    [Theory]
    [InlineData("¿qué envíos están atrasados?", AgentTools.ListDelayed)]
    [InlineData("dame un resumen", AgentTools.Summary)]
    public async Task Routes_by_intent(string message, string expectedTool)
    {
        var response = await _llm.CompleteAsync([ChatMessage.User(message)], AllTools, default);
        Assert.Equal(expectedTool, Assert.Single(response.ToolCalls).Name);
    }

    [Fact]
    public async Task Does_not_request_tools_the_user_was_not_offered()
    {
        var response = await _llm.CompleteAsync([ChatMessage.User("estado de LF-000001")], [], default);

        Assert.Empty(response.ToolCalls);
        Assert.False(string.IsNullOrWhiteSpace(response.Content));
    }

    [Fact]
    public async Task Writes_the_answer_from_the_tool_result()
    {
        var call = new ToolCall("call_1", AgentTools.GetShipment, """{"tracking_code":"LF-000007"}""");
        var toolResult = """
            {"shipment":{"trackingCode":"LF-000007","customer":"Cliente 0007","city":"Salta","carrier":"Flota propia",
                         "status":"IN_TRANSIT","packages":2,"isDelayed":true}}
            """;

        var response = await _llm.CompleteAsync(
            [ChatMessage.User("LF-000007"), ChatMessage.Assistant(null, [call]), ChatMessage.Tool("call_1", toolResult)],
            AllTools, default);

        Assert.Empty(response.ToolCalls);
        Assert.Contains("LF-000007", response.Content);
        Assert.Contains("atrasado", response.Content);
    }

    [Fact]
    public async Task Explains_tool_errors()
    {
        var call = new ToolCall("call_1", AgentTools.GetShipment, "{}");
        var response = await _llm.CompleteAsync(
            [ChatMessage.User("x"), ChatMessage.Assistant(null, [call]), ChatMessage.Tool("call_1", """{"error":"no tenés permiso"}""")],
            AllTools, default);

        Assert.Contains("no tenés permiso", response.Content);
    }
}

public class CarrierStatusTests
{
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["CREATED"] = ["PICKED"],
        ["PICKED"] = ["IN_TRANSIT"],
        ["IN_TRANSIT"] = ["DELIVERED", "FAILED"],
    };

    [Theory]
    [InlineData("CREATED")]
    [InlineData("PICKED")]
    [InlineData("IN_TRANSIT")]
    public void Only_moves_forward_through_valid_transitions(string current)
    {
        var rng = new Random(1234);
        var seen = new HashSet<string>();
        for (var i = 0; i < 500; i++)
        {
            if (Carrier.NextStatus("EXT-1", current, rng) is { } update)
                seen.Add(update.NewStatus);
        }

        Assert.NotEmpty(seen);
        Assert.Subset(Allowed[current].ToHashSet(), seen);
    }

    [Theory]
    [InlineData("DELIVERED")]
    [InlineData("FAILED")]
    public void Final_states_never_change(string current)
    {
        var rng = new Random(42);
        Assert.All(Enumerable.Range(0, 200), _ => Assert.Null(Carrier.NextStatus("EXT-1", current, rng)));
    }
}
