using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Modules.StandardLibrary;

/// <summary>
/// Database 查询行（DapperRow）到语言字典的转换回归（批次 42）。
/// 缺陷背景：行对象只显式实现 <c>IDictionary&lt;string, object&gt;</c>，运行时原先强转非泛型
/// <c>IDictionary</c> 失败，语言侧打印为「字典转换失败」字符串。
/// </summary>
[Collection("Sequential")]
public class DatabaseRowDictionaryTests
{
    [Fact]
    public void ExecuteQuery_Row_PrintsAsLanguageDictionary()
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            const string code = """
                import Database
                conn <- Database.CreateInMemoryConnection("dapper_row_interp")
                Database.OpenConnection(conn)
                Database.ExecuteNonQuery(conn, "CREATE TABLE users (Id INTEGER, Name TEXT)")
                Database.ExecuteNonQuery(conn, "INSERT INTO users (Id, Name) VALUES (1, 'alice')")
                rows <- Database.ExecuteQuery(conn, "SELECT Id, Name FROM users")
                PrintLine(rows[0]["Name"])
                PrintLine(rows[0])
                """;

            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = writer.ToString().Replace("\r\n", "\n");
        Assert.DoesNotContain("字典转换失败", output);
        Assert.Equal("alice\n{\"Id\": 1, \"Name\": \"alice\"}\n", output);
    }
}
