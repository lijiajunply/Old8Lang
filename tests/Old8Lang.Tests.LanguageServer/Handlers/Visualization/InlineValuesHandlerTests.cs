using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Visualization;

/// <summary>
/// InlineValuesHandler 单元测试：验证无快照时的标准 DAP 协议映射（VariableLookup / EvaluatableExpression）、
/// 调试变量快照联动时的 InlineValueText 渲染、StoppedLocation 截断以及快照清理。
/// </summary>
public class InlineValuesHandlerTests
{
    [Fact]
    public async Task WithoutSnapshot_EmitsVariableLookupAndEvaluatableExpressionUpToStoppedLocation()
    {
        var code =
            "class Box {\n" +           // 0
            "    public size: int <- 0\n" + // 1
            "}\n" +                     // 2
            "func calc(a: int, box: Box) -> int {\n" + // 3
            "    total <- a + box.size\n" + // 4
            "    afterStop <- total * 2\n" + // 5
            "    return afterStop\n" +   // 6
            "}\n";

        var documentManager = new DocumentManager();
        var debugService = new DebugProfilerService();
        const string uri = "file:///inline-values.old8";
        documentManager.UpdateDocument(uri, code);

        var handler = new InlineValuesHandler(documentManager, debugService);
        var result = await handler.Handle(new InlineValueParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.From(uri)),
            Range = new LspRange(new Position(3, 0), new Position(7, 0)),
            Context = new InlineValueContext
            {
                FrameId = 1,
                StoppedLocation = new LspRange(new Position(4, 0), new Position(4, 26))
            }
        }, CancellationToken.None);

        Assert.NotNull(result);
        var items = result.ToList();

        // 参数 a / 局部变量 total 应生成 InlineValueVariableLookup
        Assert.Contains(items, i => i is InlineValueVariableLookup { VariableName: "a" });
        Assert.Contains(items, i => i is InlineValueVariableLookup { VariableName: "total" });
        // 成员表达式 box.size 应生成 InlineValueEvaluatableExpression
        Assert.Contains(items, i => i is InlineValueEvaluatableExpression { Expression: "box.size" });
        // 暂停点之后的行（line 5 的 afterStop）不得提前输出
        Assert.DoesNotContain(items, i => i is InlineValueVariableLookup { VariableName: "afterStop" });
    }

    [Fact]
    public async Task WithDebugSnapshot_EmitsInlineValueTextAndClearsOnResume()
    {
        var code =
            "func add(x: int, y: int) -> int {\n" + // 0
            "    sum <- x + y\n" +                   // 1
            "    return sum\n" +                     // 2
            "}\n";

        var documentManager = new DocumentManager();
        var debugService = new DebugProfilerService();
        const string uri = "file:///inline-snapshot.old8";
        documentManager.UpdateDocument(uri, code);

        var snapshotHandler = new UpdateDebugSnapshotHandler(debugService);
        var updated = await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri,
            FrameId = 1,
            StoppedLine = 2,
            Variables = new Dictionary<string, string>
            {
                ["x"] = "10",
                ["y"] = "25",
                ["sum"] = "35"
            }
        }, CancellationToken.None);
        Assert.True(updated);

        var handler = new InlineValuesHandler(documentManager, debugService);
        var result = await handler.Handle(new InlineValueParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.From(uri)),
            Range = new LspRange(new Position(0, 0), new Position(3, 0)),
            Context = new InlineValueContext
            {
                FrameId = 1,
                StoppedLocation = new LspRange(new Position(2, 0), new Position(2, 14))
            }
        }, CancellationToken.None);

        Assert.NotNull(result);
        var items = result.ToList();
        Assert.Contains(items, i => i is InlineValueText { Text: "x = 10" });
        Assert.Contains(items, i => i is InlineValueText { Text: "y = 25" });
        Assert.Contains(items, i => i is InlineValueText { Text: "sum = 35" });

        // 清除快照后回退为标准 VariableLookup
        await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri,
            FrameId = 1,
            Clear = true
        }, CancellationToken.None);

        var afterClear = await handler.Handle(new InlineValueParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.From(uri)),
            Range = new LspRange(new Position(0, 0), new Position(3, 0)),
            Context = new InlineValueContext
            {
                FrameId = 1,
                StoppedLocation = new LspRange(new Position(2, 0), new Position(2, 14))
            }
        }, CancellationToken.None);

        Assert.DoesNotContain(afterClear!, i => i is InlineValueText);
        Assert.Contains(afterClear!, i => i is InlineValueVariableLookup { VariableName: "sum" });
    }

    [Fact]
    public async Task Snapshots_AreIsolatedByFrameAndSession_AndAmbiguousRequestsHideValues()
    {
        const string code =
            "func outer(x: int) -> int {\n" + // 0
            "    y <- x + 1\n" +             // 1
            "    return inner(x)\n" +         // 2
            "}\n" +                           // 3
            "func inner(x: int) -> int {\n" + // 4
            "    return x * 2\n" +            // 5
            "}\n";
        const string uri = "file:///frame-isolation.old8";
        var documentManager = new DocumentManager();
        var service = new DebugProfilerService();
        documentManager.UpdateDocument(uri, code);
        var snapshotHandler = new UpdateDebugSnapshotHandler(service);
        var inlineHandler = new InlineValuesHandler(documentManager, service);

        // 同一会话两个栈帧各自保存同名的 x，不互相覆盖。
        Assert.True(await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 1, FrameId = 1, StoppedLine = 2,
            Variables = new Dictionary<string, string> { ["x"] = "10", ["y"] = "11" }
        }, CancellationToken.None));
        Assert.True(await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 1, FrameId = 2, StoppedLine = 5,
            Variables = new Dictionary<string, string> { ["x"] = "99" }
        }, CancellationToken.None));

        async Task<List<InlineValueBase>> Query(int frameId, int stoppedLine)
        {
            var response = await inlineHandler.Handle(new InlineValueParams
            {
                TextDocument = new TextDocumentIdentifier(DocumentUri.From(uri)),
                Range = new LspRange(new Position(0, 0), new Position(6, 0)),
                Context = new InlineValueContext
                {
                    FrameId = frameId,
                    StoppedLocation = new LspRange(new Position(stoppedLine, 0), new Position(stoppedLine, 20))
                }
            }, CancellationToken.None);
            return response!.ToList();
        }

        var outer = await Query(1, 2);
        Assert.Contains(outer, i => i is InlineValueText { Text: "x = 10" });
        var inner = await Query(2, 5);
        Assert.Contains(inner, i => i is InlineValueText { Text: "x = 99" });
        Assert.DoesNotContain(inner, i => i is InlineValueText { Text: "x = 10" });
        // 未指定栈帧时多帧无法唯一映射，隐藏快照值，保留标准查找项。
        var ambiguousFrame = await Query(0, 5);
        Assert.DoesNotContain(ambiguousFrame, i => i is InlineValueText);

        // 第二个会话调试同一文件：同一帧号也保持隔离；无会话映射的标准请求隐藏值。
        Assert.True(await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-b", PauseGeneration = 1, FrameId = 1, StoppedLine = 2,
            Variables = new Dictionary<string, string> { ["x"] = "200" }
        }, CancellationToken.None));
        var ambiguousSession = await Query(1, 2);
        Assert.DoesNotContain(ambiguousSession, i => i is InlineValueText);
        Assert.Equal("10", service.GetVariableSnapshot(uri, 1, sessionId: "session-a")!.Variables["x"]);
        Assert.Equal("200", service.GetVariableSnapshot(uri, 1, sessionId: "session-b")!.Variables["x"]);

        // 继续后清除只影响指定会话，且迟到的旧代次响应被拒绝。
        await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 1, Clear = true
        }, CancellationToken.None);
        Assert.Null(service.GetVariableSnapshot(uri, 1, sessionId: "session-a"));
        Assert.False(await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 1, FrameId = 1, StoppedLine = 2,
            Variables = new Dictionary<string, string> { ["x"] = "late" }
        }, CancellationToken.None));
        Assert.Equal("200", service.GetVariableSnapshot(uri, 1, sessionId: "session-b")!.Variables["x"]);

        // 新暂停代次被接受；旧代次清除不会使新快照失效。
        Assert.True(await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 2, FrameId = 1, StoppedLine = 2,
            Variables = new Dictionary<string, string> { ["x"] = "20" }
        }, CancellationToken.None));
        await snapshotHandler.Handle(new UpdateDebugSnapshotRequest
        {
            Uri = uri, SessionId = "session-a", PauseGeneration = 1, Clear = true
        }, CancellationToken.None);
        Assert.Equal("20", service.GetVariableSnapshot(uri, 1, sessionId: "session-a")!.Variables["x"]);
    }

    [Fact]
    public async Task Snapshot_DocumentVersionMismatch_HidesInlineTextUntilCurrentVersionSnapshotArrives()
    {
        const string code =
            "func calc(x: int) -> int {\n" +
            "    sum <- x + 1\n" +
            "    return sum\n" +
            "}\n";
        const string uri = "file:///version-isolation.old8";
        var documentManager = new DocumentManager();
        var service = new DebugProfilerService();
        documentManager.UpdateDocument(uri, code, documentVersion: 1);
        var handler = new InlineValuesHandler(documentManager, service);

        service.UpdateVariableSnapshot(
            uri, 1, 2, new Dictionary<string, string> { ["x"] = "7", ["sum"] = "8" },
            "session-a", 1, documentVersion: 1);

        async Task<List<InlineValueBase>> Query()
        {
            var response = await handler.Handle(new InlineValueParams
            {
                TextDocument = new TextDocumentIdentifier(DocumentUri.From(uri)),
                Range = new LspRange(new Position(0, 0), new Position(3, 0)),
                Context = new InlineValueContext
                {
                    FrameId = 1,
                    StoppedLocation = new LspRange(new Position(2, 0), new Position(2, 16))
                }
            }, CancellationToken.None);
            return response!.ToList();
        }

        Assert.Contains(await Query(), i => i is InlineValueText { Text: "sum = 8" });

        // 文档被编辑到新版本后，旧版本快照值必须隐藏。
        documentManager.UpdateDocument(uri, code + "\n", documentVersion: 2);
        var stale = await Query();
        Assert.DoesNotContain(stale, i => i is InlineValueText);

        Assert.True(service.UpdateVariableSnapshot(
            uri, 1, 2, new Dictionary<string, string> { ["sum"] = "9" },
            "session-a", 1, documentVersion: 2));
        var fresh = await Query();
        Assert.Contains(fresh, i => i is InlineValueText { Text: "sum = 9" });
    }
}
