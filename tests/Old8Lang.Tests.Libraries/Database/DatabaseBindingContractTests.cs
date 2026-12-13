using Old8Lang.DatabaseLib;

namespace Old8Lang.Tests.Libraries;

/// <summary>
/// Database 模块绑定契约：语言字典命名参数、ORM 宿主专用入口的诊断。
/// </summary>
public class DatabaseBindingContractTests
{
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
