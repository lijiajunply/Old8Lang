using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.DatabaseLib;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 单表增删改查（Database.Table）。行可以是字典或类实例，查询结果为字典
/// </summary>
public sealed class DatabaseTable
{
    private readonly object _connection;
    private readonly string _key;
    private readonly TableSql _sql;

    internal DatabaseTable(object connection, string name, string key)
    {
        if (connection is not (SqliteConnectionWrapper or InMemoryConnectionWrapper or MySqlConnectionWrapper or PostgresConnectionWrapper))
        {
            throw new HostArgumentException("Table 的第一个参数必须是数据库连接。", nameof(connection));
        }

        _connection = connection;
        _key = key;
        _sql = new TableSql(OrmInsertSql.GetDialect(connection), name, key);
    }

    /// <summary>
    /// 插入一行并返回主键；没有给出主键或主键为 null 时由数据库生成
    /// </summary>
    public object? Insert(object? row)
    {
        var columns = ReadRow(row, nameof(Insert));
        var givenKey = columns.GetValueOrDefault(_key);
        if (givenKey is null)
        {
            columns.Remove(_key);
        }

        if (columns.Count == 0)
        {
            throw new HostArgumentException("Insert 的数据除主键外至少要有一列。");
        }

        var (statement, parameters) = _sql.Insert(columns, generatedKey: givenKey is null);
        if (statement.ReturnsKey)
        {
            return ToLanguageScalar(DatabaseLibBinding.ExecuteScalar(_connection, statement.InsertSql, parameters));
        }

        DatabaseLibBinding.ExecuteNonQuery(_connection, statement.InsertSql, parameters);
        return statement.FetchKeySql is null
            ? givenKey
            : ToLanguageScalar(DatabaseLibBinding.ExecuteScalar(_connection, statement.FetchKeySql));
    }

    /// <summary>
    /// 按主键更新给出的列，返回影响的行数
    /// </summary>
    public int Update(object? row)
    {
        var columns = ReadRow(row, nameof(Update));
        if (!columns.Remove(_key, out var key) || key is null)
        {
            throw new HostArgumentException($"Update 的数据必须包含主键 '{_key}'。");
        }

        if (columns.Count == 0)
        {
            throw new HostArgumentException("Update 的数据除主键外至少要有一列。");
        }

        return Execute(_sql.Update(key, columns));
    }

    /// <summary>
    /// 按主键删除，返回影响的行数
    /// </summary>
    public int Delete(object? key) => Execute(_sql.Delete(ReadKey(key, nameof(Delete))));

    /// <summary>
    /// 按主键查询一行；不存在时返回 null
    /// </summary>
    public object? Find(object? key) => Query(_sql.Find(ReadKey(key, nameof(Find)))).FirstOrDefault();

    /// <summary>
    /// 查询全部行
    /// </summary>
    public List<object?> All() => Query(_sql.Select(), null);

    /// <summary>
    /// 条件查询：字典表示各项同时满足；字符串原样作为 WHERE 之后的 SQL，值通过 parameters 传入
    /// </summary>
    public List<object?> Where(object? condition, object? parameters = null)
    {
        var plain = ToPlain(condition);
        if (plain is string sql)
        {
            if (string.IsNullOrWhiteSpace(sql))
            {
                throw new HostArgumentException("Where 的条件不能为空；查询全部请使用 All()。");
            }

            return Query(_sql.Select(sql), parameters is null ? null : ReadNamed(ToPlain(parameters), "Where 的参数"));
        }

        if (parameters is not null)
        {
            throw new HostArgumentException("Where 使用字典条件时不接受第二个参数。");
        }

        var conditions = ReadNamed(plain, "Where 的条件");
        foreach (var (name, value) in conditions)
        {
            foreach (var item in value is IList list and not byte[] ? list.Cast<object?>() : [value])
            {
                RequireScalar(item, name);
            }
        }

        return _sql.Where(conditions) is { } statement ? Query(statement) : [];
    }

    private int Execute(TableStatement statement) =>
        DatabaseLibBinding.ExecuteNonQuery(_connection, statement.Sql, statement.Parameters);

    private List<object?> Query(TableStatement statement) => Query(statement.Sql, statement.Parameters);

    private List<object?> Query(string sql, IReadOnlyDictionary<string, object?>? parameters)
    {
        var rows = (IEnumerable)DatabaseLibBinding.ExecuteQuery(_connection, sql, parameters);
        return
        [
            .. rows.Cast<IDictionary<string, object?>>().Select(row =>
                row.ToDictionary(column => (object)column.Key, column => ToLanguageScalar(column.Value)))
        ];
    }

    /// <summary>
    /// 读取一行要写入的列，值必须是标量
    /// </summary>
    private static Dictionary<string, object?> ReadRow(object? row, string method)
    {
        var columns = ReadNamed(ToPlain(row), $"{method} 的数据");
        foreach (var (name, value) in columns)
        {
            RequireScalar(value, name);
        }

        return columns;
    }

    private static Dictionary<string, object?> ReadNamed(object? value, string role)
    {
        // 语言中的 {} 是空列表，与空字典同样视为没有内容。
        if (value is IDictionary { Count: 0 } or IList { Count: 0 })
        {
            throw new HostArgumentException($"{role}不能为空。");
        }

        return value switch
        {
            Dictionary<string, object?> fields => fields,
            IDictionary dictionary => dictionary.Keys.Cast<object>().ToDictionary(
                key => key as string ?? throw new HostArgumentException($"{role}的键必须是字符串。"),
                key => dictionary[key]),
            _ => throw new HostArgumentException($"{role}必须是字典或类实例。")
        };
    }

    private static object ReadKey(object? key, string method)
    {
        var plain = ToPlain(key) ?? throw new HostArgumentException($"{method} 的主键不能为 null。");
        RequireScalar(plain, "主键");
        return plain;
    }

    private static void RequireScalar(object? value, string name)
    {
        if (value is IEnumerable and not (string or byte[]))
        {
            throw new HostArgumentException($"'{name}' 的值必须是字符串、数字、布尔值或 null。");
        }
    }

    private static object? ToPlain(object? value) =>
        LanguageValueProjection.ToPlain(value, VariateManager.CurrentNativeCallManager);

    /// <summary>
    /// 数据库类型换成语言标量，规则与普通宿主调用的返回值相同
    /// </summary>
    private static object? ToLanguageScalar(object? value) =>
        value is null or DBNull ? null : LangValueType.ValueToObj(LangValueType.ObjToValue(value));
}
