using System.Collections;

namespace Old8Lang.DatabaseLib;

/// <summary>一条参数化语句。</summary>
/// <param name="Sql">SQL 文本，不含任何来自数据的内容。</param>
/// <param name="Parameters">参数名到值。</param>
public sealed record TableStatement(string Sql, IReadOnlyDictionary<string, object?> Parameters);

/// <summary>
/// 生成单表增删改查语句，不访问数据库
/// </summary>
/// <remarks>
/// 表名和列名按方言引用，值一律写成自动编号的参数，因此名称和值都不能改变 SQL 结构。
/// <c>null</c> 直接写成 <c>NULL</c>：部分驱动无法为空参数推断类型。
/// </remarks>
public sealed class TableSql
{
    private readonly OrmSqlDialect _dialect;
    private readonly string _table;
    private readonly string _key;

    public TableSql(OrmSqlDialect dialect, string table, string key)
    {
        _dialect = dialect;
        _table = Quote(table, "表名");
        _key = key;
        QuotedKey = Quote(key, "主键列名");
    }

    /// <summary>已引用的主键列名。</summary>
    public string QuotedKey { get; }

    /// <summary>插入语句；<paramref name="generatedKey"/> 为真时附带取回主键的方式。</summary>
    public (OrmInsertStatement Statement, IReadOnlyDictionary<string, object?> Parameters) Insert(
        IReadOnlyDictionary<string, object?> row, bool generatedKey)
    {
        var values = new ParameterList();
        var columns = row.Keys.Select(QuoteColumn).ToArray();
        var statement = OrmInsertSql.Build(_dialect, _table, columns, generatedKey ? QuotedKey : null,
            [.. row.Values.Select(values.Add)]);
        return (statement, values.Values);
    }

    /// <summary>按主键更新给出的列。</summary>
    public TableStatement Update(object key, IEnumerable<KeyValuePair<string, object?>> columns)
    {
        var values = new ParameterList();
        var assignments = columns.Select(column => $"{QuoteColumn(column.Key)} = {values.Add(column.Value)}").ToArray();
        return new TableStatement(
            $"UPDATE {_table} SET {string.Join(", ", assignments)} WHERE {QuotedKey} = {values.Add(key)}", values.Values);
    }

    /// <summary>按主键删除。</summary>
    public TableStatement Delete(object key)
    {
        var values = new ParameterList();
        return new TableStatement($"DELETE FROM {_table} WHERE {QuotedKey} = {values.Add(key)}", values.Values);
    }

    /// <summary>按主键查询。</summary>
    public TableStatement Find(object key) => Where([new(_key, key)])!;

    /// <summary>查询全部行，或附加调用方提供的条件。</summary>
    public string Select(string? condition = null) =>
        condition is null ? $"SELECT * FROM {_table}" : $"SELECT * FROM {_table} WHERE {condition}";

    /// <summary>
    /// 各项同时满足的条件查询：<c>null</c> 生成 <c>IS NULL</c>，列表生成 <c>IN</c>。
    /// 含有空列表时没有行能满足，返回 <c>null</c>。
    /// </summary>
    public TableStatement? Where(IReadOnlyCollection<KeyValuePair<string, object?>> conditions)
    {
        var values = new ParameterList();
        var parts = new List<string>();
        foreach (var (name, value) in conditions)
        {
            var column = QuoteColumn(name);
            if (value is not IList list || value is byte[])
            {
                parts.Add(value is null ? $"{column} IS NULL" : $"{column} = {values.Add(value)}");
                continue;
            }

            if (list.Count == 0)
            {
                return null;
            }

            // IN 不匹配 NULL，列表中的 null 需要单独判断。
            var items = list.Cast<object?>().Where(item => item is not null).Select(values.Add).ToArray();
            var alternatives = new List<string>();
            if (items.Length > 0)
            {
                alternatives.Add($"{column} IN ({string.Join(", ", items)})");
            }

            if (items.Length < list.Count)
            {
                alternatives.Add($"{column} IS NULL");
            }

            parts.Add(alternatives.Count == 1 ? alternatives[0] : $"({string.Join(" OR ", alternatives)})");
        }

        return new TableStatement(Select(string.Join(" AND ", parts)), values.Values);
    }

    private string QuoteColumn(string name) => Quote(name, "列名");

    private string Quote(string name, string role)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0'))
        {
            throw new ArgumentException($"{role}不能为空，也不能包含空字符。");
        }

        // SQLite 会把双引号中不存在的列名当成字符串常量，写错列名时条件仍可能成立，因此用反引号。
        var quote = _dialect == OrmSqlDialect.PostgreSql ? '"' : '`';
        return $"{quote}{name.Replace(quote.ToString(), $"{quote}{quote}")}{quote}";
    }

    private sealed class ParameterList
    {
        public Dictionary<string, object?> Values { get; } = [];

        public string Add(object? value)
        {
            if (value is null)
            {
                return "NULL";
            }

            var name = $"p{Values.Count}";
            Values[name] = value;
            return $"@{name}";
        }
    }
}
