using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 官方模块宿主集合形参（Csv 写入侧、TemplateEngine 变量字典）的三模式回归。
/// 语言列表/字典在宿主侧是 <c>List&lt;object&gt;</c> / <c>Dictionary&lt;object, object&gt;</c>，
/// 模块入口必须显式转换，不能再让宿主 InvalidCastException 逃逸。
/// </summary>
public class HostCollectionArgumentRegressionTests
{
    private static void RunAll(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "host_collection", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
    }

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"old8_host_collection_{Guid.NewGuid():N}{extension}").Replace('\\', '/');

    [Fact]
    public void WriteCsv_WithLanguageRowsAndHeaders_WritesAndReadsBack()
    {
        var path = TempPath(".csv");
        try
        {
            RunAll($$"""
                import "Csv"
                path <- "{{path}}"
                rows <- [["a", "b"], ["c", "d"]]
                Csv.WriteCsv(path, rows, ["h1", "h2"])
                back <- Csv.ReadCsv(path)
                Assert.Equal(2, back.Length)
                Assert.Equal("a", back[0][0].ToStr())
                Assert.Equal("d", back[1][1].ToStr())
                """);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void WriteCsvFromDictionary_WithLanguageDictionaryRows_WritesAndReadsBack()
    {
        var path = TempPath(".csv");
        try
        {
            RunAll($$"""
                import "Csv"
                path <- "{{path}}"
                data <- [{"name": "bob", "age": 3}, {"name": "alice", "age": 4}]
                Csv.WriteCsvFromDictionary(path, data)
                back <- Csv.ReadCsvAsDictionary(path)
                Assert.Equal(2, back.Length)
                Assert.Equal("bob", back[0]["name"].ToStr())
                Assert.Equal("3", back[0]["age"].ToStr())
                Assert.Equal("alice", back[1]["name"].ToStr())
                """);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CsvWrites_EmptyCollections_CreateEmptyFile()
    {
        var path = TempPath(".csv");
        try
        {
            RunAll($$"""
                import "Csv"
                import "File"
                path <- "{{path}}"
                Csv.WriteCsv(path, [])
                Assert.Equal(0, Csv.ReadCsv(path).Length)
                Csv.WriteCsvFromDictionary(path, [])
                Assert.Equal("", File.FileRead(path))
                """);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void TemplateEngine_WithLanguageVariables_RendersAcrossModes()
    {
        RunAll("""
            import "TemplateEngine"
            html <- TemplateEngine.RenderHtml("<h1>{{title}}</h1>", {"title": "Old8"})
            Assert.Equal("<h1>Old8</h1>", html)
            conf <- TemplateEngine.RenderConfig("n={{n}}", {"n": 7})
            Assert.Equal("n=7", conf)
            nested <- TemplateEngine.RenderHtml("<p>{{user.name}}</p>", {"user": {"name": "Ann"}})
            Assert.Equal("<p>Ann</p>", nested)
            loop <- TemplateEngine.RenderHtml("{% for item in items %}<i>{{item.name}}</i>{% endfor %}",
                {"items": [{"name": "a"}, {"name": "b"}]})
            Assert.Equal("<i>a</i><i>b</i>", loop)
            """);
    }
}
