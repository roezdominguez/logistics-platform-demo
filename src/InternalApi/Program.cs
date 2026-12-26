using System.Security.Cryptography;
using System.Text;
using LogiFlow.InternalApi.Sync;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<SyncOptions>(builder.Configuration.GetSection(SyncOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MockCarrierClient>();
builder.Services.AddSingleton<ShipmentWriter>();
builder.Services.AddSingleton<CarrierSyncService>();
builder.Services.AddHostedService<CarrierSyncWorker>();

var app = builder.Build();

var internalKey = app.Configuration["Internal:ApiKey"];
if (string.IsNullOrWhiteSpace(internalKey))
    throw new InvalidOperationException("Falta Internal:ApiKey");

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

var secured = app.MapGroup("/internal").AddEndpointFilter(async (ctx, next) =>
{
    // Además de no estar publicada en Nginx, la API exige un secreto compartido.
    var provided = ctx.HttpContext.Request.Headers["X-Internal-Key"].FirstOrDefault() ?? "";
    return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(internalKey))
        ? await next(ctx)
        : Results.Unauthorized();
});

secured.MapPost("/sync/run", async (HttpRequest request, CarrierSyncService sync, CancellationToken ct) =>
{
    var requestedBy = request.Headers["X-Requested-By"].FirstOrDefault() ?? "desconocido";
    var result = await sync.TryRunAsync($"manual:{requestedBy}", ct);
    return result is null ? Results.Conflict() : Results.Ok(result);
});

app.Run();
