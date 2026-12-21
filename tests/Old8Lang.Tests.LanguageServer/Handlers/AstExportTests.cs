using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.Tests.LanguageServer.Handlers;

/// <summary>
/// 验证 <c>old8lang/ast</c> 扩展协议：正常 AST 投影、语法失败降级、版本不匹配保护、UTF-16/中文/emoji/CRLF 坐标转换与截断。
/// </summary>
public class AstExportTests
{
    [Fact]
    public async Task AstHandler_ValidDocument_ReturnsVersionedAstSnapshot()
    {
        var manager = new DocumentManager();
        var uri = "file:///test/hello.old8";
        var code = "x <- 42\nfunc add(a, b) {\n    return a + b\n}\nPrintLine(add(x, 1))";
        manager.UpdateDocument(uri, code, documentVersion: 3);

        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = uri,
            DocumentVersion = 3
        }, CancellationToken.None);

        Assert.Equal("ok", snapshot.Status);
        Assert.Equal(3, snapshot.DocumentVersion);
        Assert.NotNull(snapshot.Root);
        Assert.Equal("BlockStatement", snapshot.Root!.Kind);
        Assert.True(snapshot.NodeCount > 1);
        Assert.False(snapshot.Truncated);
    }

    [Fact]
    public async Task AstHandler_VersionMismatch_ReturnsMismatchWithoutStaleTree()
    {
        var manager = new DocumentManager();
        var uri = "file:///test/mismatch.old8";
        manager.UpdateDocument(uri, "a <- 1", documentVersion: 5);

        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = uri,
            DocumentVersion = 4
        }, CancellationToken.None);

        Assert.Equal("version_mismatch", snapshot.Status);
        Assert.Null(snapshot.Root);
        Assert.Equal(5, snapshot.DocumentVersion);
    }

    [Fact]
    public async Task AstHandler_UnopenedDocument_ReturnsNotFound()
    {
        var manager = new DocumentManager();
        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = "file:///test/missing.old8",
            DocumentVersion = 1
        }, CancellationToken.None);

        Assert.Equal("not_found", snapshot.Status);
        Assert.Null(snapshot.Root);
    }

    [Fact]
    public async Task AstHandler_SyntaxError_ReturnsParseFailedWithDiagnostics()
    {
        var manager = new DocumentManager();
        var uri = "file:///test/broken.old8";
        manager.UpdateDocument(uri, "func broken( {\n  a <- \n", documentVersion: 2);

        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = uri,
            DocumentVersion = 2
        }, CancellationToken.None);

        Assert.Equal("parse_failed", snapshot.Status);
        Assert.Null(snapshot.Root);
        Assert.NotEmpty(snapshot.Diagnostics);
    }

    [Fact]
    public async Task AstHandler_ChineseEmojiAndCrLf_MapsStartPositionWithoutFabricatingEndRange()
    {
        var manager = new DocumentManager();
        var uri = "file:///test/unicode.old8";
        var code = "// 中文注释 🚀\r\nmsg <- \"你好🎉\"\r\nPrintLine(msg)\r\n";
        manager.UpdateDocument(uri, code, documentVersion: 1);

        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = uri,
            DocumentVersion = 1
        }, CancellationToken.None);

        Assert.Equal("ok", snapshot.Status);
        Assert.NotNull(snapshot.Root);
        var firstChild = snapshot.Root!.Children.FirstOrDefault(c => c.Location is not null);
        Assert.NotNull(firstChild);
        Assert.NotNull(firstChild!.Location);
        Assert.False(firstChild.Location!.HasEndRange);
        Assert.Null(firstChild.Location.Utf16Range);
        Assert.Equal(firstChild.Location.Line - 1, firstChild.Location.Utf16Start.Line);
    }

    [Fact]
    public async Task AstHandler_MaxNodesLimit_SetsTruncatedFlag()
    {
        var manager = new DocumentManager();
        var uri = "file:///test/large.old8";
        var code = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"v{i} <- {i} + {i}"));
        manager.UpdateDocument(uri, code, documentVersion: 1);

        var handler = new AstHandler(manager);
        var snapshot = await handler.Handle(new LspAstRequest
        {
            Uri = uri,
            DocumentVersion = 1,
            MaxNodes = 5
        }, CancellationToken.None);

        Assert.Equal("ok", snapshot.Status);
        Assert.True(snapshot.Truncated);
        Assert.Equal(5, snapshot.NodeCount);
    }
}
