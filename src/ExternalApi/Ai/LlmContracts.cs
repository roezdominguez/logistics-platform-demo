using System.Text.Json.Nodes;

namespace LogiFlow.ExternalApi.Ai;

public sealed class OpenAiOptions
{
    public const string Section = "OpenAI";

    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-4o-mini";
}

public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>Mensaje en el formato de chat con herramientas (system, user, assistant, tool).</summary>
public sealed record ChatMessage(string Role, string? Content, IReadOnlyList<ToolCall>? ToolCalls = null, string? ToolCallId = null)
{
    public static ChatMessage System(string content) => new("system", content);
    public static ChatMessage User(string content) => new("user", content);
    public static ChatMessage Assistant(string? content, IReadOnlyList<ToolCall>? calls = null) => new("assistant", content, calls);
    public static ChatMessage Tool(string callId, string content) => new("tool", content, ToolCallId: callId);
}

public sealed record ToolDefinition(string Name, string Description, JsonObject Parameters);

/// <summary>Respuesta del modelo: texto final o pedido de ejecutar herramientas.</summary>
public sealed record LlmResponse(string? Content, IReadOnlyList<ToolCall> ToolCalls);

public interface ILlmClient
{
    string Name { get; }

    Task<LlmResponse> CompleteAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken ct);
}
