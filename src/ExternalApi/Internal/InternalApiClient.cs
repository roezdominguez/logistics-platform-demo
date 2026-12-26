using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace LogiFlow.ExternalApi.Internal;

public sealed class InternalApiOptions
{
    public const string Section = "InternalApi";

    public string BaseUrl { get; set; } = "http://internal-api:8080";
    public string ApiKey { get; set; } = "";
}

public sealed record SyncOutcome(bool Accepted, JsonElement? Body);

/// <summary>Cliente de la API interna. Solo es alcanzable dentro de la red "backend" de Docker.</summary>
public sealed class InternalApiClient(HttpClient http, IOptions<InternalApiOptions> options)
{
    public async Task<SyncOutcome> RunSyncAsync(string requestedBy, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "internal/sync/run");
        request.Headers.Add("X-Internal-Key", options.Value.ApiKey);
        request.Headers.Add("X-Requested-By", requestedBy);

        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
            return new SyncOutcome(false, null);   // ya hay una sincronización en curso

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return new SyncOutcome(true, body);
    }
}
