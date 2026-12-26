using LogiFlow.ExternalApi;
using LogiFlow.ExternalApi.Ai;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;
using LogiFlow.ExternalApi.Endpoints;
using LogiFlow.ExternalApi.Internal;
using LogiFlow.ExternalApi.Jobs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<JwtOptions>().Bind(builder.Configuration.GetSection(JwtOptions.Section))
    .Validate(o => o.IsValid(out _), "Configuración Jwt inválida: SigningKey debe tener al menos 32 caracteres.")
    .ValidateOnStart();
builder.Services.Configure<WorkerOptions>(builder.Configuration.GetSection(WorkerOptions.Section));
builder.Services.Configure<OpenAiOptions>(builder.Configuration.GetSection(OpenAiOptions.Section));
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.Section));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(InstanceInfo.FromEnvironment());
builder.Services.AddSingleton<DbConnections>();
builder.Services.AddSingleton<UserRepository>();
builder.Services.AddSingleton<ShipmentRepository>();
builder.Services.AddSingleton<JobRepository>();
builder.Services.AddSingleton<ConversationRepository>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<JobHandlers>();
builder.Services.AddSingleton<AgentTools>();
builder.Services.AddScoped<AgentService>();
builder.Services.AddHostedService<JobWorker>();

builder.Services.AddHttpClient<InternalApiClient>((sp, http) =>
{
    var o = sp.GetRequiredService<IOptions<InternalApiOptions>>().Value;
    http.BaseAddress = new Uri(o.BaseUrl);
    http.Timeout = TimeSpan.FromSeconds(30);
});

// Con clave de OpenAI se usa el modelo real; sin clave, uno simulado que recorre el mismo circuito de herramientas.
if (string.IsNullOrWhiteSpace(builder.Configuration["OpenAI:ApiKey"]))
{
    builder.Services.AddSingleton<ILlmClient, MockLlmClient>();
}
else
{
    builder.Services.AddHttpClient<ILlmClient, OpenAiLlmClient>(http =>
    {
        http.BaseAddress = new Uri("https://api.openai.com/v1/");
        http.Timeout = TimeSpan.FromSeconds(60);
    });
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false;   // conservar "sub", "role", "perm" y "warehouse" tal cual
        bearer.TokenValidationParameters = jwt.Value.ValidationParameters();
    });

builder.Services.AddAuthorization(options =>
{
    foreach (var permission in Permissions.All)
        options.AddPolicy(permission, p => p.RequireClaim(AppClaims.Permission, permission));
});

builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Cada respuesta indica qué réplica la atendió, para poder ver el balanceo desde afuera.
var instance = app.Services.GetRequiredService<InstanceInfo>();
app.Use((ctx, next) =>
{
    ctx.Response.Headers["X-Instance"] = instance.Name;
    return next(ctx);
});

app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api");
api.MapSystemEndpoints();
api.MapAuthEndpoints();
api.MapShipmentEndpoints();
api.MapJobEndpoints();
api.MapAiEndpoints();

app.Run();

public partial class Program;
