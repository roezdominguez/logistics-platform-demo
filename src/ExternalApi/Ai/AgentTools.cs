using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;

namespace LogiFlow.ExternalApi.Ai;

/// <summary>
/// Herramientas que el modelo puede pedir. El modelo nunca toca la base: pide una herramienta,
/// y esta clase decide si el usuario tiene permiso y aplica su alcance de depósito.
/// </summary>
public sealed class AgentTools(ShipmentRepository shipments)
{
    public const string GetShipment = "get_shipment";
    public const string ListDelayed = "list_delayed_shipments";
    public const string Summary = "shipments_summary";

    private static readonly IReadOnlyList<(ToolDefinition Definition, string Permission)> Catalog =
    [
        (new ToolDefinition(GetShipment, "Devuelve el estado y la historia de un envío por su código de seguimiento.",
            Schema(("tracking_code", "string", "Código de seguimiento, formato LF-000000"))), Permissions.ShipmentsRead),
        (new ToolDefinition(ListDelayed, "Lista los envíos cuya fecha prometida ya pasó y no fueron entregados.",
            Schema()), Permissions.ShipmentsRead),
        (new ToolDefinition(Summary, "Cantidad de envíos por estado y cantidad de atrasados.",
            Schema()), Permissions.ShipmentsRead),
    ];

    /// <summary>Solo se ofrecen al modelo las herramientas que el usuario puede usar.</summary>
    public IReadOnlyList<ToolDefinition> For(ClaimsPrincipal user) =>
        Catalog.Where(t => user.Has(t.Permission)).Select(t => t.Definition).ToList();

    public async Task<string> ExecuteAsync(ClaimsPrincipal user, ToolCall call, CancellationToken ct)
    {
        // Se vuelve a validar al ejecutar: el modelo podría pedir una herramienta que no se le ofreció.
        var entry = Catalog.FirstOrDefault(t => t.Definition.Name == call.Name);
        if (entry.Definition is null)
            return Error($"herramienta desconocida '{call.Name}'");
        if (!user.Has(entry.Permission))
            return Error("no tenés permiso para esta consulta");

        var scope = user.WarehouseScope();
        object result = call.Name switch
        {
            GetShipment => await GetShipmentAsync(call.ArgumentsJson, scope, ct),
            ListDelayed => new { shipments = await shipments.DelayedAsync(scope, 10, ct) },
            _ => await SummaryAsync(scope, ct),
        };
        return JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
    }

    private async Task<object> GetShipmentAsync(string argumentsJson, string? scope, CancellationToken ct)
    {
        string? code;
        try
        {
            using var args = JsonDocument.Parse(argumentsJson);
            code = args.RootElement.TryGetProperty("tracking_code", out var v) ? v.GetString() : null;
        }
        catch (JsonException)
        {
            code = null;
        }
        if (string.IsNullOrWhiteSpace(code))
            return new { error = "falta tracking_code" };

        var detail = await shipments.GetAsync(code.Trim().ToUpperInvariant(), scope, ct);
        // "No existe" y "es de otro depósito" responden igual, para no revelar envíos ajenos.
        return detail is null
            ? new { error = $"no encontré el envío {code} en tu alcance" }
            : new { shipment = detail.Shipment, events = detail.Events.Take(5) };
    }

    private async Task<object> SummaryAsync(string? scope, CancellationToken ct)
    {
        var summary = await shipments.SummaryAsync(scope, ct);
        return new { byStatus = summary.ByStatus, delayed = summary.Delayed };
    }

    private static string Error(string message) => JsonSerializer.Serialize(new { error = message });

    private static JsonObject Schema(params (string Name, string Type, string Description)[] props)
    {
        var properties = new JsonObject();
        foreach (var p in props)
            properties[p.Name] = new JsonObject { ["type"] = p.Type, ["description"] = p.Description };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(props.Select(p => (JsonNode?)p.Name).ToArray()),
            ["additionalProperties"] = false,
        };
    }
}
