using Dapper;
using LogiFlow.ExternalApi.Ai;
using LogiFlow.ExternalApi.Data;

namespace LogiFlow.ExternalApi.Endpoints;

public static class SystemEndpoints
{
    public static void MapSystemEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/health", async (DbConnections db, InstanceInfo instance, ILlmClient llm, CancellationToken ct) =>
        {
            var sql = await Probe(async () => { await using var cn = db.Sql(); await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: ct)); });
            var postgres = await Probe(async () => { await using var cn = db.Postgres(); await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: ct)); });
            var healthy = sql && postgres;
            return Results.Json(new { instance = instance.Name, status = healthy ? "healthy" : "degraded", sql, postgres, llm = llm.Name },
                                statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();
    }

    private static async Task<bool> Probe(Func<Task> check)
    {
        try
        {
            await check();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
