using LogiFlow.ExternalApi.Data;
using Microsoft.Extensions.Options;

namespace LogiFlow.ExternalApi.Jobs;

public sealed class WorkerOptions
{
    public const string Section = "Worker";

    public bool Enabled { get; set; } = true;
    public int Concurrency { get; set; } = 2;
    public int LeaseSeconds { get; set; } = 30;
    public int IdleDelayMs { get; set; } = 1000;
    public double FailureRate { get; set; } = 0.1;
}

/// <summary>
/// Corre en cada réplica de la API. Ninguna réplica "coordina": todas compiten por la cola
/// y la base garantiza que cada trabajo lo tome una sola a la vez (ver usp_ClaimJob).
/// </summary>
public sealed class JobWorker(
    JobRepository jobs,
    JobHandlers handlers,
    InstanceInfo instance,
    IOptions<WorkerOptions> options,
    ILogger<JobWorker> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled)
        {
            log.LogInformation("Worker deshabilitado en {Instance}", instance.Name);
            return Task.CompletedTask;
        }

        log.LogInformation("Worker iniciado en {Instance} con {Concurrency} hilos", instance.Name, o.Concurrency);
        var loops = Enumerable.Range(0, Math.Max(1, o.Concurrency)).Select(_ => LoopAsync(o, stoppingToken));
        return Task.WhenAll(loops);
    }

    private async Task LoopAsync(WorkerOptions o, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            ClaimedJob? job;
            try
            {
                job = await jobs.ClaimAsync(instance.Name, o.LeaseSeconds, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // La base puede no estar lista todavía, o reiniciarse: esperar y reintentar.
                log.LogWarning(ex, "No se pudo pedir un trabajo; se reintenta en 5 s");
                await Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            if (job is null)
            {
                // Jitter para que las réplicas no consulten la cola todas al mismo tiempo.
                await Delay(TimeSpan.FromMilliseconds(o.IdleDelayMs + Random.Shared.Next(0, o.IdleDelayMs)), stoppingToken);
                continue;
            }

            await ProcessAsync(job, o, stoppingToken);
        }
    }

    private async Task ProcessAsync(ClaimedJob job, WorkerOptions o, CancellationToken stoppingToken)
    {
        using var leaseLost = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeat = HeartbeatAsync(job, o.LeaseSeconds, leaseLost);

        bool success;
        string? result = null, error = null;
        try
        {
            result = await handlers.RunAsync(job, leaseLost.Token);
            success = true;
        }
        catch (OperationCanceledException) when (leaseLost.IsCancellationRequested)
        {
            // Apagado de la réplica o lease perdido: no se informa nada. El lease vence
            // y otra réplica retoma el trabajo, así que ningún trabajo queda colgado.
            log.LogWarning("Trabajo {JobId} interrumpido en {Instance}; se recuperará al vencer el lease", job.Id, instance.Name);
            await leaseLost.CancelAsync();
            await heartbeat;
            return;
        }
        catch (Exception ex)
        {
            success = false;
            error = ex.Message;
        }

        await leaseLost.CancelAsync();   // detiene el heartbeat
        await heartbeat;

        try
        {
            var accepted = await jobs.FinishAsync(job.Id, job.ClaimToken, success, result, error, CancellationToken.None);
            if (!accepted)
                log.LogWarning("Trabajo {JobId}: el lease ya no era de {Instance}; resultado descartado (fencing)", job.Id, instance.Name);
            else if (!success)
                log.LogInformation("Trabajo {JobId} falló (intento {Attempt}/{Max}): {Error}", job.Id, job.Attempts, job.MaxAttempts, error);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "No se pudo cerrar el trabajo {JobId}; el lease vencerá y se reintentará", job.Id);
        }
    }

    private async Task HeartbeatAsync(ClaimedJob job, int leaseSeconds, CancellationTokenSource leaseLost)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, leaseSeconds / 3));
        try
        {
            while (true)
            {
                await Task.Delay(interval, leaseLost.Token);
                if (!await jobs.HeartbeatAsync(job.Id, job.ClaimToken, leaseSeconds, leaseLost.Token))
                {
                    log.LogWarning("Trabajo {JobId}: lease perdido en {Instance}; se cancela", job.Id, instance.Name);
                    await leaseLost.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Fin normal: el trabajo terminó o la réplica se está apagando.
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Heartbeat del trabajo {JobId} falló; se reintentará en el próximo ciclo", job.Id);
        }
    }

    private static async Task Delay(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct); }
        catch (OperationCanceledException) { }
    }
}
