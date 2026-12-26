using Dapper;

namespace LogiFlow.ExternalApi.Data;

public sealed record AppUser(
    string Username,
    string DisplayName,
    string Role,
    string? Warehouse,
    string PasswordHash,
    IReadOnlyList<string> Permissions);

public sealed class UserRepository(DbConnections db)
{
    private sealed class UserRow
    {
        public int Id { get; init; }
        public string Username { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string PasswordHash { get; init; } = "";
        public string Role { get; init; } = "";
        public string? Warehouse { get; init; }
    }

    public async Task<AppUser?> FindActiveAsync(string username, CancellationToken ct)
    {
        await using var cn = db.Sql();
        var row = await cn.QuerySingleOrDefaultAsync<UserRow>(new CommandDefinition(
            """
            SELECT Id, Username, DisplayName, PasswordHash, Role, Warehouse
              FROM dbo.users
             WHERE Username = @username AND IsActive = 1
            """, new { username }, cancellationToken: ct));
        if (row is null) return null;

        var permissions = await cn.QueryAsync<string>(new CommandDefinition(
            "SELECT Permission FROM dbo.user_permissions WHERE UserId = @Id ORDER BY Permission",
            new { row.Id }, cancellationToken: ct));

        return new AppUser(row.Username, row.DisplayName, row.Role, row.Warehouse, row.PasswordHash, permissions.ToList());
    }
}
