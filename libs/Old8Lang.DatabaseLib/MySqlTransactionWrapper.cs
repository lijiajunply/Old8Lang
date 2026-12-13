using MySql.Data.MySqlClient;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// MySQL 事务包装器
/// </summary>
public class MySqlTransactionWrapper(MySqlTransaction transaction) : TransactionWrapper(transaction);