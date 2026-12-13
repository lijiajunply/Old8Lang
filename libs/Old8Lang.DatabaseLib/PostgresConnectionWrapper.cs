using Npgsql;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// PostgreSQL 数据库连接包装器
/// </summary>
public class PostgresConnectionWrapper(string connectionString)
    : DbConnectionWrapper<NpgsqlConnection>(new NpgsqlConnection(connectionString))
{
    /// <summary>
    /// 开始事务
    /// </summary>
    /// <returns>事务对象</returns>
    public PostgresTransactionWrapper BeginTransaction()
    {
        return new PostgresTransactionWrapper((NpgsqlTransaction)BeginTransactionCore());
    }
}