using Microsoft.Data.Sqlite;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// SQLite 事务包装器
/// </summary>
public class SqliteTransactionWrapper(SqliteTransaction transaction) : TransactionWrapper(transaction);