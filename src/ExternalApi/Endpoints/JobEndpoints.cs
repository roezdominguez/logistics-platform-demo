using System.Security.Claims;
using System.Text.Json;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;
using LogiFlow.ExternalApi.Jobs;

namespace LogiFlow.ExternalApi.Endpoints;

public sealed record EnqueueJobsRequest(string Type, int Count);

public static class JobEndpoints
{
    private const int MaxBatch = 200;

    public static void MapJobEndpoints(this RouteGroupBuilder api)
    {
        var jobs = api.MapGroup("/jobs");

        jobs.MapGet("/types", () => Results.Ok(JobHandlers.Types))
            .RequireAuthorization(Permissions.JobsRead);

        // Encola N trabajos sobre envíos al azar del alcance del usuario.
        // Con el header Idempotency-Key, reintentar la misma solicitud no duplica trabajos.
        jobs.MapPost("", async (EnqueueJobsRequest body, HttpRequest http, ClaimsPrincipal user,
                                 ShipmentRepository shipments, JobRepository repo, CancellationToken ct) =>
            {
                if (!JobHandlers.Types.ContainsKey(body.Type))
                    return Results.BadRequest(new { error = $"Tipo inválido. Opciones: {string.Join(", ", JobHandlers.Types.Keys)}" });
                if (body.Count is < 1 or > MaxBatch)
                    return Results.BadRequest(new { error = $"Count debe estar entre 1 y {MaxBatch}." });

                var codes = await shipments.RandomTrackingCodesAsync(user.WarehouseScope(), body.Count, ct);
                if (codes.Count == 0)
                    return Results.BadRequest(new { error = "No hay envíos en tu alcance." });

                var key = http.Headers["Idempotency-Key"].FirstOrDefault();
                var ids = new List<long>();
                var created = 0;
                for (var i = 0; i < body.Count; i++)
                {
                    var payload = JsonSerializer.Serialize(new JobPayload(codes[i % codes.Count]), JsonSerializerOptions.Web);
                    var itemKey = string.IsNullOrWhiteSpace(key) ? null : $"{user.Username()}:{key}:{i}";
                    var result = await repo.EnqueueAsync(body.Type, payload, itemKey, ct);
                    ids.Add(result.Id);
                    if (result.Created) created++;
                }

                return Results.Accepted(value: new { enqueued = created, duplicates = ids.Count - created, ids });
            })
            .RequireAuthorization(Permissions.JobsWrite);

        jobs.MapGet("/stats", async (JobRepository repo, CancellationToken ct) => Results.Ok(await repo.StatsAsync(ct)))
            .RequireAuthorization(Permissions.JobsRead);
    }
}
