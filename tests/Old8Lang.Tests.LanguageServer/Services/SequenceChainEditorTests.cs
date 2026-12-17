using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// 惰性/异步序列链的补全、悬停、签名帮助与显式 await 结果类型测试。
/// </summary>
public class SequenceChainEditorTests
{
    private const string Uri = "file:///sequence-chain.old8";

    private static string CreateCode() =>
        "func main() -> void {\n" +
        "    values: list <- [1, 2, 3]\n" +
        "    l: LazySequence <- values.AsLazy()\n" +
        "    a: AsyncSequence <- values.AsAsync()\n" +
        "    x <- l.Where(f)\n" +
        "    y <- a.Buffer(2)\n" +
        "    r <- l.Where(f)\n" +
        "    s <- a.ParallelMap(callback, 2, 4, ordered: true)\n" +
        "    t <- await a.ToListAsync()\n" +
        "    u <- await a.ForEachAsync(callback)\n" +
        "}\n";

    [Fact]
    public async Task SequenceChain_CompletionExposesCatalogMembers()
    {
        var manager = new DocumentManager();
        manager.UpdateDocument(Uri, CreateCode());
        var completion = new CompletionHandler(manager);

        var lazy = await completion.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = new Position(4, 11) // x <- l.|
        }, CancellationToken.None);
        var lazyLabels = lazy.Items.Select(item => item.Label).ToList();
        Assert.Contains("Where", lazyLabels);
        Assert.Contains("Select", lazyLabels);
        Assert.Contains("ToList", lazyLabels);
        Assert.Contains("AsAsync", lazyLabels);
        Assert.DoesNotContain("source", lazyLabels);

        var asyncSeq = await completion.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = new Position(5, 11) // y <- a.|
        }, CancellationToken.None);
        var asyncLabels = asyncSeq.Items.Select(item => item.Label).ToList();
        Assert.Contains("ParallelMap", asyncLabels);
        Assert.Contains("Buffer", asyncLabels);
        Assert.Contains("WithCancellation", asyncLabels);
        Assert.Contains("ToListAsync", asyncLabels);
        Assert.Contains("ForEachAsync", asyncLabels);
        Assert.DoesNotContain("Where", asyncLabels);

        var lazyDetail = lazy.Items.First(item => item.Label == "Where");
        Assert.Contains("LazySequence", lazyDetail.Detail ?? string.Empty);
        var asyncDetail = asyncSeq.Items.First(item => item.Label == "ToListAsync");
        Assert.Contains("Task<List<T>>", asyncDetail.Detail ?? string.Empty);
    }

    [Fact]
    public async Task SequenceChain_HoverAndSignatureHelpUseSharedCatalog()
    {
        var manager = new DocumentManager();
        manager.UpdateDocument(Uri, CreateCode());
        var hoverHandler = new HoverHandler(manager);
        var signatureHandler = new SignatureHelpHandler(manager);

        var hover = await hoverHandler.Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = new Position(6, 12) // r <- l.Where
        }, CancellationToken.None);
        Assert.NotNull(hover);
        var hoverText = hover!.Contents.MarkupContent?.Value ?? string.Empty;
        Assert.Contains("Where", hoverText);
        Assert.Contains("LazySequence", hoverText);
        Assert.Contains("重复消费", hoverText);

        var sig = await signatureHandler.Handle(new SignatureHelpParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = new Position(7, 52) // s <- a.ParallelMap(callback, 2, 4, ordered: true|)
        }, CancellationToken.None);
        Assert.NotNull(sig);
        Assert.Equal(3, sig!.ActiveParameter);
        var info = Assert.Single(sig.Signatures);
        Assert.Contains("callback:function", info.Label);
        Assert.Contains("ordered:bool", info.Label);
    }

    [Fact]
    public void AwaitResultType_UnwrapsTaskAndList()
    {
        Assert.Equal("list", SequenceEditorSupport.AwaitResultType("Task<List<T>>"));
        Assert.Equal("void", SequenceEditorSupport.AwaitResultType("Task<void>"));
        Assert.Equal("any", SequenceEditorSupport.AwaitResultType("Task<any>"));
        Assert.Equal("int", SequenceEditorSupport.AwaitResultType("int"));
        Assert.Equal("list", SequenceEditorSupport.AwaitResultType(
            SequenceEditorSupport.InferMemberType("AsyncSequence", "ToListAsync")));
        Assert.Equal("void", SequenceEditorSupport.AwaitResultType(
            SequenceEditorSupport.InferMemberType("AsyncSequence", "ForEachAsync")));
        Assert.Equal("list", SequenceEditorSupport.AwaitResultType(
            SequenceEditorSupport.InferMemberType("LazySequence", "ToList")));
    }

    [Fact]
    public void SequenceEditorSupport_MapsReceiverAndMemberTypes()
    {
        Assert.Equal("LazySequence", SequenceEditorSupport.InferMemberType("list", "AsLazy"));
        Assert.Equal("AsyncSequence", SequenceEditorSupport.InferMemberType("array", "AsAsync"));
        Assert.Equal("LazySequence", SequenceEditorSupport.InferMemberType("LazySequence", "Where"));
        Assert.Equal("list", SequenceEditorSupport.InferMemberType("LazySequence", "ToList"));
        Assert.Equal("AsyncSequence", SequenceEditorSupport.InferMemberType("LazySequence", "AsAsync"));
        Assert.Equal("AsyncSequence", SequenceEditorSupport.InferMemberType("AsyncSequence", "ParallelMap"));
        Assert.Equal("Task<List<T>>", SequenceEditorSupport.InferMemberType("AsyncSequence", "ToListAsync"));
        Assert.Null(SequenceEditorSupport.InferMemberType("LazySequence", "NotAnOperation"));
    }
}
