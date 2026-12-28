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

    [Table("orm_people")]
    private sealed class PersonWithIdentity
    {
        [Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    [Table("orm_people")]
    private sealed class PersonWithAssignedId
    {
        [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int Id
        {
            get;
            set
            {
                IdWrites++;
                field = value;
            }
        }

        [NotMapped] public int IdWrites { get; private set; }
        public string Name { get; set; } = "";
    }

    [Table("orm_people")]
    private sealed class PersonWithCode
    {
        [Key] public string Code { get; set; } = "";
        public string Name { get; set; } = "";
    }

    [Table("orm_people")]
    private sealed class PersonWithGuid
    {
        [Key] public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    [Table("orm_codes")]
    private sealed class CodeOnly
    {
        [Key] public string Code { get; set; } = "";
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
        var assigned = OrmInsertSql.Build(dialect, "people", ["Id", "Name"], null);
        Assert.Equal(new OrmInsertStatement("INSERT INTO people (Id, Name) VALUES (@Id, @Name)", null, false), assigned);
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

    [Fact]
    public void Insert_ExplicitIdentity_IgnoresCallerValueAndWritesBack()
    {
        using var connection = new SqliteConnectionWrapper("Data Source=:memory:;Pooling=False");
        using var orm = new OrmWrapper(connection);
        connection.Execute("CREATE TABLE orm_people (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT)");
        var person = new PersonWithIdentity { Id = 92, Name = "alice" };

        Assert.Equal(1, orm.Insert(person));
        Assert.Equal(1, person.Id);
        Assert.Equal("alice", orm.QueryById<PersonWithIdentity>(1)?.Name);
    }

    [Fact]
    public void Insert_ExplicitNone_PreservesIntegerWithoutCallingSetterAgain()
    {
        using var connection = new SqliteConnectionWrapper("Data Source=:memory:;Pooling=False");
        using var orm = new OrmWrapper(connection);
        connection.Execute("CREATE TABLE orm_people (Id INTEGER PRIMARY KEY, Name TEXT)");
        var person = new PersonWithAssignedId { Id = 731, Name = "alice" };

        Assert.Equal(1, DatabaseLibBinding.Insert(orm, person));
        Assert.Equal(731, person.Id);
        Assert.Equal(1, person.IdWrites);
        Assert.Equal("alice", orm.QueryById<PersonWithAssignedId>(731)?.Name);
        person.Name = "updated";
        Assert.Equal(1, orm.Update(person));
        Assert.Equal("updated", orm.QueryById<PersonWithAssignedId>(731)?.Name);
        Assert.Equal(1, orm.Delete(person));
        Assert.Null(orm.QueryById<PersonWithAssignedId>(731));
    }

    [Fact]
    public void Insert_StringKey_BindingUsesSuppliedCodeForCrud()
    {
        using var connection = new SqliteConnectionWrapper("Data Source=:memory:;Pooling=False");
        using var orm = new OrmWrapper(connection);
        connection.Execute("CREATE TABLE orm_people (Code TEXT PRIMARY KEY NOT NULL DEFAULT 'fallback', Name TEXT)");
        const string code = "O'Brien-七";
        var person = new PersonWithCode { Code = code, Name = "bob" };

        Assert.Equal(1, DatabaseLibBinding.Insert(orm, person));
        Assert.Equal(code, person.Code);
        var stored = Assert.IsType<PersonWithCode>(DatabaseLibBinding.QueryById(orm, typeof(PersonWithCode), code));
        Assert.Equal(code, stored.Code);
        Assert.Equal("bob", stored.Name);
        stored.Name = "updated";
        Assert.Equal(1, DatabaseLibBinding.Update(orm, stored));
        Assert.Equal("updated", orm.QueryById<PersonWithCode>(code)?.Name);
        Assert.Equal(1, DatabaseLibBinding.Delete(orm, stored));
        Assert.Empty(orm.QueryAll<PersonWithCode>());
    }

    [Fact]
    public void Insert_GuidKey_PersistsOriginalParameterForUpdateAndDelete()
    {
        using var connection = new SqliteConnectionWrapper("Data Source=:memory:;Pooling=False");
        using var orm = new OrmWrapper(connection);
        connection.Execute("CREATE TABLE orm_people (Id TEXT PRIMARY KEY NOT NULL, Name TEXT)");
        var id = Guid.Parse("4e39d2d0-2b80-4467-b19f-106ee698664e");
        var person = new PersonWithGuid { Id = id, Name = "carol" };

        Assert.Equal(1, orm.Insert(person));
        Assert.Equal(id, person.Id);
        // SQLite 以文本保存 Guid，按参数验证，避免依赖 Dapper 对 TEXT → Guid 的反序列化。
        const string query = "SELECT Name FROM orm_people WHERE Id = @Id";
        Assert.Equal("carol", connection.ExecuteScalar<string>(query, new { Id = id }));
        person.Name = "updated";
        Assert.Equal(1, orm.Update(person));
        Assert.Equal("updated", connection.ExecuteScalar<string>(query, new { Id = id }));
        Assert.Equal(1, orm.Delete(person));
        Assert.Equal(0L, connection.ExecuteScalar<long>("SELECT COUNT(*) FROM orm_people"));
    }

    [Fact]
    public void Insert_OnlySuppliedKey_WritesSingleColumn()
    {
        using var connection = new SqliteConnectionWrapper("Data Source=:memory:;Pooling=False");
        using var orm = new OrmWrapper(connection);
        connection.Execute("CREATE TABLE orm_codes (Code TEXT PRIMARY KEY NOT NULL)");
        var entity = new CodeOnly { Code = "only-key" };

        Assert.Equal(1, orm.Insert(entity));
        Assert.Equal("only-key", Assert.Single(orm.QueryAll<CodeOnly>()).Code);
        Assert.Equal(1, orm.Delete(entity));
        Assert.Empty(orm.QueryAll<CodeOnly>());
    }
}
