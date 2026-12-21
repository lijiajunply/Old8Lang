using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 解析器语法特征预扫描的回归：编译前分析（del/const、lock、函数引用）依赖这些提示做保守跳过，
/// 漏报会改变编译结果，因此每种可能影响分析的写法都要覆盖。
/// </summary>
public class SyntaxFeatureHintsTests
{
    private static SyntaxFeatureHints ParseHints(string code)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);
        return parser.ParseProgram().GetSyntaxHints();
    }

    [Theory]
    [InlineData("x <- 1")]
    [InlineData("PrintLine(\"hello\")")]
    public void OrdinaryProgram_IsScannedWithoutFeatureFlags(string code)
    {
        var hints = ParseHints(code);
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.Scanned));
        Assert.Equal(false, hints.HasFlag(SyntaxFeatureHints.DeleteStatement));
        Assert.Equal(false, hints.HasFlag(SyntaxFeatureHints.ConstDeclaration));
        Assert.Equal(false, hints.HasFlag(SyntaxFeatureHints.LockCall));
        Assert.Equal(false, hints.HasFlag(SyntaxFeatureHints.FunctionLikeDeclaration));
    }

    [Theory]
    [InlineData("func f() { }")]
    [InlineData("f() { }")]
    [InlineData("f(x, y) { return x }")]
    [InlineData("f() -> int { return 1 }")]
    [InlineData("f: int (x) { return x }")]
    [InlineData("g <- () -> 1")]
    [InlineData("g <- async () -> 1")]
    [InlineData("class A { greet() { } }")]
    [InlineData("interface I { draw() -> string }")]
    [InlineData("mixin M { public y:int <- x }")]
    [InlineData("mixin M { public func f() -> int { return 1 } }")]
    [InlineData("extension int { func twice() -> int { return 2 } }")]
    [InlineData("@deco\nfunc f() { }")]
    [InlineData("async func f() { }")]
    public void FunctionLikeSyntax_SetsFunctionLikeFlag(string code)
    {
        var hints = ParseHints(code);
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.Scanned));
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.FunctionLikeDeclaration));
    }

    [Fact]
    public void DeletionSyntax_SetsDeleteFlag()
    {
        var hints = ParseHints("x <- 1\ndel x");
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.Scanned));
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.DeleteStatement));
    }

    [Fact]
    public void ConstAnnotation_SetsConstFlag()
    {
        var hints = ParseHints("x : const <- 1");
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.Scanned));
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.ConstDeclaration));
    }

    [Fact]
    public void LockCall_SetsLockFlag()
    {
        var hints = ParseHints("lock(x)");
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.Scanned));
        Assert.Equal(true, hints.HasFlag(SyntaxFeatureHints.LockCall));
    }

    [Fact]
    public void HandBuiltBlock_ReportsUnknown()
    {
        var block = new BlockStatement([]);
        Assert.Equal(SyntaxFeatureHints.Unknown, block.GetSyntaxHints());
    }
}
