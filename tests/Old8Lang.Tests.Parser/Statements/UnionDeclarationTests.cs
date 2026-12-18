using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser;

[Collection("Sequential")]
public class UnionDeclarationTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, "union_syntax.old8").ParseProgram();
    }

    [Fact]
    public void GenericUnion_WithNullaryAndPayloadTags_Parses()
    {
        var program = Parse("""
            union LoadState<T> {
                Loading
                Success(data:T)
                Failed(message:string, code:int)
            }
            """);
        Assert.Single(program.ImportStatements);
        var declaration = Assert.IsType<ClassInit>(program.ImportStatements[0]);
        Assert.Equal("LoadState", declaration.ClassName);
    }

    [Fact]
    public void UnionConstructionAndGenericSwitchPatterns_Parse()
    {
        var program = Parse("""
            union LoadState<T> {
                Loading
                Success(data:T)
                Failed(message:string)
            }
            value <- LoadState<string>.Success("ok")
            idle <- LoadState<string>.Loading()
            text <- switch value {
                case LoadState<string>.Loading() -> "loading"
                case LoadState<string>.Success(data) -> "ok:" + data
                case LoadState<string>.Failed(message) -> "fail:" + message
            }
            """);
        Assert.True(program.Total >= 4);
    }

    [Fact]
    public void ContextualUnion_IdentifierBindingAndMember_RemainCompatible()
    {
        var program = Parse("""
            union <- 1
            obj <- {union: union}
            PrintLine(union + obj.union)
            """);
        Assert.True(program.Total > 0);
    }

    [Theory]
    [InlineData("union Empty { }", "至少需要声明一个标签")]
    [InlineData("union U { A A }", "重复声明")]
    [InlineData("union U : Base { A }", "不支持继承或 mixin")]
    [InlineData("union U { A(x:int,) }", "不允许尾随逗号")]
    [InlineData("union U { A(x:int, x:string) }", "重复声明")]
    [InlineData("union U { _ }", "不能作为 union 标签名")]
    [InlineData("union U { __union_tag }", "保留内部前缀")]
    [InlineData("union U { A(x:int) B(y:int,) }", "不允许尾随逗号")]
    public void IllegalUnionDeclarations_AreRejected(string code, string message)
    {
        var error = Assert.Throws<SyntaxError>(() => Parse(code));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void UnionPattern_TrailingComma_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() => Parse("""
            union U { A(x:int) }
            v <- switch U.A(1) { case U.A(x,): x }
            """));
        Assert.Contains("不允许尾随逗号", error.Message);
    }
}
