using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statements;

/// <summary>
/// 文档注释边界：注释行号与下一声明归属不受前置注释、空语句影响。
/// </summary>
[Collection("Sequential")]
public class DocCommentBoundaryTests
{
    [Fact]
    public void PrecedingCommentsAndSemicolons_KeepDocCommentLinesAndOwnership()
    {
        var path = Path.Combine(ParserCorpusCatalog.SyntaxDirectory, "doc_comment_boundary.old8");
        var source = File.ReadAllText(path);
        var tokens = LangTokenizer.Tokenize(source);

        var docs = tokens.Where(t => t.Type == LangTokenType.DocComment).ToList();
        Assert.Equal([8, 13, 19], docs.Select(t => t.Line).ToArray());
        Assert.Equal([" 函数 0 的文档注释", " 函数 1 的文档注释", " 类 0 的文档注释"],
            docs.Select(t => t.Value).ToArray());

        var program = new Old8Lang.LangParser.LangParser(tokens, source).ParseProgram();
        ParserTestAssertions.AssertParsed(program, source);
        Assert.Equal(3, program.ImportStatements.Count);
        Assert.Empty(program.OtherStatements);

        var first = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        var second = Assert.IsType<FuncInit>(program.ImportStatements[1]);
        var sample = Assert.IsType<ClassInit>(program.ImportStatements[2]);

        Assert.Equal("first", first.Id?.IdName);
        Assert.Equal("second", second.Id?.IdName);
        Assert.Equal("Sample", sample.ClassName);
        Assert.Equal("函数 0 的文档注释", first.Syntax.DocComment?.Summary);
        Assert.Equal("函数 1 的文档注释", second.Syntax.DocComment?.Summary);
        Assert.Equal("类 0 的文档注释", sample.Syntax.DocComment?.Summary);
    }

    [Fact]
    public void DocComment_AttachesOnlyToNextDeclaration()
    {
        const string source = """
                            func first() {
                            }
                            /// 仅属于第二个函数
                            func second() {
                            }
                            func third() {
                            }
                            """;
        var tokens = LangTokenizer.Tokenize(source);
        var program = new Old8Lang.LangParser.LangParser(tokens, source).ParseProgram();

        Assert.Equal(3, program.ImportStatements.Count);
        var first = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        var second = Assert.IsType<FuncInit>(program.ImportStatements[1]);
        var third = Assert.IsType<FuncInit>(program.ImportStatements[2]);

        Assert.Null(first.Syntax.DocComment);
        Assert.Equal("仅属于第二个函数", second.Syntax.DocComment?.Summary);
        Assert.Null(third.Syntax.DocComment);
    }
}
