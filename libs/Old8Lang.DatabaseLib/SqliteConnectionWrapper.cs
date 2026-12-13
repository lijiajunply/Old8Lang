using Microsoft.Data.Sqlite;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// SQLite 数据库连接包装器
/// </summary>
public class SqliteConnectionWrapper(string connectionString)
    : DbConnectionWrapper<SqliteConnection>(new SqliteConnection(connectionString))
{
    /// <summary>
    /// 开始事务
    /// </summary>
    /// <returns>事务对象</returns>
    public SqliteTransactionWrapper BeginTransaction()
    {
        return new SqliteTransactionWrapper((SqliteTransaction)BeginTransactionCore());
    }
}