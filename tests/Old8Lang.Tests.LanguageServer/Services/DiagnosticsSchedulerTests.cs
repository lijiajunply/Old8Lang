using System.Collections.Concurrent;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using MediatR;
using Moq;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// 实时诊断防抖与后台调度测试：验证连续编辑合并、陈旧任务取消、
/// 按需解析最新文本、保存立即刷新与关闭清理诊断。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class DiagnosticsSchedulerTests
{
    [Fact]
    public async Task RapidChanges_CoalesceIntoSingleFinalDiagnosticPublish()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.FromMilliseconds(80),
            RunInBackground = true
        });

        var published = new ConcurrentQueue<(string Uri, DocumentParseResult Result)>();
        var finalPublished = new TaskCompletionSource<DocumentParseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string uri = "file:///debounce-test.old8";

        // 连续快速发送 15 次编辑，中间穿插语法错误和未定义符号，最后一次为合法代码
        for (var i = 0; i < 14; i++)
        {
            await scheduler.ScheduleAsync(uri, $"x <- unknownVar_{i}\n", (u, r) => published.Enqueue((u, r)));
        }

        await scheduler.ScheduleAsync(uri, "x <- 42\nPrintLine(x)\n", (u, r) =>
        {
            published.Enqueue((u, r));
            finalPublished.TrySetResult(r);
        });

        var completed = await finalPublished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // 等待少量缓冲确认不会有滞后的旧发布
        await Task.Delay(120);

        Assert.Equal("x <- 42\nPrintLine(x)\n", completed.Text);
        Assert.Empty(completed.Diagnostics);
        Assert.Equal(true, published.Count <= 2);
    }

    [Fact]
    public async Task GetDocument_DuringDebounceWindow_ParsesStagedTextOnDemand()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.FromMilliseconds(500),
            RunInBackground = true
        });

        const string uri = "file:///ondemand.old8";
        documentManager.UpdateDocument(uri, "oldVar <- 1\n");

        // 触发防抖更新（500ms 后才会在后台发布诊断）
        await scheduler.ScheduleAsync(uri, "newVar <- 99\n", (_, _) => { });
        Assert.Equal(true, documentManager.HasPendingUpdate(uri));

        // 立即请求文档（模拟补全/悬停在防抖窗口内到达）应立刻拿到最新符号
        var latest = documentManager.GetDocument(uri);
        Assert.NotNull(latest); Assert.NotSame(null, latest);
        Assert.NotNull(latest.SymbolTable); Assert.NotSame(null, latest.SymbolTable);
        Assert.Equal(true, latest.SymbolTable.ContainsKey("newVar"));
        Assert.Equal(false, latest.SymbolTable.ContainsKey("oldVar"));
        Assert.Equal(false, documentManager.HasPendingUpdate(uri));
    }

    [Fact]
    public async Task CloseDocument_CancelsPendingDebounceAndClearsDiagnostics()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.FromMilliseconds(120),
            RunInBackground = true
        });

        var published = new ConcurrentQueue<PublishDiagnosticsParams>();
        var textDocument = new Mock<ITextDocumentLanguageServer>();
        textDocument
            .Setup(x => x.SendNotification(It.IsAny<IRequest>()))
            .Callback<IRequest>(req =>
            {
                if (req is PublishDiagnosticsParams p)
                {
                    published.Enqueue(p);
                }
            });

        var facade = new Mock<ILanguageServerFacade>();
        facade.SetupGet(x => x.TextDocument).Returns(textDocument.Object);

        var handler = new TextDocumentSyncHandler(documentManager, facade.Object, scheduler);
        var uri = DocumentUri.From("file:///close-cancel.old8");

        await handler.Handle(new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem
            {
                Uri = uri,
                LanguageId = "old8lang",
                Version = 1,
                Text = "x <- missingBeforeClose\n"
            }
        }, CancellationToken.None);

        // 触发防抖变更后立即关闭文档
        await handler.Handle(new DidChangeTextDocumentParams
        {
            TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = 2 },
            ContentChanges = new Container<TextDocumentContentChangeEvent>(
                new TextDocumentContentChangeEvent { Text = "y <- anotherMissing\n" })
        }, CancellationToken.None);

        await handler.Handle(new DidCloseTextDocumentParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri }
        }, CancellationToken.None);

        // 等过防抖窗口，确认被取消的后台任务不会在关闭后再次推送旧错误
        await Task.Delay(200);

        var list = published.ToArray();
        Assert.Equal(true, list.Length >= 2);
        Assert.Empty(list[^1].Diagnostics);
        Assert.Null(documentManager.GetDocument(uri.ToString()));
    }

    [Fact]
    public async Task RapidDidChanges_PublishCarriesLatestVersionAndDropsStaleVersions()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.FromMilliseconds(100),
            RunInBackground = true
        });

        var published = new ConcurrentQueue<PublishDiagnosticsParams>();
        var finalReceived = new TaskCompletionSource<PublishDiagnosticsParams>(TaskCreationOptions.RunContinuationsAsynchronously);
        var textDocument = new Mock<ITextDocumentLanguageServer>();
        textDocument
            .Setup(x => x.SendNotification(It.IsAny<IRequest>()))
            .Callback<IRequest>(req =>
            {
                if (req is PublishDiagnosticsParams p)
                {
                    published.Enqueue(p);
                    if (p.Version == 3)
                    {
                        finalReceived.TrySetResult(p);
                    }
                }
            });

        var facade = new Mock<ILanguageServerFacade>();
        facade.SetupGet(x => x.TextDocument).Returns(textDocument.Object);

        var handler = new TextDocumentSyncHandler(documentManager, facade.Object, scheduler);
        var uri = DocumentUri.From("file:///version-guard.old8");

        await handler.Handle(new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem
            {
                Uri = uri,
                LanguageId = "old8lang",
                Version = 1,
                Text = "x <- 1\nPrintLine(x)\n"
            }
        }, CancellationToken.None);

        // 连续两次快速 didChange：v2 有错误，v3 已修复
        await handler.Handle(new DidChangeTextDocumentParams
        {
            TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = 2 },
            ContentChanges = new Container<TextDocumentContentChangeEvent>(
                new TextDocumentContentChangeEvent { Text = "x <- brokenVar\n" })
        }, CancellationToken.None);

        await handler.Handle(new DidChangeTextDocumentParams
        {
            TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = 3 },
            ContentChanges = new Container<TextDocumentContentChangeEvent>(
                new TextDocumentContentChangeEvent { Text = "x <- 100\nPrintLine(x)\n" })
        }, CancellationToken.None);

        // 乱序到达的旧版本 v2 应直接被忽略
        await handler.Handle(new DidChangeTextDocumentParams
        {
            TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = 2 },
            ContentChanges = new Container<TextDocumentContentChangeEvent>(
                new TextDocumentContentChangeEvent { Text = "x <- staleLateV2\n" })
        }, CancellationToken.None);

        var finalDiag = await finalReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(150);

        Assert.Equal(3, finalDiag.Version);
        Assert.Empty(finalDiag.Diagnostics);

        var list = published.ToArray();
        // 绝不应出现 v2 的闪烁诊断
        Assert.DoesNotContain(list, p => p.Version == 2);
        Assert.Equal(1, list[0].Version);
        Assert.Equal(3, list[^1].Version);

        // 文档最新内容仍保持 v3
        var doc = documentManager.GetDocument(uri.ToString());
        Assert.NotNull(doc); Assert.NotSame(null, doc);
        Assert.Equal(3, doc.DocumentVersion);
        Assert.Equal("x <- 100\nPrintLine(x)\n", doc.Text);
    }

    [Fact]
    public async Task OverlappingAnalysis_LatestVersionPublishesLastAndIsNotEmptyOverwrittenByOldResult()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.Zero,
            RunInBackground = true
        });

        const string uri = "file:///publish-order.old8";
        documentManager.UpdateDocument(uri, "x <- 1\n", documentVersion: 1);

        var v2Publishing = new ManualResetEventSlim(false);
        var releaseV2 = new ManualResetEventSlim(false);
        var published = new List<(int? Version, int DiagnosticCount)>();
        var finalReceived = new TaskCompletionSource<DocumentParseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        await scheduler.ScheduleAsync(uri, "x <- brokenName\n", (_, result) =>
        {
            lock (published)
            {
                published.Add((result.DocumentVersion, result.Diagnostics.Count));
            }

            if (result.DocumentVersion == 2)
            {
                v2Publishing.Set();
                releaseV2.Wait(TimeSpan.FromSeconds(5));
            }
        }, documentVersion: 2);

        Assert.Equal(true, v2Publishing.Wait(TimeSpan.FromSeconds(5)));

        await scheduler.ScheduleAsync(uri, "x <- 100\nPrintLine(x)\n", (_, result) =>
        {
            lock (published)
            {
                published.Add((result.DocumentVersion, result.Diagnostics.Count));
            }
            finalReceived.TrySetResult(result);
        }, documentVersion: 3);

        Assert.Equal(3, documentManager.GetLatestDocumentVersion(uri));
        await Task.Delay(80);
        releaseV2.Set();

        var finalResult = await finalReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(120);

        Assert.Equal(3, finalResult.DocumentVersion);
        Assert.Empty(finalResult.Diagnostics);

        List<(int? Version, int DiagnosticCount)> list;
        lock (published)
        {
            list = published.ToList();
        }

        Assert.NotEmpty(list);
        Assert.Equal(3, list[^1].Version);
        Assert.Equal(0, list[^1].DiagnosticCount);
        Assert.Single(list, item => item.Version == 3);
    }

    [Fact]
    public async Task ReopenAfterClose_ResetsDocumentVersionTracking()
    {
        var documentManager = new DocumentManager();
        using var scheduler = new DiagnosticsScheduler(documentManager, new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.Zero,
            RunInBackground = false
        });

        var published = new List<PublishDiagnosticsParams>();
        var textDocument = new Mock<ITextDocumentLanguageServer>();
        textDocument
            .Setup(x => x.SendNotification(It.IsAny<IRequest>()))
            .Callback<IRequest>(req =>
            {
                if (req is PublishDiagnosticsParams p)
                {
                    published.Add(p);
                }
            });

        var facade = new Mock<ILanguageServerFacade>();
        facade.SetupGet(x => x.TextDocument).Returns(textDocument.Object);

        var handler = new TextDocumentSyncHandler(documentManager, facade.Object, scheduler);
        var uri = DocumentUri.From("file:///reopen-version.old8");

        await handler.Handle(new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem { Uri = uri, LanguageId = "old8lang", Version = 5, Text = "a <- 1\n" }
        }, CancellationToken.None);

        await handler.Handle(new DidCloseTextDocumentParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri }
        }, CancellationToken.None);

        // 重新打开后版本号从 1 重新开始，不应被关闭前的 v5 拦住
        await handler.Handle(new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem { Uri = uri, LanguageId = "old8lang", Version = 1, Text = "a <- badSym\n" }
        }, CancellationToken.None);

        Assert.Equal(3, published.Count);
        Assert.Equal(5, published[0].Version);
        Assert.Equal(1, published[2].Version);
        Assert.Contains(published[2].Diagnostics, d => d.Message.Contains("badSym"));
    }
}
