namespace Old8Lang.DatabaseLib;

/// <summary>ORM 支持的 SQL 方言。</summary>
public enum OrmSqlDialect
{
    Sqlite,
    MySql,
    PostgreSql
}

/// <summary>
/// 插入语句及取回自增主键的方式。
/// </summary>
/// <param name="InsertSql">插入语句。</param>
/// <param name="FetchKeySql">插入后在同一连接上取回主键的语句；为空时表示不需要单独查询。</param>
/// <param name="ReturnsKey">插入语句自身是否返回主键。</param>
public sealed record OrmInsertStatement(string InsertSql, string? FetchKeySql, bool ReturnsKey);

/// <summary>按数据库方言生成插入语句，不访问数据库。</summary>
public static class OrmInsertSql
{
    /// <summary>
    /// 生成插入语句。
    /// </summary>
    /// <param name="dialect">SQL 方言。</param>
    /// <param name="table">表名（原样写入）。</param>
    /// <param name="columns">要写入的列，同时作为参数名。</param>
    /// <param name="generatedKey">由数据库生成、需要取回的主键列；为空时不取回。</param>
    public static OrmInsertStatement Build(
        OrmSqlDialect dialect,
        string table,
        IReadOnlyList<string> columns,
        string? generatedKey)
    {
        var insert = $"INSERT INTO {table} ({string.Join(", ", columns)}) " +
                     $"VALUES ({string.Join(", ", columns.Select(column => $"@{column}"))})";
        if (generatedKey is null)
        {
            return new OrmInsertStatement(insert, null, false);
        }

        return dialect switch
        {
            OrmSqlDialect.Sqlite => new OrmInsertStatement(insert, "SELECT last_insert_rowid()", false),
            OrmSqlDialect.MySql => new OrmInsertStatement(insert, "SELECT LAST_INSERT_ID()", false),
            OrmSqlDialect.PostgreSql => new OrmInsertStatement($"{insert} RETURNING {generatedKey}", null, true),
            _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "不支持的 SQL 方言")
        };
    }
}
