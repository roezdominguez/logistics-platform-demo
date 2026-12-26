using Microsoft.Data.SqlClient;
using Npgsql;

namespace LogiFlow.ExternalApi.Data;

/// <summary>SQL Server guarda los datos de negocio; PostgreSQL, las conversaciones del asistente.</summary>
public sealed class DbConnections : IDisposable
{
    private readonly string _sql;
    private readonly NpgsqlDataSource _postgres;

    public DbConnections(IConfiguration config)
    {
        _sql = config.GetConnectionString("SqlServer")
               ?? throw new InvalidOperationException("Falta ConnectionStrings:SqlServer");
        _postgres = NpgsqlDataSource.Create(config.GetConnectionString("Postgres")
               ?? throw new InvalidOperationException("Falta ConnectionStrings:Postgres"));
    }

    public SqlConnection Sql() => new(_sql);

    public NpgsqlConnection Postgres() => _postgres.CreateConnection();

    public void Dispose() => _postgres.Dispose();
}
