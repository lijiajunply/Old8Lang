using MySql.Data.MySqlClient;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// MySQL 数据库连接包装器
/// </summary>
public class MySqlConnectionWrapper(string connectionString)
    : DbConnectionWrapper<MySqlConnection>(new MySqlConnection(connectionString))
{
    /// <summary>
    /// 开始事务
    /// </summary>
    /// <returns>事务对象</returns>
    public MySqlTransactionWrapper BeginTransaction()
    {
        return new MySqlTransactionWrapper((MySqlTransaction)BeginTransactionCore());
    }
}