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
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-DB001-N1",
            ApiIds = ["API-MOD-284", "API-MOD-285", "API-MOD-286", "API-MOD-287", "API-MOD-288",
                "API-MOD-290", "API-MOD-292", "API-MOD-294", "API-MOD-295", "API-MOD-296",
                "API-MOD-297", "API-MOD-299", "API-MOD-302", "API-MOD-303"],
            ScenarioIds = Dims([284, 285, 286, 287, 288, 290, 292, 294, 295, 296, 297, 299, 302, 303], "normal"),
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB002-N1",
            ApiIds = [
                "API-MOD-284", "API-MOD-285", "API-MOD-286", "API-MOD-287", "API-MOD-288", "API-MOD-290",
                "API-MOD-292", "API-MOD-294", "API-MOD-295", "API-MOD-296", "API-MOD-297", "API-MOD-299",
                "API-MOD-302", "API-MOD-303"
            ],
            ScenarioIds = [
                "API-MOD-284:import_alias_and_selective", "API-MOD-285:import_alias_and_selective",
                "API-MOD-286:import_alias_and_selective", "API-MOD-287:import_alias_and_selective",
                "API-MOD-288:import_alias_and_selective", "API-MOD-290:import_alias_and_selective",
                "API-MOD-292:import_alias_and_selective", "API-MOD-294:import_alias_and_selective",
                "API-MOD-295:import_alias_and_selective", "API-MOD-296:import_alias_and_selective",
                "API-MOD-297:import_alias_and_selective", "API-MOD-299:import_alias_and_selective",
                "API-MOD-302:import_alias_and_selective", "API-MOD-303:import_alias_and_selective"
            ],
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database as D
                import { ExecuteScalar } from Database
                c <- D.CreateInMemoryConnection()
                D.OpenConnection(c)
                PrintLine("nonquery=" + D.ExecuteNonQuery(c, "CREATE TABLE t (id INTEGER)").ToStr())
                PrintLine("ins=" + D.ExecuteNonQuery(c, "INSERT INTO t VALUES (1)").ToStr())
                PrintLine("scalar=" + D.ExecuteScalar(c, "SELECT COUNT(*) FROM t").ToStr())
                rows <- D.ExecuteQuery(c, "SELECT id FROM t")
                PrintLine("rows=" + rows.Length.ToStr())
                s <- D.GetMemoryDatabaseStatistics(c)
                PrintLine("tables=" + s.TotalTables.ToStr() + "|records=" + s.TotalRecords.ToStr())
                o <- D.CreateOrm(c)
                PrintLine("orm-created")
                tx <- D.BeginTransaction(c)
                D.RollbackTransaction(tx)
                tx2 <- D.BeginTransaction(c)
                D.CommitTransaction(tx2)
                PrintLine("tx-ok")
                D.ClearMemoryDatabase(c)
                D.ResetMemoryDatabase(c)
                D.CloseConnection(c)
                PrintLine("mem-done")
                s2 <- D.CreateSqliteConnection("Data Source=:memory:")
                D.OpenConnection(s2)
                PrintLine("q=" + D.ExecuteScalar(s2, "SELECT 1").ToStr())
                PrintLine("sel=" + ExecuteScalar(s2, "SELECT 1").ToStr())
                D.CloseConnection(s2)
                PrintLine("db-alias-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "nonquery=0\n" + "ins=1\n"
                        + "scalar=1\n" + "rows=1\n"
                        + "tables=1|records=1\n" + "orm-created\n"
                        + "tx-ok\n" + "mem-done\n"
                        + "q=1\n" + "sel=1\n"
                        + "db-alias-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB003-N1",
            ApiIds = [
                "API-MOD-284", "API-MOD-285", "API-MOD-286", "API-MOD-287", "API-MOD-288", "API-MOD-290",
                "API-MOD-292", "API-MOD-294", "API-MOD-295", "API-MOD-296", "API-MOD-297", "API-MOD-299",
                "API-MOD-302", "API-MOD-303"
            ],
            ScenarioIds = [
                "API-MOD-284:boundary", "API-MOD-285:boundary", "API-MOD-286:boundary", "API-MOD-287:boundary",
                "API-MOD-288:boundary", "API-MOD-290:boundary", "API-MOD-292:boundary", "API-MOD-294:boundary",
                "API-MOD-295:boundary", "API-MOD-296:boundary", "API-MOD-297:boundary", "API-MOD-299:boundary",
                "API-MOD-302:boundary", "API-MOD-303:boundary"
            ],
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateInMemoryConnection()
                Database.OpenConnection(c)
                PrintLine("nq0=" + Database.ExecuteNonQuery(c, "CREATE TABLE e (id INTEGER)").ToStr())
                PrintLine("scalar0=" + Database.ExecuteScalar(c, "SELECT COUNT(*) FROM e").ToStr())
                rows <- Database.ExecuteQuery(c, "SELECT id FROM e")
                PrintLine("rows0=" + rows.Length.ToStr())
                s <- Database.GetMemoryDatabaseStatistics(c)
                PrintLine("tables0=" + s.TotalTables.ToStr() + "|records0=" + s.TotalRecords.ToStr())
                tx <- Database.BeginTransaction(c)
                Database.CommitTransaction(tx)
                PrintLine("empty-tx-ok")
                tx2 <- Database.BeginTransaction(c)
                Database.RollbackTransaction(tx2)
                PrintLine("empty-rollback-ok")
                Database.ClearMemoryDatabase(c)
                PrintLine("clear-ok")
                Database.ResetMemoryDatabase(c)
                PrintLine("reset-ok")
                Database.CloseConnection(c)
                PrintLine("db-bnd-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "nq0=0\n" + "scalar0=0\n"
                        + "rows0=0\n" + "tables0=1|records0=0\n"
                        + "empty-tx-ok\n" + "empty-rollback-ok\n"
                        + "clear-ok\n" + "reset-ok\n"
                        + "db-bnd-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB004-N1",
            ApiIds = [
                "API-MOD-284", "API-MOD-285", "API-MOD-286", "API-MOD-287", "API-MOD-290", "API-MOD-292",
                "API-MOD-294", "API-MOD-295", "API-MOD-296", "API-MOD-297", "API-MOD-299", "API-MOD-302",
                "API-MOD-303"
            ],
            ScenarioIds = [
                "API-MOD-284:invalid_args_negative", "API-MOD-285:invalid_args_negative",
                "API-MOD-286:invalid_args_negative", "API-MOD-287:invalid_args_negative",
                "API-MOD-290:invalid_args_negative", "API-MOD-292:invalid_args_negative",
                "API-MOD-294:invalid_args_negative", "API-MOD-295:invalid_args_negative",
                "API-MOD-296:invalid_args_negative", "API-MOD-297:invalid_args_negative",
                "API-MOD-299:invalid_args_negative", "API-MOD-302:invalid_args_negative",
                "API-MOD-303:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateInMemoryConnection()
                Database.OpenConnection(c)
                n <- 0
                try { Database.BeginTransaction() } catch (x) { n <- n + 1 }
                try { Database.ClearMemoryDatabase() } catch (x) { n <- n + 1 }
                try { Database.CloseConnection() } catch (x) { n <- n + 1 }
                try { Database.CommitTransaction() } catch (x) { n <- n + 1 }
                try { Database.CreateOrm() } catch (x) { n <- n + 1 }
                try { Database.CreateSqliteConnection() } catch (x) { n <- n + 1 }
                try { Database.ExecuteNonQuery() } catch (x) { n <- n + 1 }
                try { Database.ExecuteQuery() } catch (x) { n <- n + 1 }
                try { Database.ExecuteScalar() } catch (x) { n <- n + 1 }
                try { Database.GetMemoryDatabaseStatistics() } catch (x) { n <- n + 1 }
                try { Database.OpenConnection() } catch (x) { n <- n + 1 }
                try { Database.ResetMemoryDatabase() } catch (x) { n <- n + 1 }
                try { Database.RollbackTransaction() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "arity=13\n")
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
