using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace LogiFlow.InternalApi.Sync;

public sealed class SyncOptions
{
    public const string Section = "Sync";

    public int IntervalSeconds { get; set; } = 60;
    public int BatchSize { get; set; } = 40;
}

public sealed record SyncResult(string Trigger, int Updated, int Created, long DurationMs);

/// <summary>Trae novedades del transportista y las guarda. Nunca corren dos sincronizaciones a la vez.</summary>
public sealed class CarrierSyncService(
    MockCarrierClient carrier,
    ShipmentWriter writer,
    IOptions<SyncOptions> options,
    ILogger<CarrierSyncService> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <returns>null si ya había una sincronización en curso.</returns>
    public async Task<SyncResult?> TryRunAsync(string trigger, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct))
            return null;

        var clock = Stopwatch.StartNew();
        long runId = 0;
        try
        {
            runId = await writer.StartRunAsync(trigger.StartsWith("manual", StringComparison.Ordinal) ? "manual" : trigger, ct);

            var pending = await writer.PendingAsync(options.Value.BatchSize, ct);
            var updates = await carrier.FetchUpdatesAsync(pending.Select(p => (p.ExternalRef, p.Status)), ct);
            var byRef = pending.ToDictionary(p => p.ExternalRef);
            var matched = updates.Where(u => byRef.ContainsKey(u.ExternalRef)).Select(u => (byRef[u.ExternalRef], u)).ToList();
            var orders = await carrier.FetchNewOrdersAsync(ct);

            var (updated, created) = await writer.ApplyAsync(matched, orders, ct);
            await writer.FinishRunAsync(runId, updated, created, null);

            log.LogInformation("Sincronización {Trigger}: {Updated} actualizados, {Created} nuevos en {Ms} ms", trigger, updated, created, clock.ElapsedMilliseconds);
            return new SyncResult(trigger, updated, created, clock.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Sincronización {Trigger} falló", trigger);
            if (runId > 0)
                await writer.FinishRunAsync(runId, 0, 0, ex.Message);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Planificador. Corre en una sola instancia; el trabajo que escala horizontalmente va por la cola de la API externa.</summary>
public sealed class CarrierSyncWorker(CarrierSyncService sync, IOptions<SyncOptions> options, ILogger<CarrierSyncWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, options.Value.IntervalSeconds)));
        do
        {
            try
            {
                await sync.TryRunAsync("scheduled", stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "La sincronización programada falló; se reintenta en el próximo ciclo");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
