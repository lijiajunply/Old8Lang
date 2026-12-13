using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statements;

/// <summary>
/// for-in 与 async for-in 共享标识符列表解析时的特征测试。
/// 固定单/多标识符绑定、位置与错误消息，供实现收敛前后对照。
/// </summary>
[Collection("Sequential")]
public class ForInIdentifierListCharacterizationTests
{
    private static T LoopOf<T>(BlockStatement program) where T : OldStatement =>
        program.ImportStatements.Concat(program.OtherStatements).OfType<T>().Single();

    [Fact]
    public void ForIn_SingleIdentifier_BindsOnlyMainId()
    {
        var program = ParserTestHost.Parse("for item in items { PrintLine(item) }");
        var loop = LoopOf<ForInStatement>(program);

        Assert.Equal("item", loop.Id.IdName);
        Assert.Single(loop.Ids);
        Assert.Equal(4, loop.Id.Position.Column);
        Assert.Equal(1, loop.Id.Position.Line);
    }

    [Fact]
    public void ForIn_MultipleIdentifiers_BindsAllIdsInOrder()
    {
        var program = ParserTestHost.Parse("for key, value in pairs { PrintLine(key) }");
        var loop = LoopOf<ForInStatement>(program);

        Assert.Equal(new[] { "key", "value" }, loop.Ids.Select(id => id.IdName));
        Assert.Equal(4, loop.Ids[0].Position.Column);
        Assert.Equal(9, loop.Ids[1].Position.Column);
    }

    [Fact]
    public void AsyncForIn_SingleIdentifier_BindsOnlyMainId()
    {
        var program = ParserTestHost.Parse("async for item in stream { PrintLine(item) }");
        var loop = LoopOf<AsyncForInStatement>(program);

        Assert.Equal("item", loop.Id.IdName);
        Assert.Single(loop.Ids);
        Assert.Equal(10, loop.Id.Position.Column);
    }

    [Fact]
    public void AsyncForIn_MultipleIdentifiers_BindsAllIdsInOrder()
    {
        var program = ParserTestHost.Parse("async for key, value in stream { PrintLine(key) }");
        var loop = LoopOf<AsyncForInStatement>(program);

        Assert.Equal(new[] { "key", "value" }, loop.Ids.Select(id => id.IdName));
        Assert.Equal(10, loop.Ids[0].Position.Column);
        Assert.Equal(15, loop.Ids[1].Position.Column);
    }

    [Theory]
    [InlineData("for in items { }")]
    [InlineData("async for in stream { }")]
    public void ForIn_NonIdentifier_ThrowsExpectedIdentifier(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("期望标识符", error.Message);
        Assert.Equal(1, error.Position.Line);
    }
}