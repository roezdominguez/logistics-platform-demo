using Dapper;

namespace LogiFlow.ExternalApi.Data;

public sealed class StoredMessage
{
    public string Role { get; init; } = "";
    public string Content { get; init; } = "";
    public string? ToolName { get; init; }
    public string? Instance { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>Historial del asistente en PostgreSQL. Cualquier réplica puede continuar cualquier conversación.</summary>
public sealed class ConversationRepository(DbConnections db)
{
    /// <summary>Crea la conversación si no existe. Devuelve false si pertenece a otro usuario.</summary>
    public async Task<bool> EnsureOwnedAsync(Guid id, string username, CancellationToken ct)
    {
        await using var cn = db.Postgres();
        await cn.ExecuteAsync(new CommandDefinition(
            "INSERT INTO ai_conversations (id, username) VALUES (@id, @username) ON CONFLICT (id) DO NOTHING",
            new { id, username }, cancellationToken: ct));
        var owner = await cn.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT username FROM ai_conversations WHERE id = @id", new { id }, cancellationToken: ct));
        return owner == username;
    }

    public async Task AddAsync(Guid conversationId, string role, string content, string? toolName, string instance, CancellationToken ct)
    {
        await using var cn = db.Postgres();
        await cn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ai_messages (conversation_id, role, content, tool_name, instance)
            VALUES (@conversationId, @role, @content, @toolName, @instance);
            UPDATE ai_conversations SET updated_at = now() WHERE id = @conversationId;
            """, new { conversationId, role, content, toolName, instance }, cancellationToken: ct));
    }

    /// <summary>Últimos turnos de usuario y asistente, en orden cronológico, para dar contexto al modelo.</summary>
    public async Task<IReadOnlyList<StoredMessage>> RecentTurnsAsync(Guid conversationId, int limit, CancellationToken ct)
    {
        await using var cn = db.Postgres();
        var rows = await cn.QueryAsync<StoredMessage>(new CommandDefinition(
            """
            SELECT role, content, tool_name AS ToolName, instance, created_at AS CreatedAt FROM (
                SELECT * FROM ai_messages
                 WHERE conversation_id = @conversationId AND role IN ('user', 'assistant')
                 ORDER BY id DESC LIMIT @limit
            ) last ORDER BY id
            """, new { conversationId, limit }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<StoredMessage>?> GetAsync(Guid conversationId, string username, CancellationToken ct)
    {
        await using var cn = db.Postgres();
        var owner = await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT username FROM ai_conversations WHERE id = @conversationId", new { conversationId }, cancellationToken: ct));
        if (owner != username) return null;

        var rows = await cn.QueryAsync<StoredMessage>(new CommandDefinition(
            """
            SELECT role, content, tool_name AS ToolName, instance, created_at AS CreatedAt
              FROM ai_messages WHERE conversation_id = @conversationId ORDER BY id
            """, new { conversationId }, cancellationToken: ct));
        return rows.ToList();
    }
}
