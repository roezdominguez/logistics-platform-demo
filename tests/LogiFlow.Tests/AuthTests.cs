using LogiFlow.ExternalApi.Auth;
using LogiFlow.ExternalApi.Data;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace LogiFlow.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_then_verify_round_trips()
    {
        var hash = PasswordHasher.Hash("S3guro!", iterations: 1_000);
        Assert.True(PasswordHasher.Verify("S3guro!", hash));
        Assert.False(PasswordHasher.Verify("s3guro!", hash));
    }

    [Fact]
    public void Same_password_produces_different_hashes()
    {
        Assert.NotEqual(PasswordHasher.Hash("igual", 1_000), PasswordHasher.Hash("igual", 1_000));
    }

    [Fact]
    public void Verifies_the_hash_seeded_in_sql()
    {
        // Mismo valor que db/sqlserver/04_seed.sql para el usuario admin.
        const string seeded = "PBKDF2-SHA256$100000$x2ktti8oqe+rJbnsKG/p7A==$WwnfkqN5w8y4rSZ/HcgEwVhpwGY81VUhEyMMEavjvI0=";
        Assert.True(PasswordHasher.Verify("Admin#2026", seeded));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("texto-plano")]
    [InlineData("MD5$1$abc$def")]
    public void Rejects_missing_or_malformed_hashes(string? stored)
    {
        Assert.False(PasswordHasher.Verify("cualquiera", stored));
    }
}

public class JwtTokenServiceTests
{
    private static readonly JwtOptions Options = new()
    {
        Issuer = "logiflow-test",
        Audience = "logiflow-clients",
        SigningKey = "clave-de-prueba-de-al-menos-32-caracteres!!",
        AccessMinutes = 15,
    };

    [Fact]
    public async Task Token_carries_role_warehouse_and_every_permission()
    {
        var user = new AppUser("operador", "Operador Norte", "operator", "NORTE", "", ["shipments:read", "jobs:write"]);
        var issued = new JwtTokenService(Microsoft.Extensions.Options.Options.Create(Options), TimeProvider.System).Issue(user);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(issued.Token, Options.ValidationParameters());

        Assert.True(result.IsValid);
        var identity = result.ClaimsIdentity;
        Assert.Equal("operador", identity.FindFirst(AppClaims.Subject)?.Value);
        Assert.Equal("NORTE", identity.FindFirst(AppClaims.Warehouse)?.Value);
        Assert.Equal(["jobs:write", "shipments:read"], identity.FindAll(AppClaims.Permission).Select(c => c.Value).Order());
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var user = new AppUser("admin", "Admin", "admin", null, "", []);
        var issued = new JwtTokenService(Microsoft.Extensions.Options.Options.Create(Options), TimeProvider.System).Issue(user);

        var other = new JwtOptions { Issuer = Options.Issuer, Audience = Options.Audience, SigningKey = new string('x', 40) };
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(issued.Token, other.ValidationParameters());

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Short_signing_keys_are_invalid()
    {
        Assert.False(new JwtOptions { SigningKey = "corta" }.IsValid(out _));
    }
}
