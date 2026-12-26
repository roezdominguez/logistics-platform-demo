using System.Security.Claims;
using LogiFlow.ExternalApi.Ai;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;

namespace LogiFlow.ExternalApi.Endpoints;

public sealed record ChatRequest(Guid? ConversationId, string Message);

public static class AiEndpoints
{
    private const int MaxMessageLength = 2000;

    public static void MapAiEndpoints(this RouteGroupBuilder api)
    {
        var ai = api.MapGroup("/ai").RequireAuthorization(Permissions.AiChat);

        ai.MapPost("/chat", async (ChatRequest body, ClaimsPrincipal user, AgentService agent, CancellationToken ct) =>
        {
            var message = body.Message?.Trim() ?? "";
            if (message.Length is 0 or > MaxMessageLength)
                return Results.BadRequest(new { error = $"El mensaje debe tener entre 1 y {MaxMessageLength} caracteres." });

            var result = await agent.ChatAsync(user, body.ConversationId, message, ct);
            return result is null ? Results.NotFound(new { error = "Conversación no encontrada." }) : Results.Ok(result);
        });

        ai.MapGet("/conversations/{id:guid}", async (Guid id, ClaimsPrincipal user, ConversationRepository repo, CancellationToken ct) =>
            await repo.GetAsync(id, user.Username(), ct) is { } messages
                ? Results.Ok(messages)
                : Results.NotFound(new { error = "Conversación no encontrada." }));
    }
}
