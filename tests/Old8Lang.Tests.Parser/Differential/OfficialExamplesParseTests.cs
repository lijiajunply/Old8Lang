using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// <c>Docs/examples/</c> 下的官方示例必须能按当前语法解析到文件末尾。只解析，不执行。
/// </summary>
public class OfficialExamplesParseTests
{
    private static readonly string ExamplesRoot =
        Path.Combine(ResourceLocator.RepositoryRoot, "Docs", "examples");

    /// <summary>示例文件名与其末尾完成标记。</summary>
    public static TheoryData<string, string> Examples =>
        new()
        {
            { "api-collections.old8", "api-collections-ok" },
            { "api-globals.old8", "api-globals-ok" },
            { "api-libraries.old8", "api-libraries-ok" },
            { "api-stdlib.old8", "api-stdlib-ok" },
            { "api-testing.old8", "api-testing-ok" },
            { "api-values.old8", "api-values-ok" },
            { "examples.old8", "examples-index-ok" },
            { "language-advanced.old8", "language-advanced-ok" },
            { "language-basics.old8", "language-basics-ok" },
            { "language-functions-classes.old8", "functions-classes-ok" },
            { "language-preprocessor.old8", "preprocessor-ok" }
        };

    [Theory]
    [MemberData(nameof(Examples))]
    public void OfficialExample_ParsesToEndMarker(string fileName, string endMarker)
    {
        var source = File.ReadAllText(Path.Combine(ExamplesRoot, fileName));
        // 与 -f 一致：传入符号表以执行预处理，language-preprocessor.old8 依赖这一步。
        var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(source, new PreprocessorSymbols());
        var parser = new LangParser.LangParser(tokens, headerDirectives, source, fileName);
        var program = parser.ParseProgram();

        var header = parser.GetHeaderDirectives();
        Assert.Equal(
            ["encoding", "author", "version", "date", "description"],
            header.DirectiveList.Select(directive => directive.Name));
        Assert.Equal("utf-8", header.GetDirective("encoding"));
        Assert.Equal($"PrintLine(\"{endMarker}\")", program.OtherStatements[^1].ToString());
    }

    [Fact]
    public void OfficialExamples_AreAllCovered()
    {
        var actual = Directory.EnumerateFiles(ExamplesRoot, "*.old8")
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal);

        Assert.Equal(Examples.Select(row => (string)row[0]).Order(StringComparer.Ordinal), actual);
    }
}
