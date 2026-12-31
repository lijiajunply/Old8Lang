
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Database 模块方法（API-MOD-284..304）公共行为契约。内存库与 SQLite 内存连接无需外部服务，
/// 使用宿主包装对象在同一用例内串起连接、SQL、事务与统计；ORM 实体与 Type 参数为宿主专用，
/// 语言侧统一给出可捕获的 ARGUMENT_ERROR。
/// </summary>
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
                ormBoundary <- Database.CreateOrm(c)
                PrintLine("ormBoundary=" + (ormBoundary != null).ToStr())
                sqliteBoundary <- Database.CreateSqliteConnection("Data Source=:memory:")
                Database.OpenConnection(sqliteBoundary)
                PrintLine("sqliteBoundary=" + Database.ExecuteScalar(sqliteBoundary, "SELECT 1").ToStr())
                Database.CloseConnection(sqliteBoundary)
                Database.CloseConnection(c)
                PrintLine("db-bnd-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "nq0=0\n" + "scalar0=0\n"
                        + "rows0=0\n" + "tables0=1|records0=0\n"
                        + "empty-tx-ok\n" + "empty-rollback-ok\n"
                        + "clear-ok\n" + "reset-ok\n"
                        + "ormBoundary=true\n" + "sqliteBoundary=1\n" + "db-bnd-done\n")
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
                try { Database.BeginTransaction() } catch x { n <- n + 1 }
                try { Database.ClearMemoryDatabase() } catch x { n <- n + 1 }
                try { Database.CloseConnection() } catch x { n <- n + 1 }
                try { Database.CommitTransaction() } catch x { n <- n + 1 }
                try { Database.CreateOrm() } catch x { n <- n + 1 }
                try { Database.CreateSqliteConnection() } catch x { n <- n + 1 }
                try { Database.ExecuteNonQuery() } catch x { n <- n + 1 }
                try { Database.ExecuteQuery() } catch x { n <- n + 1 }
                try { Database.ExecuteScalar() } catch x { n <- n + 1 }
                try { Database.GetMemoryDatabaseStatistics() } catch x { n <- n + 1 }
                try { Database.OpenConnection() } catch x { n <- n + 1 }
                try { Database.ResetMemoryDatabase() } catch x { n <- n + 1 }
                try { Database.RollbackTransaction() } catch x { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "arity=13\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB005-N1",
            ApiIds = ["API-MOD-293", "API-MOD-298", "API-MOD-300", "API-MOD-301", "API-MOD-304"],
            ScenarioIds = [
                "API-MOD-293:invalid_args_negative", "API-MOD-298:invalid_args_negative",
                "API-MOD-300:invalid_args_negative", "API-MOD-301:invalid_args_negative",
                "API-MOD-304:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateInMemoryConnection()
                Database.OpenConnection(c)
                // IL/VM 的 CreateInMemoryConnection 复用同一连接串，表可能已存在，先清理保证三模式可重复执行
                Database.ExecuteNonQuery(c, "DROP TABLE IF EXISTS t")
                Database.ExecuteNonQuery(c, "CREATE TABLE t (id INTEGER, name TEXT)")
                PrintLine("ins=" + Database.ExecuteNonQuery(c, "INSERT INTO t (id, name) VALUES (@id, @name)", {"id": 1, "name": "alice"}).ToStr())
                rows <- Database.ExecuteQuery(c, "SELECT id, name FROM t")
                PrintLine("row-name=" + rows[0]["name"].ToStr())
                PrintLine("scalar=" + Database.ExecuteScalar(c, "SELECT COUNT(*) FROM t WHERE name = @name", {"name": "alice"}).ToStr())
                o <- Database.CreateOrm(c)
                n <- 0
                try { Database.Insert(o, {"name": "bob"}) } catch x { n <- n + 1 }
                try { Database.Update(o, {"name": "bob"}) } catch x { n <- n + 1 }
                try { Database.Delete(o, {"name": "bob"}) } catch x { n <- n + 1 }
                try { Database.QueryAll(o, "User") } catch x { n <- n + 1 }
                try { Database.QueryById(o, "User", 1) } catch x { n <- n + 1 }
                PrintLine("hostonly=" + n.ToStr())
                Database.CloseConnection(c)
                PrintLine("db-host-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "ins=1\nrow-name=alice\nscalar=1\nhostonly=5\ndb-host-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB006-N1",
            ApiIds = ["API-MOD-293", "API-MOD-298", "API-MOD-304"],
            ScenarioIds = [
                "API-MOD-293:invalid_args_negative", "API-MOD-298:invalid_args_negative",
                "API-MOD-304:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                class User {
                    public Id:int <- 1
                    public Name:string <- "bob"
                }
                class Admin : User { }
                c <- Database.CreateInMemoryConnection()
                Database.OpenConnection(c)
                o <- Database.CreateOrm(c)
                func check(name, action) {
                    try {
                        action()
                        PrintLine(name + "=accepted")
                    } catch e {
                        PrintLine(name + "=" + e.ErrorCode + "|" + e.Message.Contains("宿主 CLR 实体").ToStr())
                    }
                }
                check("insert", () -> { Database.Insert(o, User()) })
                check("update", () -> { Database.Update(o, User()) })
                check("delete", () -> { Database.Delete(o, User()) })
                check("derived", () -> { Database.Insert(o, Admin()) })
                check("list", () -> { Database.Insert(o, [1, 2]) })
                Database.CloseConnection(c)
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "insert=ARGUMENT_ERROR|true\nupdate=ARGUMENT_ERROR|true\n" +
                        "delete=ARGUMENT_ERROR|true\nderived=ARGUMENT_ERROR|true\nlist=ARGUMENT_ERROR|true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB007-N1",
            ApiIds = [.. Enumerable.Range(331, 7).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(331, 7)], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                class Base { public Id <- null }
                class User : Base {
                    public Name:string <- "bob"
                    public Age:int <- 30
                    private secret <- "s"
                }
                c <- Database.CreateSqliteConnection("Data Source=:memory:")
                Database.OpenConnection(c)
                Database.ExecuteNonQuery(c, "CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT, Age INTEGER)")
                users <- Database.Table(c, "users")
                PrintLine(users.Insert({"Name": "alice", "Age": 20}))
                PrintLine(users.Insert(User()))
                PrintLine(users.Find(1))
                PrintLine(users.Update({"Id": 1, "Age": 21}))
                PrintLine(users.Find(1)["Age"] + users.Find(1)["Name"].Length)
                PrintLine(users.Where("Age >= @min ORDER BY Age DESC", {"min": 18}).Map((r) -> r["Name"]))
                PrintLine(users.Where({"Name": "bob", "Age": {30, 40}}).Length)
                PrintLine(users.Delete(1))
                PrintLine(users.All().Map((r) -> r["Id"]))
                tx <- Database.BeginTransaction(c)
                users.Insert({"Name": "tx"})
                PrintLine(users.All().Length)
                Database.RollbackTransaction(tx)
                PrintLine(users.All().Length)
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1\n2\n{\"Id\": 1, \"Name\": \"alice\", \"Age\": 20}\n1\n26\n[\"bob\", \"alice\"]\n1\n1\n[2]\n2\n1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB008-N1",
            ApiIds = [.. Enumerable.Range(331, 7).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(331, 7)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database as D
                import { Table } from Database
                c <- D.CreateSqliteConnection("Data Source=:memory:")
                D.OpenConnection(c)
                D.ExecuteNonQuery(c, "CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT, Age INTEGER)")
                users <- Table(c, "users", "Name")
                users.Insert({"Name": "alice", "Age": 1})
                PrintLine(users.Find("alice")["Age"])
                PrintLine(users.Update({"Name": "alice", "Age": 2}))
                PrintLine(users.Where({"Age": 2}).Length)
                PrintLine(D.Table(c, "users", key: "Name").All().Length)
                PrintLine(users.Delete("alice"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1\n1\n1\n1\n1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB009-N1",
            ApiIds = [.. Enumerable.Range(331, 7).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(331, 7)], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateSqliteConnection("Data Source=:memory:")
                Database.OpenConnection(c)
                Database.ExecuteNonQuery(c, "CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT, Age INTEGER)")
                users <- Database.Table(c, "users")
                text <- "中'\"`; DROP TABLE users; --"
                PrintLine(users.Insert({"Id": null, "Name": text}))
                PrintLine(users.Insert({"Id": 10, "Name": "x", "Age": null}))
                PrintLine(users.Find(1)["Name"] == text)
                PrintLine(users.Find(99) == null)
                PrintLine(users.Update({"Id": 99, "Age": 1}).ToStr() + users.Delete(99).ToStr())
                PrintLine(users.Where({"Age": null}).Length)
                PrintLine(users.Where({"Age": {null, 5}, "Name": text}).Length)
                PrintLine(users.Where({"Id": []}).Length)
                PrintLine(users.Where("Name IN @names", {"names": ["x", "y"]}).Length)
                Database.ExecuteNonQuery(c, "CREATE TABLE \"odd ; name\" (Id INTEGER PRIMARY KEY, \"a b\" TEXT, \"列\" TEXT)")
                odd <- Database.Table(c, "odd ; name")
                odd.Insert({"a b": "1", "列": "2"})
                PrintLine(odd.All()[0]["a b"] + odd.Where({"列": "2"})[0]["列"])
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1\n10\ntrue\ntrue\n00\n2\n1\n0\n1\n12\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-DB010-N1",
            ApiIds = [.. Enumerable.Range(331, 7).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(331, 7)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["sqlite_memory"],
            SourceCode = """
                import Database
                c <- Database.CreateSqliteConnection("Data Source=:memory:")
                Database.OpenConnection(c)
                Database.ExecuteNonQuery(c, "CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT, Age INTEGER)")
                func CodeOf(action) {
                    try {
                        action()
                        return "accepted"
                    } catch e {
                        return e.ErrorCode
                    }
                }
                users <- Database.Table(c, "users")
                PrintLine(CodeOf(() -> { Database.Table(1, "users") }))
                PrintLine(CodeOf(() -> { Database.Table(c, "") }))
                PrintLine(CodeOf(() -> { users.Insert({}) }))
                PrintLine(CodeOf(() -> { users.Insert({"Id": null}) }))
                PrintLine(CodeOf(() -> { users.Insert([1]) }))
                PrintLine(CodeOf(() -> { users.Insert({"Name": {1, 2}}) }))
                PrintLine(CodeOf(() -> { users.Insert({1: 2}) }))
                PrintLine(CodeOf(() -> { users.Update({"Name": "x"}) }))
                PrintLine(CodeOf(() -> { users.Update({"Id": 1}) }))
                PrintLine(CodeOf(() -> { users.Delete(null) }))
                PrintLine(CodeOf(() -> { users.Find([1]) }))
                PrintLine(CodeOf(() -> { users.Where({}) }))
                PrintLine(CodeOf(() -> { users.Where(" ") }))
                PrintLine(CodeOf(() -> { users.Where({"Id": 1}, {"a": 1}) }))
                PrintLine(CodeOf(() -> { users.All(1) }))
                PrintLine(CodeOf(() -> { users.Where({"Nmae": "Nmae"}) }))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: string.Concat(Enumerable.Repeat("ARGUMENT_ERROR\n", 15)) + "INVALID_OPERATION_ERROR\n")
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
    /// 外部服务器连接的正常、别名与空连接串边界由 <see cref="ApiModuleGapContractTests"/> 覆盖；
    /// 真实服务器往返由环境档验证。ORM 增删改与 QueryById/QueryAll 是宿主专用入口，
    /// 语言侧由 API-MOD-DB005-N1 验证可捕获诊断。
    /// </summary>
    [Fact]
    public void ServerConnectionBoundaryCases_AreRegisteredInGapSuite()
    {
        foreach (var id in new[] { 289, 291 })
        {
            var scenario = $"API-MOD-{id}:boundary";
            Assert.Contains(ApiModuleGapContractTests.Cases,
                c => c.ApiIds.Contains($"API-MOD-{id}") && c.ScenarioIds.Contains(scenario));
        }
    }

    [Fact]
    public void DatabaseSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
