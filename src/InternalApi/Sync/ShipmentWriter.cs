using Dapper;
using Microsoft.Data.SqlClient;

namespace LogiFlow.InternalApi.Sync;

public sealed record TrackedShipment(long Id, string ExternalRef, string Status);

public sealed class ShipmentWriter(IConfiguration config)
{
    private readonly string _connectionString = config.GetConnectionString("SqlServer")
        ?? throw new InvalidOperationException("Falta ConnectionStrings:SqlServer");

    public async Task<IReadOnlyList<TrackedShipment>> PendingAsync(int top, CancellationToken ct)
    {
        await using var cn = new SqlConnection(_connectionString);
        var rows = await cn.QueryAsync<TrackedShipment>(new CommandDefinition(
            """
            SELECT TOP (@top) Id, ExternalRef, Status FROM dbo.shipments
             WHERE Status IN ('CREATED', 'PICKED', 'IN_TRANSIT')
             ORDER BY UpdatedAt, Id
            """, new { top }, cancellationToken: ct));
        return rows.ToList();
    }

    /// <summary>
    /// Aplica novedades y altas en una sola transacción. Cada cambio de estado exige el estado anterior
    /// (control optimista): si otro proceso ya lo movió, la novedad se ignora en vez de pisarlo.
    /// </summary>
    public async Task<(int Updated, int Created)> ApplyAsync(
        IReadOnlyList<(TrackedShipment Shipment, CarrierUpdate Update)> updates,
        IReadOnlyList<NewOrder> orders,
        CancellationToken ct)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);

        var updated = 0;
        foreach (var (shipment, update) in updates)
        {
            var rows = await cn.ExecuteAsync(new CommandDefinition(
                """
                UPDATE dbo.shipments SET Status = @NewStatus, UpdatedAt = SYSUTCDATETIME()
                 WHERE Id = @Id AND Status = @OldStatus;
                IF @@ROWCOUNT = 1
                    INSERT dbo.shipment_events (ShipmentId, Status, Note, Source) VALUES (@Id, @NewStatus, @Note, 'carrier-sync');
                """,
                new { shipment.Id, OldStatus = shipment.Status, update.NewStatus, update.Note }, tx, cancellationToken: ct));
            if (rows > 0) updated++;
        }

        foreach (var order in orders)
        {
            await cn.ExecuteAsync(new CommandDefinition(
                """
                DECLARE @seq int = NEXT VALUE FOR dbo.seq_tracking;
                INSERT dbo.shipments (TrackingCode, ExternalRef, Customer, City, Carrier, Warehouse, Packages, Status, PromisedDate)
                VALUES (CONCAT('LF-', RIGHT('000000' + CAST(@seq AS varchar(10)), 6)), @ExternalRef, @Customer, @City, @Carrier,
                        @Warehouse, @Packages, 'CREATED', DATEADD(day, @PromisedInDays, CAST(SYSUTCDATETIME() AS date)));
                INSERT dbo.shipment_events (ShipmentId, Status, Note, Source)
                VALUES (CAST(SCOPE_IDENTITY() AS bigint), 'CREATED', N'Pedido recibido del canal de venta', 'carrier-sync');
                """, order, tx, cancellationToken: ct));
        }

        await tx.CommitAsync(ct);
        return (updated, orders.Count);
    }

    public async Task<long> StartRunAsync(string trigger, CancellationToken ct)
    {
        await using var cn = new SqlConnection(_connectionString);
        return await cn.QuerySingleAsync<long>(new CommandDefinition(
            "INSERT dbo.sync_runs ([Trigger], StartedAt) OUTPUT inserted.Id VALUES (@trigger, SYSUTCDATETIME())",
            new { trigger = trigger.Length > 20 ? trigger[..20] : trigger }, cancellationToken: ct));
    }

    public async Task FinishRunAsync(long runId, int updated, int created, string? error)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.ExecuteAsync(
            "UPDATE dbo.sync_runs SET FinishedAt = SYSUTCDATETIME(), Updated = @updated, Created = @created, Error = @error WHERE Id = @runId",
            new { runId, updated, created, error = error is { Length: > 1000 } ? error[..1000] : error });
    }
}
