namespace LogiFlow.InternalApi.Sync;

public sealed record CarrierUpdate(string ExternalRef, string NewStatus, string Note);

public sealed record NewOrder(string ExternalRef, string Customer, string City, string Carrier, string Warehouse, int Packages, int PromisedInDays);

/// <summary>
/// Simula la API de un transportista. En el sistema real esto es un cliente HTTP con OAuth,
/// paginación y reintentos; acá genera avances de estado y pedidos nuevos plausibles.
/// </summary>
public sealed class MockCarrierClient
{
    private static readonly string[] Cities = ["Córdoba", "Rosario", "Mendoza", "La Plata", "Mar del Plata", "Salta", "Neuquén", "Tucumán"];
    private static readonly string[] Carriers = ["Flota propia", "RutaSur Express", "TransAndes Cargo"];
    private static readonly string[] Warehouses = ["NORTE", "SUR", "CENTRO"];

    /// <summary>Siguiente estado según el estado actual. Null = el proveedor no informó novedades.</summary>
    public static CarrierUpdate? NextStatus(string externalRef, string current, Random rng) => current switch
    {
        "CREATED" when rng.NextDouble() < 0.7 => new(externalRef, "PICKED", "Retirado del depósito"),
        "PICKED" when rng.NextDouble() < 0.6 => new(externalRef, "IN_TRANSIT", "En viaje"),
        "IN_TRANSIT" when rng.NextDouble() < 0.05 => new(externalRef, "FAILED", "Destinatario ausente"),
        "IN_TRANSIT" when rng.NextDouble() < 0.5 => new(externalRef, "DELIVERED", "Entregado"),
        _ => null,
    };

    public Task<IReadOnlyList<CarrierUpdate>> FetchUpdatesAsync(IEnumerable<(string ExternalRef, string Status)> tracked, CancellationToken ct)
    {
        IReadOnlyList<CarrierUpdate> updates = tracked
            .Select(t => NextStatus(t.ExternalRef, t.Status, Random.Shared))
            .OfType<CarrierUpdate>()
            .ToList();
        return Task.FromResult(updates);
    }

    public Task<IReadOnlyList<NewOrder>> FetchNewOrdersAsync(CancellationToken ct)
    {
        var count = Random.Shared.Next(0, 4);
        IReadOnlyList<NewOrder> orders = Enumerable.Range(0, count).Select(_ => new NewOrder(
            ExternalRef: $"EXT-{Guid.NewGuid():N}"[..20],
            Customer: $"Cliente {Random.Shared.Next(1, 500):0000}",
            City: Cities[Random.Shared.Next(Cities.Length)],
            Carrier: Carriers[Random.Shared.Next(Carriers.Length)],
            Warehouse: Warehouses[Random.Shared.Next(Warehouses.Length)],
            Packages: Random.Shared.Next(1, 6),
            PromisedInDays: Random.Shared.Next(1, 5))).ToList();
        return Task.FromResult(orders);
    }
}
