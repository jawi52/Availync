using Microsoft.Data.SqlClient;

namespace Availync.Data;

public class SqlConnectionFactory
{
    private readonly string _connectionString;
    public SqlConnectionFactory(string connectionString) => _connectionString = connectionString;
    public SqlConnection Create() => new SqlConnection(_connectionString);
}