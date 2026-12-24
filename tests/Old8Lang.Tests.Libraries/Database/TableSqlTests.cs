using Old8Lang.DatabaseLib;

namespace Old8Lang.Tests.Libraries.Database;

/// <summary>
/// 单表 SQL 生成：三种方言的完整语句，名称引用与值参数化
/// </summary>
public class TableSqlTests
{
    [Theory]
    [InlineData(OrmSqlDialect.Sqlite, '`', "INSERT INTO `users` (`Name`, `Age`) VALUES (@p0, NULL)", "SELECT last_insert_rowid()")]
    [InlineData(OrmSqlDialect.MySql, '`', "INSERT INTO `users` (`Name`, `Age`) VALUES (@p0, NULL)", "SELECT LAST_INSERT_ID()")]
    [InlineData(OrmSqlDialect.PostgreSql, '"', "INSERT INTO \"users\" (\"Name\", \"Age\") VALUES (@p0, NULL) RETURNING \"Id\"", null)]
    public void Statements_MatchDialect(OrmSqlDialect dialect, char quote, string insert, string? fetchKey)
    {
        var sql = new TableSql(dialect, "users", "Id");
        string Text(string template) => template.Replace('#', quote);

        var (statement, parameters) = sql.Insert(new Dictionary<string, object?> { ["Name"] = "a", ["Age"] = null }, true);
        Assert.Equal((insert, fetchKey, dialect == OrmSqlDialect.PostgreSql),
            (statement.InsertSql, statement.FetchKeySql, statement.ReturnsKey));
        Assert.Equal("p0=a", Describe(parameters));

        var given = sql.Insert(new Dictionary<string, object?> { ["Id"] = 5 }, false).Statement;
        Assert.Equal((Text("INSERT INTO #users# (#Id#) VALUES (@p0)"), null, false),
            (given.InsertSql, given.FetchKeySql, given.ReturnsKey));

        AssertStatement(Text("UPDATE #users# SET #A# = @p0, #B# = NULL WHERE #Id# = @p1"), "p0=1,p1=7",
            sql.Update(7, [new("A", 1), new("B", null)]));
        AssertStatement(Text("DELETE FROM #users# WHERE #Id# = @p0"), "p0=7", sql.Delete(7));
        AssertStatement(Text("SELECT * FROM #users# WHERE #Id# = @p0"), "p0=7", sql.Find(7));
        Assert.Equal(Text("SELECT * FROM #users#"), sql.Select());
    }

    [Fact]
    public void Where_CombinesConditions()
    {
        var sql = new TableSql(OrmSqlDialect.PostgreSql, "t", "Id");

        AssertStatement("SELECT * FROM \"t\" WHERE \"A\" = @p0 AND \"B\" IS NULL AND \"C\" IN (@p1, @p2)",
            "p0=x,p1=1,p2=2", sql.Where([new("A", "x"), new("B", null), new("C", new List<object?> { 1, 2 })]));
        AssertStatement("SELECT * FROM \"t\" WHERE (\"C\" IN (@p0) OR \"C\" IS NULL) AND \"D\" = @p1", "p0=1,p1=2",
            sql.Where([new("C", new List<object?> { null, 1 }), new("D", 2)]));
        AssertStatement("SELECT * FROM \"t\" WHERE \"C\" IS NULL", "",
            sql.Where([new("C", new List<object?> { null })]));
        Assert.Null(sql.Where([new("A", 1), new("C", new List<object?>())]));
    }

    [Theory]
    [InlineData(OrmSqlDialect.Sqlite, "a`b; DROP TABLE x;-- \"中\"", "`a``b; DROP TABLE x;-- \"中\"`")]
    [InlineData(OrmSqlDialect.MySql, "a`b/*", "`a``b/*`")]
    [InlineData(OrmSqlDialect.PostgreSql, "a\"b'; --", "\"a\"\"b'; --\"")]
    public void Names_AreQuoted_AndValuesNeverAppearInSql(OrmSqlDialect dialect, string name, string quoted)
    {
        var sql = new TableSql(dialect, name, name);
        const string value = "'; DROP TABLE users; --";

        var insert = sql.Insert(new Dictionary<string, object?> { [name] = value }, false);
        Assert.Equal($"INSERT INTO {quoted} ({quoted}) VALUES (@p0)", insert.Statement.InsertSql);
        AssertStatement($"UPDATE {quoted} SET {quoted} = @p0 WHERE {quoted} = @p1", $"p0={value},p1={value}",
            sql.Update(value, [new(name, value)]));
        AssertStatement($"SELECT * FROM {quoted} WHERE {quoted} = @p0", $"p0={value}", sql.Where([new(name, value)]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a\0b")]
    public void EmptyOrNullCharacterNames_AreRejected(string name)
    {
        Assert.Throws<ArgumentException>(() => new TableSql(OrmSqlDialect.Sqlite, name, "Id"));
        Assert.Throws<ArgumentException>(() => new TableSql(OrmSqlDialect.Sqlite, "t", name));
        Assert.Throws<ArgumentException>(() => new TableSql(OrmSqlDialect.Sqlite, "t", "Id").Where([new(name, 1)]));
    }

    private static void AssertStatement(string sql, string parameters, TableStatement? statement)
    {
        Assert.Equal(sql, statement?.Sql);
        Assert.Equal(parameters, Describe(statement!.Parameters));
    }

    private static string Describe(IReadOnlyDictionary<string, object?> parameters) =>
        string.Join(',', parameters.Select(item => $"{item.Key}={item.Value}"));
}
