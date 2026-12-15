using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;
using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 固定 ParserCoreBenchmark 使用的三份 TestData 语料：输入规模、声明数量与首尾声明。
/// </summary>
[Collection("Sequential")]
public class ParserBenchmarkCorpusTests
{
    public static TheoryData<string, int, int, int, int, int, int, int, string, int> CorpusFiles =>
        new()
        {
            { "small_script_500.old8", 11686, 11314, 500, 26, 195, 221, 26, "TestClass_9", 9 },
            { "medium_project_3000.old8", 73036, 70888, 3000, 160, 1155, 1315, 160, "TestClass_59", 59 },
            { "large_script_5000.old8", 122322, 118770, 5000, 266, 1935, 2201, 266, "TestClass_99", 99 }
        };

    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void BenchmarkCorpus_ParsesToEndWithExpectedDeclarations(
        string fileName,
        int expectedBytes,
        int expectedChars,
        int expectedLines,
        int expectedDeclarations,
        int expectedOtherStatements,
        int expectedTotalStatements,
        int expectedDocComments,
        string expectedLastClass,
        int expectedLastClassIndex)
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "Old8Lang.Benchmarks", "TestData", fileName);
        var bytes = File.ReadAllBytes(path);
        var source = File.ReadAllText(path);

        Assert.Equal(expectedBytes, bytes.Length);
        Assert.Equal(expectedChars, source.Length);
        Assert.Equal(expectedLines, source.Count(c => c == '\n'));

        var tokens = LangTokenizer.Tokenize(source);
        Assert.Equal(expectedDocComments, tokens.Count(t => t.Type == LangTokenType.DocComment));

        var program = new Old8Lang.LangParser.LangParser(tokens, source).ParseProgram();
        Assert.Equal(expectedDeclarations, program.ImportStatements.Count);
        Assert.Equal(expectedOtherStatements, program.OtherStatements.Count);
        Assert.Equal(expectedTotalStatements, program.Total);

        var firstFunction = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        Assert.Equal("testFunction_0", firstFunction.Id?.IdName);
        Assert.Equal("函数 0 的文档注释", firstFunction.Syntax.DocComment?.Summary);

        var lastClass = Assert.IsType<ClassInit>(program.ImportStatements[^1]);
        Assert.Equal(expectedLastClass, lastClass.ClassName);
        Assert.Equal($"类 {expectedLastClassIndex} 的文档注释", lastClass.Syntax.DocComment?.Summary);

        var lastStatement = Assert.IsType<SetStatement>(program.OtherStatements[^1]);
        Assert.StartsWith($"dict_{expectedLines - 1} <-", lastStatement.ToString());
    }
}
