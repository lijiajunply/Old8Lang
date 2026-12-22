using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

public class SafetyGateTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-safety-gate-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理失败
        }
    }

    private static async Task<CodeAction?> RequestExtractAsync(
        DocumentManager manager,
        string uri,
        Range range)
    {
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Range = range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>() }
        }, CancellationToken.None);

        return result?
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .FirstOrDefault(action => action.Kind == CodeActionKind.RefactorExtract);
    }

    private static Range LineRange(int startLine, int endLineExclusive) =>
        new(new Position(startLine, 0), new Position(endLineExclusive, 0));

    private static string ApplyChanges(string original, IEnumerable<TextEdit> edits)
    {
        var text = original;
        foreach (var edit in edits
                     .OrderByDescending(e => e.Range.Start.Line)
                     .ThenByDescending(e => e.Range.Start.Character))
        {
            var start = OffsetOf(text, edit.Range.Start.Line, edit.Range.Start.Character);
            var end = OffsetOf(text, edit.Range.End.Line, edit.Range.End.Character);
            text = text[..start] + (edit.NewText) + text[end..];
        }

        return text;
    }

    private static int OffsetOf(string text, int line, int character)
    {
        var currentLine = 0;
        var index = 0;
        while (currentLine < line && index < text.Length)
        {
            if (text[index] == '\r') index++;
            if (index < text.Length && text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else if (index < text.Length && text[index] == '\r')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        return Math.Min(index + character, text.Length);
    }

    [Fact]
    public async Task ExtractFunction_UnsafeSample_IsDisabledWithReason()
    {
        var samplePath = Path.Combine(
            ResourceLocator.RepositoryRoot,
            "tests", "TestFiles", "Integration", "Ide", "提取", "unsafe.old8");
        var code = File.ReadAllText(samplePath);
        var uri = "file:///unsafe.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);

        // 第 2 行 total <- outer + 2 读取选区外局部 outer
        var action = await RequestExtractAsync(manager, uri, LineRange(1, 2));

        Assert.NotNull(action);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains("外部", action.Disabled!.Reason);
    }

    [Fact]
    public async Task ExtractFunction_SelfContainedStatements_ProducesVersionedEdits()
    {
        var code = "x <- 1\ny <- 2\nPrintLine(x + y)\n";
        var uri = "file:///safe.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code, documentVersion: 4);

        var action = await RequestExtractAsync(manager, uri, LineRange(0, 3));

        Assert.NotNull(action);
        Assert.Null(action.Disabled);
        Assert.NotNull(action.Edit);
        var edit = action.Edit!;
        Assert.NotNull(edit.Changes);
        var edits = edit.Changes![new Uri(uri)].ToList();
        Assert.Equal(2, edits.Count);

        var insert = edits.Single(e => !string.IsNullOrEmpty(e.NewText) && e.NewText.Contains("func "));
        Assert.Contains("func extractedFunction():void", insert.NewText);
        Assert.Contains("\tx <- 1", insert.NewText);
        Assert.Contains("\tPrintLine(x + y)", insert.NewText);

        var call = edits.Single(e => e.NewText == "extractedFunction()");
        Assert.Equal(0, call.Range.Start.Line);

        var applied = ApplyChanges(code, edits);
        Assert.StartsWith("extractedFunction()", applied);
        Assert.Contains("func extractedFunction():void", applied);

        Assert.NotNull(edit.DocumentChanges);
        var documentChange = Assert.Single(edit.DocumentChanges!);
        Assert.True(documentChange.IsTextDocumentEdit);
        Assert.Equal(4, documentChange.TextDocumentEdit!.TextDocument.Version);
        Assert.Equal(2, documentChange.TextDocumentEdit.Edits.Count());
    }

    [Fact]
    public async Task ExtractFunction_PreservesRegularCommentsAndAvoidsFunctionNameCollision()
    {
        var code =
            "func extractedFunction():void {\n}\na <- 1 // 保留注释\nPrintLine(a)\n";
        var uri = "file:///comments.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);

        var action = await RequestExtractAsync(manager, uri, LineRange(2, 4));

        Assert.NotNull(action);
        Assert.Null(action.Disabled);
        var edits = action.Edit!.Changes![new Uri(uri)].ToList();
        var insert = edits.Single(e => e.NewText.Contains("func "));
        Assert.Contains("func extractedFunction2():void", insert.NewText);
        Assert.Contains("// 保留注释", insert.NewText);
        Assert.Contains(edits, e => e.NewText == "extractedFunction2()");
    }

    [Theory]
    [InlineData("a <- 1\nPrintLine(a)\n", 0, 1, "选区外仍被使用")]
    [InlineData("a <- 1\nb <- 2\n", 0, 1, "选区外仍被使用")] // 下方 b 未被选，但 a 后续未用；此例由半行/完整行判定另行验证
    public async Task ExtractFunction_OutsideUseOrPartialSelection_IsDisabled(
        string code, int startLine, int endLineExclusive, string expectedReasonPart)
    {
        if (code == "a <- 1\nb <- 2\n")
        {
            // 改为半行选区，确认非完整行被拒绝
            var halfUri = "file:///half.old8";
            var halfManager = new DocumentManager();
            halfManager.UpdateDocument(halfUri, code);
            var halfAction = await RequestExtractAsync(halfManager, halfUri,
                new Range(new Position(0, 0), new Position(0, 5)));
            Assert.NotNull(halfAction);
            Assert.NotNull(halfAction.Disabled);
            Assert.Contains("完整", halfAction.Disabled!.Reason);
            return;
        }

        var uri = "file:///outside.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var action = await RequestExtractAsync(manager, uri, LineRange(startLine, endLineExclusive));
        Assert.NotNull(action);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains(expectedReasonPart, action.Disabled!.Reason);
    }

    [Fact]
    public async Task ExtractFunction_ControlFlowEscapeAndDocComment_AreDisabled()
    {
        var uri = "file:///control.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "func demo() -> int {\n    return 1\n}\n");
        var returnAction = await RequestExtractAsync(manager, uri, LineRange(1, 2));
        Assert.NotNull(returnAction);
        Assert.NotNull(returnAction.Disabled);
        Assert.Contains("控制流", returnAction.Disabled!.Reason);

        var docUri = "file:///doc.old8";
        manager.UpdateDocument(docUri, "/// 文档注释\nPrintLine(1)\n");
        var docAction = await RequestExtractAsync(manager, docUri, LineRange(0, 2));
        Assert.NotNull(docAction);
        Assert.NotNull(docAction.Disabled);
        Assert.Contains("注释", docAction.Disabled!.Reason);
    }

    [Fact]
    public async Task ExtractFunction_ExternalWriteAndNameConflict_AreDisabled()
    {
        var uri = "file:///conflict.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "total <- 0\ntotal <- 1\nPrintLine(total)\n");

        var action = await RequestExtractAsync(manager, uri, LineRange(1, 2));

        Assert.NotNull(action);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.True(action.Disabled!.Reason.Contains("外部") || action.Disabled.Reason.Contains("冲突"));
    }

    [Fact]
    public async Task ExtractFunction_LocalFunctionReferenceAndExternalLocal_AreDisabled()
    {
        var uri = "file:///nested-func.old8";
        var manager = new DocumentManager();
        var code =
            "func outer() -> void {\n" +
            "    func inner() -> void {\n" +
            "        PrintLine(1)\n" +
            "    }\n" +
            "    inner()\n" +
            "}\n";
        manager.UpdateDocument(uri, code);

        var action = await RequestExtractAsync(manager, uri, LineRange(4, 5));

        Assert.NotNull(action);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains("局部函数", action.Disabled!.Reason);
    }

    [Fact]
    public async Task ExtractFunction_PreservesFirstLineIndentationAtCallSite()
    {
        var code = "    x <- 1\n    PrintLine(x)\n";
        var uri = "file:///indented.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);

        var action = await RequestExtractAsync(manager, uri, LineRange(0, 2));

        Assert.NotNull(action);
        Assert.Null(action.Disabled);
        var edits = action.Edit!.Changes![new Uri(uri)].ToList();
        var call = edits.Single(e => e.Range.Start.Line == 0 && e.Range.End.Line == 1);
        Assert.Equal("    extractedFunction()", call.NewText);
        var applied = ApplyChanges(code, edits);
        Assert.StartsWith("    extractedFunction()\n", applied);
    }

    [Fact]
    public async Task ExtractFunction_NonTopLevelSymbolReference_IsDisabledWithScopeReason()
    {
        var uri = "file:///nested-class.old8";
        var manager = new DocumentManager();
        var code =
            "func outer() -> void {\n" +
            "    class LocalType {\n" +
            "    }\n" +
            "    x <- LocalType()\n" +
            "}\n";
        manager.UpdateDocument(uri, code);

        var action = await RequestExtractAsync(manager, uri, LineRange(3, 4));

        Assert.NotNull(action);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains("嵌套作用域", action.Disabled!.Reason);
    }

    private (DocumentManager Manager, WorkspaceIndex Index, string LeftUri, string RightUri) CreateWorkspace(
        string leftText, string rightText, int leftVersion = 3, int rightVersion = 7)
    {
        Directory.CreateDirectory(_root);
        var leftPath = Path.Combine(_root, "left.old8");
        var rightPath = Path.Combine(_root, "right.old8");
        File.WriteAllText(leftPath, leftText);
        File.WriteAllText(rightPath, rightText);

        var leftUri = DocumentUri.FromFileSystemPath(leftPath).ToString();
        var rightUri = DocumentUri.FromFileSystemPath(rightPath).ToString();

        var manager = new DocumentManager();
        manager.UpdateDocument(leftUri, leftText, documentVersion: leftVersion);
        manager.UpdateDocument(rightUri, rightText, documentVersion: rightVersion);

        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        return (manager, index, leftUri, rightUri);
    }

    [Fact]
    public async Task Rename_DuplicateExports_OnlyRewritesBoundFile()
    {
        Directory.CreateDirectory(_root);
        var sampleDir = Path.Combine(
            ResourceLocator.RepositoryRoot,
            "tests", "TestFiles", "Integration", "Ide", "重名");
        foreach (var name in new[] { "left.old8", "right.old8" })
        {
            File.Copy(Path.Combine(sampleDir, name), Path.Combine(_root, name));
        }

        var leftUri = DocumentUri.FromFileSystemPath(Path.Combine(_root, "left.old8")).ToString();
        var rightUri = DocumentUri.FromFileSystemPath(Path.Combine(_root, "right.old8")).ToString();
        var manager = new DocumentManager();
        manager.UpdateDocument(leftUri, File.ReadAllText(Path.Combine(_root, "left.old8")));
        manager.UpdateDocument(rightUri, File.ReadAllText(Path.Combine(_root, "right.old8")));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);

        var handler = new RenameHandler(manager, index);
        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(leftUri) },
            Position = new Position(0, 6),
            NewName = "renamedExport"
        }, CancellationToken.None);

        Assert.NotNull(result);
        var changes = result.DocumentChanges!.Select(dc => dc.TextDocumentEdit!).ToList();
        var onlyChange = Assert.Single(changes);
        Assert.Equal(leftUri, onlyChange.TextDocument.Uri.ToString());
        Assert.All(onlyChange.Edits, edit => Assert.Equal("renamedExport", edit.NewText));
        Assert.Contains(onlyChange.Edits, edit => edit.Range.Start.Line == 0);
        Assert.Contains(onlyChange.Edits, edit => edit.Range.Start.Line == 3);
    }

    [Fact]
    public async Task Rename_CrossFile_ReturnsVersionedDocumentChangesAndSkipsLocalShadowing()
    {
        var defs = "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n";
        var usage =
            "import { sharedAdd } from \"./left.old8\"\n" +
            "func demo() -> int {\n" +
            "    sharedAdd <- 1\n" +
            "    return sharedAdd\n" +
            "}\n" +
            "result <- sharedAdd(1, 2)\n";
        var (manager, index, leftUri, rightUri) = CreateWorkspace(defs, usage);

        var handler = new RenameHandler(manager, index);
        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(rightUri) },
            Position = new Position(5, 12),
            NewName = "combine"
        }, CancellationToken.None);

        Assert.NotNull(result);
        Assert.NotNull(result.DocumentChanges);
        var documentChanges = result.DocumentChanges!.Select(dc => dc.TextDocumentEdit!).ToList();
        Assert.Equal(2, documentChanges.Count);

        var defsChange = Assert.Single(documentChanges, dc => dc.TextDocument.Uri.ToString() == leftUri);
        Assert.Equal(3, defsChange.TextDocument.Version);
        Assert.Single(defsChange.Edits);

        var usageChange = Assert.Single(documentChanges, dc => dc.TextDocument.Uri.ToString() == rightUri);
        Assert.Equal(7, usageChange.TextDocument.Version);
        var usageEdits = usageChange.Edits.ToList();
        Assert.Equal(2, usageEdits.Count);
        Assert.Contains(usageEdits, edit => edit.Range.Start.Line == 0);
        Assert.Contains(usageEdits, edit => edit.Range.Start.Line == 5);

        // 兼容旧客户端：Changes 同步可用
        Assert.Equal(2, result.Changes!.Count);
    }

    [Fact]
    public async Task Rename_IncompleteIndexOrUnresolvedMemberReference_IsRejected()
    {
        var defs = "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n";
        var usage = "import { sharedAdd } from \"./left.old8\"\nresult <- sharedAdd(1, 2)\n";
        var (manager, index, _, rightUri) = CreateWorkspace(defs, usage);

        // 加入无法解析的文件使索引不完整
        var broken = Path.Combine(_root, "broken.old8");
        File.WriteAllText(broken, "func broken( {\n");
        index.Invalidate();

        var handler = new RenameHandler(manager, index);
        var incomplete = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(rightUri) },
            Position = new Position(1, 12),
            NewName = "combine"
        }, CancellationToken.None);
        Assert.Null(incomplete);

        // 修复索引，但加入同名成员访问引用（无法证明绑定），同样拒绝跨文件改写
        File.Delete(broken);
        File.WriteAllText(Path.Combine(_root, "member.old8"), "PrintLine(obj.sharedAdd)\n");
        index.Invalidate();

        var memberResult = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(rightUri) },
            Position = new Position(1, 12),
            NewName = "combine"
        }, CancellationToken.None);
        Assert.Null(memberResult);
    }

    [Fact]
    public async Task Rename_GlobalNameConflictWithExistingTopLevelOrVisibleLocal_IsRejected()
    {
        var defs = "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n";
        var existing = "func combine() -> int {\n    return 0\n}\n";
        var (manager, index, leftUri, _) = CreateWorkspace(defs, existing);
        var handler = new RenameHandler(manager, index);

        var topLevelConflict = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(leftUri) },
            Position = new Position(0, 6),
            NewName = "combine"
        }, CancellationToken.None);
        Assert.Null(topLevelConflict);

        var usage =
            "import { sharedAdd } from \"./left.old8\"\n" +
            "func demo() -> int {\n" +
            "    combine <- 1\n" +
            "    return sharedAdd(1, 2) + combine\n" +
            "}\n";
        var (localManager, localIndex, _, localRightUri) = CreateWorkspace(defs, usage);
        var localHandler = new RenameHandler(localManager, localIndex);
        var localConflict = await localHandler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(localRightUri) },
            Position = new Position(3, 12),
            NewName = "combine"
        }, CancellationToken.None);
        Assert.Null(localConflict);
    }

    [Fact]
    public async Task Rename_DictionaryFirstKey_IsNotRenamed()
    {
        var defs = "func target() -> int {\n    return 1\n}\n";
        var usage =
            "import { target } from \"./left.old8\"\n" +
            "info <- {target: 1}\n" +
            "value <- target()\n" +
            "PrintLine(value)\n";
        var (manager, index, leftUri, rightUri) = CreateWorkspace(defs, usage);
        var handler = new RenameHandler(manager, index);

        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(rightUri) },
            Position = new Position(2, 10),
            NewName = "renamed"
        }, CancellationToken.None);

        Assert.NotNull(result);
        var documentChanges = result.DocumentChanges!.Select(dc => dc.TextDocumentEdit!).ToList();
        var defsChange = Assert.Single(documentChanges, dc => dc.TextDocument.Uri.ToString() == leftUri);
        Assert.Single(defsChange.Edits);
        var usageChange = Assert.Single(documentChanges, dc => dc.TextDocument.Uri.ToString() == rightUri);
        var usageEdits = usageChange.Edits.ToList();
        Assert.Equal(2, usageEdits.Count);
        Assert.Contains(usageEdits, edit => edit.Range.Start.Line == 0);
        Assert.Contains(usageEdits, edit => edit.Range.Start.Line == 2);
        Assert.DoesNotContain(usageChange.Edits, edit => edit.Range.Start.Line == 1);
    }

    [Fact]
    public async Task Rename_LocalSymbol_RemainsPreciseAndVersioned()
    {
        var code =
            "func demo() -> int {\n" +
            "    x <- 1\n" +
            "    return x + 1\n" +
            "}\n" +
            "x <- 100\n" +
            "PrintLine(demo() + x)\n";
        var uri = "file:///local.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code, documentVersion: 9);
        var handler = new RenameHandler(manager);

        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(2, 11),
            NewName = "inner"
        }, CancellationToken.None);

        Assert.NotNull(result);
        var edits = result.Changes![new Uri(uri)].ToList();
        Assert.Equal(2, edits.Count);
        Assert.All(edits, e => Assert.InRange(e.Range.Start.Line, 1, 2));
        var change = Assert.Single(result.DocumentChanges!);
        Assert.Equal(9, change.TextDocumentEdit!.TextDocument.Version);
    }

    [Fact]
    public async Task Rename_InvalidIdentifier_IsRejected()
    {
        var code = "value <- 1\nPrintLine(value)\n";
        var uri = "file:///invalid-name.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new RenameHandler(manager);

        foreach (var invalid in new[] { "1abc", "a-b", "func", "", " " })
        {
            var result = await handler.Handle(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
                Position = new Position(1, 10),
                NewName = invalid
            }, CancellationToken.None);
            Assert.Null(result);
        }
    }
}
