using System.Security.Claims;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;

namespace LogiFlow.ExternalApi.Ai;

public sealed record ChatResult(Guid ConversationId, string Reply, IReadOnlyList<string> ToolsUsed, string Model, string Instance);

/// <summary>
/// Orquesta un turno de conversación: arma el contexto con el historial guardado en PostgreSQL,
/// deja que el modelo pida herramientas (máximo <see cref="MaxToolRounds"/> rondas) y persiste todo.
/// </summary>
public sealed class AgentService(
    ILlmClient llm,
    AgentTools tools,
    ConversationRepository conversations,
    InstanceInfo instance,
    ILogger<AgentService> log)
{
    private const int MaxToolRounds = 3;
    private const int HistoryTurns = 10;

    public async Task<ChatResult?> ChatAsync(ClaimsPrincipal user, Guid? conversationId, string message, CancellationToken ct)
    {
        var username = user.Username();
        var id = conversationId ?? Guid.NewGuid();
        if (!await conversations.EnsureOwnedAsync(id, username, ct))
            return null;   // la conversación es de otro usuario

        var history = await conversations.RecentTurnsAsync(id, HistoryTurns, ct);
        await conversations.AddAsync(id, "user", message, null, instance.Name, ct);

        var messages = new List<ChatMessage> { ChatMessage.System(SystemPrompt(user)) };
        messages.AddRange(history.Select(h => h.Role == "user" ? ChatMessage.User(h.Content) : ChatMessage.Assistant(h.Content)));
        messages.Add(ChatMessage.User(message));

        var available = tools.For(user);
        var used = new List<string>();
        string? reply = null;

        for (var round = 0; round <= MaxToolRounds && reply is null; round++)
        {
            // En la última vuelta no se ofrecen herramientas, para obligar al modelo a responder.
            var response = await llm.CompleteAsync(messages, round == MaxToolRounds ? [] : available, ct);
            if (response.ToolCalls.Count == 0)
            {
                reply = response.Content;
                break;
            }

            messages.Add(ChatMessage.Assistant(response.Content, response.ToolCalls));
            foreach (var call in response.ToolCalls)
            {
                var result = await tools.ExecuteAsync(user, call, ct);
                used.Add(call.Name);
                messages.Add(ChatMessage.Tool(call.Id, result));
                await conversations.AddAsync(id, "tool", result, call.Name, instance.Name, ct);
                log.LogInformation("Agente: {User} usó {Tool} en {Instance}", username, call.Name, instance.Name);
            }
        }

        reply = string.IsNullOrWhiteSpace(reply) ? "No pude generar una respuesta. Probá reformular la pregunta." : reply.Trim();
        await conversations.AddAsync(id, "assistant", reply, null, instance.Name, ct);
        return new ChatResult(id, reply, used, llm.Name, instance.Name);
    }

    private static string SystemPrompt(ClaimsPrincipal user)
    {
        var scope = user.WarehouseScope() is { } w ? $"Solo tiene acceso al depósito {w}." : "Tiene acceso a todos los depósitos.";
        return $"""
            Sos el asistente operativo de LogiFlow, una plataforma de logística.
            Respondé en español rioplatense, breve y concreto.
            Usá las herramientas para cualquier dato de envíos: nunca inventes códigos, estados ni cantidades.
            Si una herramienta devuelve un error, explicalo en una frase.
            El usuario es {user.FindFirstValue(AppClaims.Name)}. {scope}
            """;
    }
}
