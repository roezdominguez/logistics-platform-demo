using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LogiFlow.ExternalApi.Ai;

/// <summary>
/// Modelo simulado para correr la demo sin clave de OpenAI. Decide la herramienta por palabras clave
/// y redacta la respuesta con el resultado. Pasa por el mismo circuito que el modelo real:
/// pedido de herramienta → autorización → ejecución → respuesta final.
/// </summary>
public sealed partial class MockLlmClient : ILlmClient
{
    public string Name => "mock";

    [GeneratedRegex(@"LF-\d{6}", RegexOptions.IgnoreCase)]
    private static partial Regex TrackingCode();

    public Task<LlmResponse> CompleteAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
    {
        var last = messages[^1];

        // Segunda vuelta: ya hay resultado de herramienta, se redacta la respuesta.
        if (last.Role == "tool")
        {
            var call = messages.Last(m => m.ToolCalls is { Count: > 0 }).ToolCalls![0];
            return Task.FromResult(new LlmResponse(Compose(call.Name, last.Content ?? "{}"), []));
        }

        var text = last.Content ?? "";
        var available = tools.Select(t => t.Name).ToHashSet();
        ToolCall? request = null;

        var code = TrackingCode().Match(text);
        if (code.Success && available.Contains(AgentTools.GetShipment))
            request = Call(AgentTools.GetShipment, new { tracking_code = code.Value.ToUpperInvariant() });
        else if (Regex.IsMatch(text, "atras|demor|venc|tarde|delay", RegexOptions.IgnoreCase) && available.Contains(AgentTools.ListDelayed))
            request = Call(AgentTools.ListDelayed, new { });
        else if (Regex.IsMatch(text, "resumen|estado|cu[aá]nt|total|panel", RegexOptions.IgnoreCase) && available.Contains(AgentTools.Summary))
            request = Call(AgentTools.Summary, new { });

        return Task.FromResult(request is null
            ? new LlmResponse("Puedo consultar un envío (por ejemplo LF-000001), listar los envíos atrasados o darte un resumen por estado. ¿Qué necesitás?", [])
            : new LlmResponse(null, [request]));
    }

    private static ToolCall Call(string name, object args) =>
        new($"call_{Guid.NewGuid():N}"[..20], name, JsonSerializer.Serialize(args));

    private static string Compose(string tool, string resultJson)
    {
        using var doc = JsonDocument.Parse(resultJson);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var error))
            return $"No pude completar la consulta: {error.GetString()}.";

        var sb = new StringBuilder();
        switch (tool)
        {
            case AgentTools.GetShipment:
                var s = root.GetProperty("shipment");
                sb.Append($"El envío {s.GetProperty("trackingCode").GetString()} para {s.GetProperty("customer").GetString()} ")
                  .Append($"({s.GetProperty("city").GetString()}) está en estado {s.GetProperty("status").GetString()}, ")
                  .Append($"con {s.GetProperty("packages").GetInt32()} bulto(s) por {s.GetProperty("carrier").GetString()}.");
                if (s.GetProperty("isDelayed").GetBoolean())
                    sb.Append(" Está atrasado respecto de la fecha prometida.");
                break;

            case AgentTools.ListDelayed:
                var items = root.GetProperty("shipments");
                if (items.GetArrayLength() == 0) return "No hay envíos atrasados en tu depósito. 🎉";
                sb.Append($"Hay {items.GetArrayLength()} envío(s) atrasado(s) en la lista:");
                foreach (var item in items.EnumerateArray().Take(5))
                    sb.Append($"\n• {item.GetProperty("trackingCode").GetString()} — {item.GetProperty("city").GetString()}, {item.GetProperty("status").GetString()}");
                break;

            default:
                sb.Append("Resumen por estado:");
                foreach (var row in root.GetProperty("byStatus").EnumerateArray())
                    sb.Append($"\n• {row.GetProperty("status").GetString()}: {row.GetProperty("count").GetInt32()}");
                sb.Append($"\nAtrasados: {root.GetProperty("delayed").GetInt32()}.");
                break;
        }
        return sb.ToString();
    }
}
