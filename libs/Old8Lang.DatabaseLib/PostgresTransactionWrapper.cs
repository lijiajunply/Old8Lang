using Npgsql;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// PostgreSQL 事务包装器
/// </summary>
public class PostgresTransactionWrapper(NpgsqlTransaction transaction) : TransactionWrapper(transaction);