using System.Security.Claims;
using System.Text;
using LogiFlow.ExternalApi.Data;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LogiFlow.ExternalApi.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "logiflow";
    public string Audience { get; set; } = "logiflow-clients";
    public string SigningKey { get; set; } = "";
    public int AccessMinutes { get; set; } = 60;

    public bool IsValid(out string? error)
    {
        error = SigningKey.Length < 32 ? "SigningKey debe tener al menos 32 caracteres." : null;
        return error is null;
    }

    public SymmetricSecurityKey Key() => new(Encoding.UTF8.GetBytes(SigningKey));

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Audience,
        IssuerSigningKey = Key(),
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = AppClaims.Subject,
        RoleClaimType = AppClaims.Role,
    };
}

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Emite tokens autocontenidos: cualquier réplica los valida con la clave compartida,
/// sin consultar la base ni mantener sesión. Eso es lo que permite balancear sin afinidad.
/// </summary>
public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider time)
{
    private readonly JsonWebTokenHandler _handler = new();

    public IssuedToken Issue(AppUser user)
    {
        var o = options.Value;
        var now = time.GetUtcNow();
        var expires = now.AddMinutes(o.AccessMinutes);

        var claims = new List<Claim>
        {
            new(AppClaims.Subject, user.Username),
            new(AppClaims.Name, user.DisplayName),
            new(AppClaims.Role, user.Role),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        if (!string.IsNullOrEmpty(user.Warehouse))
            claims.Add(new Claim(AppClaims.Warehouse, user.Warehouse));
        claims.AddRange(user.Permissions.Select(p => new Claim(AppClaims.Permission, p)));

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256),
        });

        return new IssuedToken(token, expires);
    }
}
