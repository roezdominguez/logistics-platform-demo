using System.Security.Claims;

namespace LogiFlow.ExternalApi.Auth;

/// <summary>Permisos que viajan como claims "perm" en el JWT. Cada uno es una policy de autorización.</summary>
public static class Permissions
{
    public const string ShipmentsRead = "shipments:read";
    public const string JobsRead = "jobs:read";
    public const string JobsWrite = "jobs:write";
    public const string AiChat = "ai:chat";
    public const string SyncRun = "sync:run";

    public static readonly IReadOnlyList<string> All = [ShipmentsRead, JobsRead, JobsWrite, AiChat, SyncRun];
}

public static class AppClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
    public const string Permission = "perm";
    public const string Warehouse = "warehouse";
}

public static class ClaimsPrincipalExtensions
{
    public static string Username(this ClaimsPrincipal user) =>
        user.FindFirstValue(AppClaims.Subject) ?? throw new InvalidOperationException("Token sin claim 'sub'.");

    /// <summary>Depósito al que está limitado el usuario. Null = ve todos.</summary>
    public static string? WarehouseScope(this ClaimsPrincipal user) => user.FindFirstValue(AppClaims.Warehouse);

    public static bool Has(this ClaimsPrincipal user, string permission) =>
        user.HasClaim(AppClaims.Permission, permission);
}
