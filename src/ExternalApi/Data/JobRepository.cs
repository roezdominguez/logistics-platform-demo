using System.Data;
using Dapper;

namespace LogiFlow.ExternalApi.Data;

public sealed class ClaimedJob
{
    public long Id { get; init; }
    public string Type { get; init; } = "";
    public string Payload { get; init; } = "";
    public Guid ClaimToken { get; init; }
    public int Attempts { get; init; }
    public int MaxAttempts { get; init; }
}

public sealed record EnqueueResult(long Id, bool Created);

public sealed class JobRow
{
    public long Id { get; init; }
    public string Type { get; init; } = "";
    public string Status { get; init; } = "";
    public int Attempts { get; init; }
    public string? WorkerId { get; init; }
    public string? ProcessedBy { get; init; }
    public string? Result { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public sealed record InstanceLoad(string Instance, int Completed, int Failed, int Processing);

public sealed record JobStats(IReadOnlyList<StatusCount> ByStatus, IReadOnlyList<InstanceLoad> ByInstance, IReadOnlyList<JobRow> Recent);

/// <summary>Acceso a la cola. La lógica de concurrencia vive en los procedimientos de 02_job_claims.sql.</summary>
public sealed class JobRepository(DbConnections db)
{
    public async Task<EnqueueResult> EnqueueAsync(string type, string payload, string? idempotencyKey, CancellationToken ct)
    {
        await using var cn = db.Sql();
        return await cn.QuerySingleAsync<EnqueueResult>(new CommandDefinition(
            "dbo.usp_EnqueueJob", new { Type = type, Payload = payload, IdempotencyKey = idempotencyKey },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public async Task<ClaimedJob?> ClaimAsync(string workerId, int leaseSeconds, CancellationToken ct)
    {
        await using var cn = db.Sql();
        return await cn.QuerySingleOrDefaultAsync<ClaimedJob>(new CommandDefinition(
            "dbo.usp_ClaimJob", new { WorkerId = workerId, LeaseSeconds = leaseSeconds },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    /// <returns>false si el lease ya no pertenece a este worker.</returns>
    public async Task<bool> HeartbeatAsync(long id, Guid token, int leaseSeconds, CancellationToken ct)
    {
        await using var cn = db.Sql();
        return await cn.QuerySingleAsync<int>(new CommandDefinition(
            "dbo.usp_HeartbeatJob", new { Id = id, Token = token, LeaseSeconds = leaseSeconds },
            commandType: CommandType.StoredProcedure, cancellationToken: ct)) == 1;
    }

    /// <returns>false si otra instancia ya recuperó el trabajo; en ese caso el resultado se descarta.</returns>
    public async Task<bool> FinishAsync(long id, Guid token, bool success, string? result, string? error, CancellationToken ct)
    {
        await using var cn = db.Sql();
        return await cn.QuerySingleAsync<int>(new CommandDefinition(
            "dbo.usp_FinishJob",
            new { Id = id, Token = token, Success = success, Result = Truncate(result, 400), Error = Truncate(error, 2000) },
            commandType: CommandType.StoredProcedure, cancellationToken: ct)) == 1;
    }

    public async Task<JobStats> StatsAsync(CancellationToken ct)
    {
        await using var cn = db.Sql();
        using var grid = await cn.QueryMultipleAsync(new CommandDefinition(
            """
            SELECT Status, COUNT(*) AS Count FROM dbo.jobs GROUP BY Status ORDER BY Status;

            SELECT Instance,
                   SUM(CASE WHEN Status = 'COMPLETED'  THEN 1 ELSE 0 END) AS Completed,
                   SUM(CASE WHEN Status = 'ERROR'      THEN 1 ELSE 0 END) AS Failed,
                   SUM(CASE WHEN Status = 'PROCESSING' THEN 1 ELSE 0 END) AS Processing
              FROM (SELECT COALESCE(WorkerId, ProcessedBy) AS Instance, Status FROM dbo.jobs) j
             WHERE Instance IS NOT NULL
             GROUP BY Instance
             ORDER BY Instance;

            SELECT TOP (15) Id, Type, Status, Attempts, WorkerId, ProcessedBy, Result, ErrorMessage, CreatedAt, CompletedAt
              FROM dbo.jobs ORDER BY Id DESC;
            """, cancellationToken: ct));

        var byStatus = (await grid.ReadAsync<StatusCount>()).ToList();
        var byInstance = (await grid.ReadAsync<InstanceLoad>()).ToList();
        var recent = (await grid.ReadAsync<JobRow>()).ToList();
        return new JobStats(byStatus, byInstance, recent);
    }

    private static string? Truncate(string? value, int max) =>
        value is { Length: > 0 } && value.Length > max ? value[..max] : value;
}
