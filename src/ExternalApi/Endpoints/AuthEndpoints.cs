using System.Security.Claims;
using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;

namespace LogiFlow.ExternalApi.Endpoints;

public sealed record LoginRequest(string Username, string Password);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");

        auth.MapPost("/login", async (LoginRequest body, UserRepository users, JwtTokenService tokens, ILogger<LoginRequest> log, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Username) || string.IsNullOrEmpty(body.Password))
                return Results.BadRequest(new { error = "Usuario y contraseña son obligatorios." });

            var user = await users.FindActiveAsync(body.Username.Trim(), ct);
            // Se verifica siempre (con un hash ficticio si el usuario no existe) para no filtrar usuarios por tiempo de respuesta.
            if (!PasswordHasher.Verify(body.Password, user?.PasswordHash) || user is null)
            {
                log.LogWarning("Login fallido para {Username}", body.Username);
                return Results.Json(new { error = "Credenciales inválidas." }, statusCode: StatusCodes.Status401Unauthorized);
            }

            var issued = tokens.Issue(user);
            return Results.Ok(new
            {
                token = issued.Token,
                expiresAt = issued.ExpiresAt,
                user = new { user.Username, user.DisplayName, user.Role, user.Warehouse, user.Permissions },
            });
        }).AllowAnonymous();

        auth.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            username = user.Username(),
            displayName = user.FindFirstValue(AppClaims.Name),
            role = user.FindFirstValue(AppClaims.Role),
            warehouse = user.WarehouseScope(),
            permissions = user.FindAll(AppClaims.Permission).Select(c => c.Value),
        })).RequireAuthorization();
    }
}
