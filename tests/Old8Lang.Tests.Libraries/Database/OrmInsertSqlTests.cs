using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Old8Lang.DatabaseLib;

namespace Old8Lang.Tests.Libraries.Database;

/// <summary>
/// ORM 插入语句的方言差异与自增主键回填。
/// </summary>
public class OrmInsertSqlTests
{
    [Table("orm_people")]
    private sealed class Person
    {
        [Key] public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    [Table("orm_people")]
    private sealed class PersonWithNullableKey
    {
        [Key] public long? Id { get; set; }
        public string Name { get; set; } = "";
    }

    [Theory]
    [InlineData(OrmSqlDialect.Sqlite, "INSERT INTO people (Name, Age) VALUES (@Name, @Age)", "SELECT last_insert_rowid()", false)]
    [InlineData(OrmSqlDialect.MySql, "INSERT INTO people (Name, Age) VALUES (@Name, @Age)", "SELECT LAST_INSERT_ID()", false)]
    [InlineData(OrmSqlDialect.PostgreSql, "INSERT INTO people (Name, Age) VALUES (@Name, @Age) RETURNING Id", null, true)]
    public void Build_WithGeneratedKey_UsesDialectSpecificRetrieval(
        OrmSqlDialect dialect, string insertSql, string? fetchKeySql, bool returnsKey)
    {
        var statement = OrmInsertSql.Build(dialect, "people", ["Name", "Age"], "Id");

        Assert.Equal(new OrmInsertStatement(insertSql, fetchKeySql, returnsKey), statement);
    }

    [Theory]
    [InlineData(OrmSqlDialect.Sqlite)]
    [InlineData(OrmSqlDialect.MySql)]
    [InlineData(OrmSqlDialect.PostgreSql)]
    public void Build_WithoutGeneratedKey_DoesNotFetchKey(OrmSqlDialect dialect)
    {
        var statement = OrmInsertSql.Build(dialect, "people", ["Name"], null);

        Assert.Equal(new OrmInsertStatement("INSERT INTO people (Name) VALUES (@Name)", null, false), statement);
    }

    [Fact]
    public void Insert_Sqlite_FillsGeneratedKeyAndReturnsAffectedRows()
    {
        var connection = DatabaseLibBinding.CreateInMemoryConnection($"orm_{Guid.NewGuid():N}");
        DatabaseLibBinding.OpenConnection(connection);
        try
        {
            DatabaseLibBinding.ExecuteNonQuery(connection,
                "CREATE TABLE orm_people (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT)");
            var orm = DatabaseLibBinding.CreateOrm(connection);
            var first = new Person { Name = "alice" };
            var second = new Person { Name = "bob" };
            var third = new PersonWithNullableKey { Name = "carol" };

            Assert.Equal(1, DatabaseLibBinding.Insert(orm, first));
            Assert.Equal(1, DatabaseLibBinding.Insert(orm, second));
            Assert.Equal(1, DatabaseLibBinding.Insert(orm, third));

            Assert.Equal(1, first.Id);
            Assert.Equal(2, second.Id);
            Assert.Equal(3L, third.Id);
            var stored = Assert.IsType<Person>(DatabaseLibBinding.QueryById(orm, typeof(Person), 2));
            Assert.Equal("bob", stored.Name);
        }
        finally
        {
            DatabaseLibBinding.CloseConnection(connection);
        }
    }
}
