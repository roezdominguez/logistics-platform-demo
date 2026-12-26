using Dapper;

namespace LogiFlow.ExternalApi.Data;

public sealed class Shipment
{
    public string TrackingCode { get; init; } = "";
    public string Customer { get; init; } = "";
    public string City { get; init; } = "";
    public string Carrier { get; init; } = "";
    public string Warehouse { get; init; } = "";
    public int Packages { get; init; }
    public string Status { get; init; } = "";
    public DateTime PromisedDate { get; init; }
    public DateTime UpdatedAt { get; init; }
    public bool IsDelayed { get; init; }
}

public sealed class ShipmentEvent
{
    public string Status { get; init; } = "";
    public string? Note { get; init; }
    public string Source { get; init; } = "";
    public DateTime CreatedAt { get; init; }
}

public sealed record ShipmentDetail(Shipment Shipment, IReadOnlyList<ShipmentEvent> Events);

public sealed record ShipmentPage(IReadOnlyList<Shipment> Items, int Total, int Page, int PageSize);

public sealed record StatusCount(string Status, int Count);

public sealed record DashboardSummary(IReadOnlyList<StatusCount> ByStatus, int Delayed, IReadOnlyList<SyncRun> RecentSyncs);

public sealed class SyncRun
{
    public string Trigger { get; init; } = "";
    public DateTime StartedAt { get; init; }
    public DateTime? FinishedAt { get; init; }
    public int Updated { get; init; }
    public int Created { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// Todas las consultas reciben el depósito del usuario (claim "warehouse").
/// El filtro se aplica acá, no en la pantalla: un operador no puede ver otro depósito aunque arme la URL a mano.
/// </summary>
public sealed class ShipmentRepository(DbConnections db)
{
    private const string Columns = """
        TrackingCode, Customer, City, Carrier, Warehouse, Packages, Status, PromisedDate, UpdatedAt,
        CAST(CASE WHEN PromisedDate < CAST(SYSUTCDATETIME() AS date) AND Status NOT IN ('DELIVERED', 'FAILED')
                  THEN 1 ELSE 0 END AS bit) AS IsDelayed
        """;

    public async Task<ShipmentPage> SearchAsync(string? warehouse, string? status, string? text, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var args = new { warehouse, status, text = string.IsNullOrWhiteSpace(text) ? null : $"%{text.Trim()}%", skip = (page - 1) * pageSize, pageSize };
        const string where = """
            WHERE (@warehouse IS NULL OR Warehouse = @warehouse)
              AND (@status IS NULL OR Status = @status)
              AND (@text IS NULL OR TrackingCode LIKE @text OR Customer LIKE @text OR City LIKE @text)
            """;

        await using var cn = db.Sql();
        using var grid = await cn.QueryMultipleAsync(new CommandDefinition(
            $"""
            SELECT {Columns} FROM dbo.shipments {where}
             ORDER BY UpdatedAt DESC, Id DESC
             OFFSET @skip ROWS FETCH NEXT @pageSize ROWS ONLY;
            SELECT COUNT(*) FROM dbo.shipments {where};
            """, args, cancellationToken: ct));

        var items = (await grid.ReadAsync<Shipment>()).ToList();
        var total = await grid.ReadSingleAsync<int>();
        return new ShipmentPage(items, total, page, pageSize);
    }

    public async Task<ShipmentDetail?> GetAsync(string trackingCode, string? warehouse, CancellationToken ct)
    {
        await using var cn = db.Sql();
        using var grid = await cn.QueryMultipleAsync(new CommandDefinition(
            $"""
            SELECT {Columns} FROM dbo.shipments
             WHERE TrackingCode = @trackingCode AND (@warehouse IS NULL OR Warehouse = @warehouse);
            SELECT e.Status, e.Note, e.Source, e.CreatedAt
              FROM dbo.shipment_events e
              JOIN dbo.shipments s ON s.Id = e.ShipmentId
             WHERE s.TrackingCode = @trackingCode AND (@warehouse IS NULL OR s.Warehouse = @warehouse)
             ORDER BY e.Id DESC;
            """, new { trackingCode, warehouse }, cancellationToken: ct));

        var shipment = await grid.ReadSingleOrDefaultAsync<Shipment>();
        if (shipment is null) return null;
        var events = (await grid.ReadAsync<ShipmentEvent>()).ToList();
        return new ShipmentDetail(shipment, events);
    }

    public async Task<IReadOnlyList<Shipment>> DelayedAsync(string? warehouse, int top, CancellationToken ct)
    {
        await using var cn = db.Sql();
        var rows = await cn.QueryAsync<Shipment>(new CommandDefinition(
            $"""
            SELECT TOP (@top) {Columns} FROM dbo.shipments
             WHERE (@warehouse IS NULL OR Warehouse = @warehouse)
               AND PromisedDate < CAST(SYSUTCDATETIME() AS date)
               AND Status NOT IN ('DELIVERED', 'FAILED')
             ORDER BY PromisedDate, Id
            """, new { warehouse, top = Math.Clamp(top, 1, 50) }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<DashboardSummary> SummaryAsync(string? warehouse, CancellationToken ct)
    {
        await using var cn = db.Sql();
        using var grid = await cn.QueryMultipleAsync(new CommandDefinition(
            """
            SELECT Status, COUNT(*) AS Count FROM dbo.shipments
             WHERE (@warehouse IS NULL OR Warehouse = @warehouse)
             GROUP BY Status ORDER BY Status;
            SELECT COUNT(*) FROM dbo.shipments
             WHERE (@warehouse IS NULL OR Warehouse = @warehouse)
               AND PromisedDate < CAST(SYSUTCDATETIME() AS date) AND Status NOT IN ('DELIVERED', 'FAILED');
            SELECT TOP (5) [Trigger], StartedAt, FinishedAt, Updated, Created, Error
              FROM dbo.sync_runs ORDER BY Id DESC;
            """, new { warehouse }, cancellationToken: ct));

        var byStatus = (await grid.ReadAsync<StatusCount>()).ToList();
        var delayed = await grid.ReadSingleAsync<int>();
        var syncs = (await grid.ReadAsync<SyncRun>()).ToList();
        return new DashboardSummary(byStatus, delayed, syncs);
    }

    public async Task<IReadOnlyList<string>> RandomTrackingCodesAsync(string? warehouse, int count, CancellationToken ct)
    {
        await using var cn = db.Sql();
        var rows = await cn.QueryAsync<string>(new CommandDefinition(
            """
            SELECT TOP (@count) TrackingCode FROM dbo.shipments
             WHERE (@warehouse IS NULL OR Warehouse = @warehouse)
             ORDER BY NEWID()
            """, new { warehouse, count }, cancellationToken: ct));
        return rows.ToList();
    }
}
