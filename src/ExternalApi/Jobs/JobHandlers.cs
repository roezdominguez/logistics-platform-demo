using System.Text.Json;
using LogiFlow.ExternalApi.Data;
using Microsoft.Extensions.Options;

namespace LogiFlow.ExternalApi.Jobs;

public sealed record JobPayload(string TrackingCode);

/// <summary>
/// Trabajos de ejemplo. En el sistema real son llamadas a proveedores (etiquetas, remitos, notificaciones);
/// acá se simula su duración y una tasa de fallos configurable para ver reintentos y backoff.
/// </summary>
public sealed class JobHandlers(IOptions<WorkerOptions> options)
{
    public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>
    {
        ["eta-recalc"] = "Recalcular fecha estimada de entrega",
        ["label-render"] = "Generar etiqueta de despacho",
        ["customer-notify"] = "Notificar al cliente",
    };

    public async Task<string> RunAsync(ClaimedJob job, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<JobPayload>(job.Payload, JsonSerializerOptions.Web)
                      ?? throw new InvalidOperationException("Payload vacío");

        var (minMs, maxMs) = job.Type switch
        {
            "eta-recalc" => (300, 900),
            "label-render" => (600, 1500),
            "customer-notify" => (200, 600),
            _ => throw new InvalidOperationException($"Tipo de trabajo desconocido: {job.Type}"),
        };
        await Task.Delay(Random.Shared.Next(minMs, maxMs), ct);

        if (Random.Shared.NextDouble() < options.Value.FailureRate)
            throw new InvalidOperationException("El proveedor respondió 503 (simulado)");

        return job.Type switch
        {
            "eta-recalc" => $"ETA recalculada para {payload.TrackingCode}",
            "label-render" => $"Etiqueta generada para {payload.TrackingCode}",
            _ => $"Cliente de {payload.TrackingCode} notificado",
        };
    }
}
