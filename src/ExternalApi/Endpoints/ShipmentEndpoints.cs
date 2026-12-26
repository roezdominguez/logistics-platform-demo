using System.Security.Claims;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;
using LogiFlow.ExternalApi.Internal;

namespace LogiFlow.ExternalApi.Endpoints;

public static class ShipmentEndpoints
{
    public static void MapShipmentEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", async (ClaimsPrincipal user, ShipmentRepository repo, CancellationToken ct) =>
                Results.Ok(await repo.SummaryAsync(user.WarehouseScope(), ct)))
            .RequireAuthorization(Permissions.ShipmentsRead);

        api.MapGet("/shipments", async (ClaimsPrincipal user, ShipmentRepository repo, string? status, string? q, string? warehouse,
                                        int? page, int? pageSize, CancellationToken ct) =>
            {
                // El depósito del token manda. El parámetro "warehouse" solo filtra a quien ve todos.
                var scope = user.WarehouseScope() ?? NullIfEmpty(warehouse);
                return Results.Ok(await repo.SearchAsync(scope, NullIfEmpty(status), q, page ?? 1, pageSize ?? 20, ct));
            })
            .RequireAuthorization(Permissions.ShipmentsRead);

        api.MapGet("/shipments/{trackingCode}", async (string trackingCode, ClaimsPrincipal user, ShipmentRepository repo, CancellationToken ct) =>
                await repo.GetAsync(trackingCode.ToUpperInvariant(), user.WarehouseScope(), ct) is { } detail
                    ? Results.Ok(detail)
                    : Results.NotFound(new { error = "Envío no encontrado." }))
            .RequireAuthorization(Permissions.ShipmentsRead);

        api.MapPost("/sync", async (ClaimsPrincipal user, InternalApiClient internalApi, CancellationToken ct) =>
            {
                var outcome = await internalApi.RunSyncAsync(user.Username(), ct);
                return outcome.Accepted
                    ? Results.Ok(outcome.Body)
                    : Results.Conflict(new { error = "Ya hay una sincronización en curso." });
            })
            .RequireAuthorization(Permissions.SyncRun);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
}
