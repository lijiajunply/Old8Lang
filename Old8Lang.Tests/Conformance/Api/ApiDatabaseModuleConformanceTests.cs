using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Database 模块方法（API-MOD-284..304）公共行为契约。内存库与 SQLite 内存连接无需外部服务，
/// 使用宿主包装对象在同一用例内串起连接、SQL、事务与统计；ORM 实体与 Type 参数单列未执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiDatabaseModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-DB001-N1",
            ApiIds = ["API-MOD-284", "API-MOD-285", "API-MOD-286", "API-MOD-287", "API-MOD-288",
                "API-MOD-290", "API-MOD-292", "API-MOD-294", "API-MOD-295", "API-MOD-296",
                "API-MOD-297", "API-MOD-299", "API-MOD-302", "API-MOD-303"],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateInMemoryConnection()
                Database.OpenConnection(c)
                PrintLine("nonquery=" + Database.ExecuteNonQuery(c, "CREATE TABLE t (id INTEGER)").ToStr())
                PrintLine("ins=" + Database.ExecuteNonQuery(c, "INSERT INTO t VALUES (1)").ToStr())
                PrintLine("scalar=" + Database.ExecuteScalar(c, "SELECT COUNT(*) FROM t").ToStr())
                rows <- Database.ExecuteQuery(c, "SELECT id FROM t")
                PrintLine("rows=" + rows.Length.ToStr())
                s <- Database.GetMemoryDatabaseStatistics(c)
                PrintLine("tables=" + s.TotalTables.ToStr() + "|records=" + s.TotalRecords.ToStr())
                o <- Database.CreateOrm(c)
                PrintLine("orm-created")
                tx <- Database.BeginTransaction(c)
                Database.RollbackTransaction(tx)
                tx2 <- Database.BeginTransaction(c)
                Database.CommitTransaction(tx2)
                PrintLine("tx-ok")
                Database.ClearMemoryDatabase(c)
                Database.ResetMemoryDatabase(c)
                Database.CloseConnection(c)
                PrintLine("mem-done")
                s2 <- Database.CreateSqliteConnection("Data Source=:memory:")
                Database.OpenConnection(s2)
                PrintLine("q=" + Database.ExecuteScalar(s2, "SELECT 1").ToStr())
                Database.CloseConnection(s2)
                PrintLine("db-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "nonquery=0\nins=1\nscalar=1\nrows=1\ntables=1|records=1\n" +
                        "orm-created\ntx-ok\nmem-done\nq=1\ndb-done\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void DatabaseModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// 外部服务器连接与需要 .NET 实体/Type 实参的入口在本机不可执行：
    /// MySQL/PostgreSQL 需要真实服务，ORM 增删改与 QueryById/QueryAll 需要 CLR 实体类型。
    /// </summary>
    [Fact]
    public void ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-289"] = "CreateMySqlConnection：需要外部 MySQL 服务与连接串。",
            ["API-MOD-291"] = "CreatePostgresConnection：需要外部 PostgreSQL 服务与连接串。",
            ["API-MOD-293"] = "Delete(orm, entity)：entity 需要 CLR 对象，语言侧无法构造。",
            ["API-MOD-298"] = "Insert(orm, entity)：entity 需要 CLR 对象，语言侧无法构造。",
            ["API-MOD-300"] = "QueryAll(orm, entityType: Type)：Type 实参无法由语言构造。",
            ["API-MOD-301"] = "QueryById(orm, entityType: Type, id)：Type 实参无法由语言构造。",
            ["API-MOD-304"] = "Update(orm, entity)：entity 需要 CLR 对象，语言侧无法构造。"
        };
        Assert.Equal(7, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Any(declared.ContainsKey));
    }

    [Fact]
    public void DatabaseSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
