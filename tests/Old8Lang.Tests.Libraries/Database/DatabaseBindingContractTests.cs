using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.DatabaseLib;

namespace Old8Lang.Tests.Libraries.Database;

/// <summary>
/// Database 模块绑定契约：语言字典命名参数、ORM 宿主专用入口的诊断、查询行到语言字典的转换。
/// </summary>
public class DatabaseBindingContractTests
{
    [Fact]
    public void ExecuteQuery_DapperRow_ConvertsToLanguageDictionary()
    {
        var connection = DatabaseLibBinding.CreateInMemoryConnection($"b42_{Guid.NewGuid():N}");
        DatabaseLibBinding.OpenConnection(connection);

        try
        {
            DatabaseLibBinding.ExecuteNonQuery(connection,
                "CREATE TABLE users (Id INTEGER, Name TEXT)");
            DatabaseLibBinding.ExecuteNonQuery(connection,
                "INSERT INTO users (Id, Name) VALUES (1, 'alice')");

            var rows = ((IEnumerable<dynamic>)DatabaseLibBinding.ExecuteQuery(connection,
                "SELECT Id, Name FROM users")).ToList();
            var row = (object)rows.Single();

            // DapperRow 只显式实现泛型 IDictionary<string, object>，不是非泛型 IDictionary
            Assert.IsNotAssignableFrom<System.Collections.IDictionary>(row);

            var converted = LangValueType.ObjToValue(row);

            var dict = Assert.IsType<DictionaryLangValue>(converted);
            Assert.Equal(2, dict.Value.Count);
            Assert.Contains(dict.Value, pair => pair.Key is StringLangValue { Value: "Name" }
                                                 && pair.Value is StringLangValue { Value: "alice" });
        }
        finally
        {
            DatabaseLibBinding.CloseConnection(connection);
        }
    }

    [Fact]
    public void ExecuteNonQuery_LanguageStyleDictionary_BindsNamedParameters()
    {
        var connection = DatabaseLibBinding.CreateInMemoryConnection($"b41_{Guid.NewGuid():N}");
        DatabaseLibBinding.OpenConnection(connection);

        try
        {
            DatabaseLibBinding.ExecuteNonQuery(connection,
                "CREATE TABLE users (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT)");

            // 语言字典在宿主侧是 Dictionary<object, object?>，键不是 string。
            var inserted = DatabaseLibBinding.ExecuteNonQuery(connection,
                "INSERT INTO users (Name) VALUES (@name)", new Dictionary<object, object?> { ["name"] = "alice" });
            Assert.Equal(1, inserted);

            var count = DatabaseLibBinding.ExecuteScalar(connection,
                "SELECT COUNT(*) FROM users WHERE Name = @name",
                new Dictionary<object, object?> { ["name"] = "alice" });
            Assert.Equal(1L, Convert.ToInt64(count));
        }
        finally
        {
            DatabaseLibBinding.CloseConnection(connection);
        }
    }

    [Fact]
    public void OrmInsert_LanguageDictionary_ThrowsHostOnlyArgumentError()
    {
        var connection = DatabaseLibBinding.CreateInMemoryConnection($"b41_{Guid.NewGuid():N}");
        DatabaseLibBinding.OpenConnection(connection);

        try
        {
            var orm = DatabaseLibBinding.CreateOrm(connection);

            var ex = Assert.Throws<ArgumentException>(
                () => DatabaseLibBinding.Insert(orm, new Dictionary<object, object?> { ["Name"] = "bob" }));
            Assert.Contains("宿主 CLR 实体", ex.Message);
        }
        finally
        {
            DatabaseLibBinding.CloseConnection(connection);
        }
    }

    [Fact]
    public void OrmQueryAll_StringTypeName_ThrowsHostOnlyArgumentError()
    {
        var connection = DatabaseLibBinding.CreateInMemoryConnection($"b41_{Guid.NewGuid():N}");
        DatabaseLibBinding.OpenConnection(connection);

        try
        {
            var orm = DatabaseLibBinding.CreateOrm(connection);

            var ex = Assert.Throws<ArgumentException>(() => DatabaseLibBinding.QueryAll(orm, "User"));
            Assert.Contains("仅供宿主 C# 调用", ex.Message);

            var byId = Assert.Throws<ArgumentException>(() => DatabaseLibBinding.QueryById(orm, "User", 1));
            Assert.Contains("仅供宿主 C# 调用", byId.Message);
        }
        finally
        {
            DatabaseLibBinding.CloseConnection(connection);
        }
    }
}
