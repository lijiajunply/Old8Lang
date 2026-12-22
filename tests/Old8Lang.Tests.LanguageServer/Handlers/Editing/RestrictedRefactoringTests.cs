using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

/// <summary>
/// I2：导入排版、本地批量修复、纯字面量内联与只读提取的安全放行/拒绝用例。
/// </summary>
public class RestrictedRefactoringTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-restricted-" + Guid.NewGuid().ToString("N"));

    public RestrictedRefactoringTests()
    {
        Directory.CreateDirectory(_root);
    }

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

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, content);
        return path;
    }

    private static string ToUri(string path) => DocumentUri.FromFileSystemPath(path).ToString();

    private static Range TokenRange(string code, string token, int occurrence = 0)
    {
        var start = FindIndex(code, token, occurrence);
        var prefix = code[..start];
        var line = prefix.Count(ch => ch == '\n');
        var lastNewline = prefix.LastIndexOf('\n');
        var column = lastNewline >= 0 ? start - lastNewline - 1 : start;
        return new Range(new Position(line, column), new Position(line, column + token.Length));
    }

    private static Range SubstringRange(string code, string substring, int occurrence = 0)
    {
        var start = FindIndex(code, substring, occurrence);
        var prefix = code[..start];
        var line = prefix.Count(ch => ch == '\n');
        var lastNewline = prefix.LastIndexOf('\n');
        var column = lastNewline >= 0 ? start - lastNewline - 1 : start;
        return new Range(new Position(line, column), new Position(line, column + substring.Length));
    }

    private static int FindIndex(string code, string needle, int occurrence)
    {
        var index = -1;
        var from = 0;
        for (var i = 0; i <= occurrence; i++)
        {
            index = code.IndexOf(needle, from, StringComparison.Ordinal);
            Assert.True(index >= 0, $"未找到第 {occurrence + 1} 个 '{needle}'");
            from = index + 1;
        }

        return index;
    }

    private static string Apply(string original, IEnumerable<TextEdit> edits)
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
            if (text[index] == '\r')
            {
                index++;
            }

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

        return index + character;
    }

    private static async Task<List<CodeAction>> RequestActionsAsync(
        DocumentManager manager,
        string uri,
        Range range,
        string? only = null)
    {
        var handler = new CodeActionHandler(manager);
        var context = new CodeActionContext
        {
            Diagnostics = new Container<Diagnostic>()
        };
        if (only != null)
        {
            context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(),
                Only = new Container<CodeActionKind>(new CodeActionKind(only))
            };
        }

        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Range = range,
            Context = context
        }, CancellationToken.None);
        return result is null
            ? []
            : [.. result.Where(item => item.IsCodeAction).Select(item => item.CodeAction!)];
    }

    private (DocumentManager Manager, WorkspaceIndex Index, string MainUri, string MainText, DocumentParseResult Document)
        SetUpWorkspace(string mainText, params (string Path, string Content)[] files)
    {
        Write("o8package.json", "{\"projectName\":\"restricted\"}");
        foreach (var (path, content) in files)
        {
            Write(path, content);
        }

        var mainPath = Write("main.old8", mainText);
        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);
        var document = manager.UpdateDocument(ToUri(mainPath), mainText);
        return (manager, index, ToUri(mainPath), mainText, document);
    }

    [Fact]
    public async Task OrganizeImports_MergesAdjacentSameModule_PreservesCommentsOrderAndUnusedImports()
    {
        const string uriText = "file:///organize.old8";
        var code =
            "import { alpha, beta } from \"./lib.old8\"\n" +
            "import { beta, gamma } from \"./lib.old8\"\n" +
            "import { other } from \"./other.old8\"\n" +
            "// keep comment\n" +
            "import { delta } from \"./lib.old8\"\n" +
            "alpha()\n";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uriText, code, documentVersion: 4);

        var direct = OrganizeImportsAnalyzer.Analyze(document);
        Assert.True(direct.IsAllowed);
        Assert.NotNull(direct.Edit);
        var change = Assert.Single(direct.Edit!.DocumentChanges!.Select(c => c.TextDocumentEdit!));
        Assert.Equal(4, change.TextDocument.Version);
        var edit = Assert.Single(change.Edits);
        var applied = Apply(code, [edit]);
        Assert.Contains(
            "import { alpha, beta, gamma } from \"./lib.old8\"\n" +
            "import { other } from \"./other.old8\"\n" +
            "// keep comment\n" +
            "import { delta } from \"./lib.old8\"\n",
            applied);
        // 不删除未使用导入。
        Assert.Contains("other", applied);
        Assert.Contains("delta", applied);

        var actions = await RequestActionsAsync(
            manager, uriText, new Range(new Position(0, 0), new Position(0, 0)), "source.organizeImports");
        var organize = Assert.Single(actions);
        Assert.Equal(CodeActionKind.SourceOrganizeImports, organize.Kind);
        Assert.NotNull(organize.Edit);
        Assert.Null(organize.Disabled);
        Assert.Equal(4, organize.Edit!.DocumentChanges!.Single().TextDocumentEdit!.TextDocument.Version);
    }

    [Fact]
    public void OrganizeImports_DuplicateSpecifier_IsDeduplicated()
    {
        const string uriText = "file:///dedupe-import.old8";
        var code = "import { alpha, alpha, beta } from \"./lib.old8\"\nPrintLine(alpha)\n";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uriText, code);

        var result = OrganizeImportsAnalyzer.Analyze(document);

        Assert.True(result.IsAllowed);
        var edit = Assert.Single(result.Edit!.Changes![new Uri(uriText)]);
        Assert.Equal("import { alpha, beta } from \"./lib.old8\"", edit.NewText);
    }

    [Fact]
    public async Task OrganizeImports_CommentPartitionAndAliasConflict_AreDisabledWithReasonAndZeroEdits()
    {
        const string partitionUri = "file:///partition.old8";
        var partitionCode =
            "import { a } from \"./lib.old8\"\n" +
            "// comment partition\n" +
            "import { b } from \"./lib.old8\"\n";
        var partitionManager = new DocumentManager();
        var partitionDoc = partitionManager.UpdateDocument(partitionUri, partitionCode);
        var partition = OrganizeImportsAnalyzer.Analyze(partitionDoc);
        Assert.False(partition.IsAllowed);
        Assert.Null(partition.Edit);
        Assert.Contains("注释", partition.Reason);

        var partitionActions = await RequestActionsAsync(
            partitionManager,
            partitionUri,
            new Range(new Position(0, 0), new Position(0, 0)),
            "source.organizeImports");
        var partitionAction = Assert.Single(partitionActions);
        Assert.Null(partitionAction.Edit);
        Assert.NotNull(partitionAction.Disabled);
        Assert.Contains("注释", partitionAction.Disabled!.Reason);

        const string aliasUri = "file:///alias-conflict.old8";
        var aliasCode =
            "import { foo as x } from \"./lib.old8\"\n" +
            "import { bar as x } from \"./lib.old8\"\n";
        var aliasManager = new DocumentManager();
        var aliasDoc = aliasManager.UpdateDocument(aliasUri, aliasCode);
        var alias = OrganizeImportsAnalyzer.Analyze(aliasDoc);
        Assert.False(alias.IsAllowed);
        Assert.Null(alias.Edit);
        Assert.Contains("本地名称", alias.Reason);

        var aliasActions = await RequestActionsAsync(
            aliasManager,
            aliasUri,
            new Range(new Position(0, 0), new Position(0, 0)),
            "source.organizeImports");
        var aliasAction = Assert.Single(aliasActions);
        Assert.Null(aliasAction.Edit);
        Assert.NotNull(aliasAction.Disabled);
        Assert.Contains("本地名称", aliasAction.Disabled!.Reason);
    }

    [Fact]
    public async Task BatchFix_CaseCorrectionAndUniqueAutoImport_AreCombinedInVersionedEdit()
    {
        var main =
            "func demo() -> void {\n" +
            "    PrintLine(Greet())\n" +
            "    PrintLine(helper())\n" +
            "}\n" +
            "func greet() -> string {\n" +
            "    return \"hi\"\n" +
            "}\n";
        var (manager, _, mainUri, _, document) =
            SetUpWorkspace(main, ("lib.old8", "func helper() -> string {\n    return \"help\"\n}\n"));
        Assert.NotEmpty(document.Diagnostics);

        var direct = LocalBatchFixAnalyzer.Analyze(document, manager.WorkspaceIndex);
        Assert.True(direct.IsAllowed);
        Assert.NotNull(direct.Edit);
        Assert.Equal(2, direct.FixCount);
        var change = Assert.Single(direct.Edit!.DocumentChanges!.Select(c => c.TextDocumentEdit!));
        Assert.Equal(document.DocumentVersion, change.TextDocument.Version);
        var edits = change.Edits.ToList();
        var applied = Apply(main, edits);
        Assert.Contains("import { helper } from \"./lib.old8\"", applied);
        Assert.Contains("PrintLine(greet())", applied);
        Assert.Contains("PrintLine(helper())", applied);
        Assert.DoesNotContain("func helper", applied); // 不生成占位定义

        var actions = await RequestActionsAsync(
            manager,
            mainUri,
            new Range(new Position(0, 0), new Position(0, 0)),
            "source.fixAll");
        var batch = Assert.Single(actions);
        Assert.Equal(CodeActionKind.SourceFixAll, batch.Kind);
        Assert.NotNull(batch.Edit);
        Assert.Null(batch.Disabled);
        Assert.Equal(document.DocumentVersion, batch.Edit!.DocumentChanges!.Single().TextDocumentEdit!.TextDocument.Version);
    }

    [Fact]
    public async Task BatchFix_AmbiguousImportSource_RefusesWholeGroupWithDisabledReason()
    {
        var main =
            "func demo() -> void {\n" +
            "    PrintLine(helper())\n" +
            "}\n";
        var (manager, _, mainUri, _, document) = SetUpWorkspace(
            main,
            ("first.old8", "func helper() -> int {\n    return 1\n}\n"),
            ("second.old8", "func helper() -> int {\n    return 2\n}\n"));
        Assert.NotEmpty(document.Diagnostics);

        var direct = LocalBatchFixAnalyzer.Analyze(document, manager.WorkspaceIndex);
        Assert.False(direct.IsAllowed);
        Assert.Null(direct.Edit);
        Assert.Contains("多个不同的导入来源", direct.Reason);

        var actions = await RequestActionsAsync(
            manager,
            mainUri,
            new Range(new Position(0, 0), new Position(0, 0)),
            "source.fixAll");
        var batch = Assert.Single(actions);
        Assert.Null(batch.Edit);
        Assert.NotNull(batch.Disabled);
        Assert.Contains("多个不同的导入来源", batch.Disabled!.Reason);
    }

    [Fact]
    public async Task InlineVariable_PureLiteralSingleRead_ProducesVersionedEdits()
    {
        const string uriText = "file:///inline.old8";
        var code =
            "func demo() -> int {\n" +
            "    value <- 42\n" +
            "    return value + 1\n" +
            "}\n";
        var manager = new DocumentManager();
        _ = manager.UpdateDocument(uriText, code, documentVersion: 9);
        var range = TokenRange(code, "value");

        var actions = await RequestActionsAsync(manager, uriText, range, "refactor.inline");
        var inline = Assert.Single(actions);
        Assert.Equal(CodeActionKind.RefactorInline, inline.Kind);
        Assert.Null(inline.Disabled);
        Assert.NotNull(inline.Edit);
        var change = Assert.Single(inline.Edit!.DocumentChanges!.Select(c => c.TextDocumentEdit!));
        Assert.Equal(9, change.TextDocument.Version);
        var edits = change.Edits.ToList();
        var applied = Apply(code, edits);
        Assert.Equal(
            "func demo() -> int {\n" +
            "    return 42 + 1\n" +
            "}\n",
            applied);
        // 只读请求不得改动文档。
        Assert.Equal(code, manager.GetDocument(uriText)!.Text);
    }

    [Theory]
    [InlineData("func demo() -> int {\n    value <- GetValue()\n    return value\n}\n", "纯标量字面量")]
    [InlineData("func demo() -> int {\n    value <- 42\n    return value + value\n}\n", "读取 2 次")]
    [InlineData("func demo() -> int {\n    value <- 42\n    value <- 43\n    return value\n}\n", "重新赋值")]
    [InlineData("func demo() -> int {\n    // note\n    value <- 42\n    return value\n}\n", "注释")]
    [InlineData("value <- 42\nPrintLine(value)\n", "顶层变量")]
    public async Task InlineVariable_UnsafeCandidates_AreDisabledWithReasonAndZeroEdits(string code, string expectedReason)
    {
        const string uriText = "file:///inline-unsafe.old8";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uriText, code);
        var range = TokenRange(code, "value");

        var direct = InlineVariableAnalyzer.Analyze(document, range);
        Assert.False(direct.IsAllowed);
        Assert.True(direct.IsApplicable);
        Assert.Null(direct.Edit);
        Assert.Contains(expectedReason, direct.Reason);

        var actions = await RequestActionsAsync(manager, uriText, range, "refactor.inline");
        var action = Assert.Single(actions);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains(expectedReason, action.Disabled!.Reason);
    }

    [Fact]
    public async Task InlineVariable_ParameterAndMultilineSelection_AreNotOffered()
    {
        const string uriText = "file:///inline-not-offered.old8";
        var paramCode = "func demo(value: int) -> int {\n    return value\n}\n";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uriText, paramCode);
        var paramResult = InlineVariableAnalyzer.Analyze(document, TokenRange(paramCode, "value"));
        Assert.False(paramResult.IsAllowed);
        Assert.True(paramResult.IsApplicable);
        Assert.Contains("参数", paramResult.Reason);

        var actions = await RequestActionsAsync(manager, uriText, TokenRange(paramCode, "value"), "refactor.inline");
        var disabled = Assert.Single(actions);
        Assert.Null(disabled.Edit);
        Assert.NotNull(disabled.Disabled);

        var multilineCode = "func demo() -> int {\n    value <- 42\n    return value\n}\n";
        var multilineManager = new DocumentManager();
        multilineManager.UpdateDocument(uriText, multilineCode);
        var multilineRange = new Range(new Position(1, 4), new Position(2, 11));
        var multilineActions = await RequestActionsAsync(multilineManager, uriText, multilineRange, "refactor.inline");
        Assert.Empty(multilineActions);
    }

    [Fact]
    public async Task ExtractVariable_SemanticUnsafeSelections_AreDisabledWithReasonAndZeroEdits()
    {
        const string uriText = "file:///extract-semantic.old8";
        var code =
            "func Compute(x: int) -> int {\n" +
            "    return x\n" +
            "}\n" +
            "func demo() -> int {\n" +
            "    alpha <- 1\n" +
            "    result <- Compute(alpha)\n" +
            "    return result\n" +
            "}\n";
        var manager = new DocumentManager();
        manager.UpdateDocument(uriText, code, documentVersion: 6);
        var callRange = SubstringRange(code, "Compute(alpha)");

        var callActions = await RequestActionsAsync(manager, uriText, callRange, "refactor.extract");
        var callAction = Assert.Single(callActions, action => action.Title.StartsWith("提取为变量", StringComparison.Ordinal));
        Assert.Null(callAction.Edit);
        Assert.NotNull(callAction.Disabled);
        Assert.Contains("调用", callAction.Disabled!.Reason);

        var unresolvedCode =
            "func demo() -> int {\n" +
            "    result <- missing + 1\n" +
            "    return result\n" +
            "}\n";
        var unresolvedManager = new DocumentManager();
        unresolvedManager.UpdateDocument(uriText, unresolvedCode, documentVersion: 7);
        var unresolvedRange = SubstringRange(unresolvedCode, "missing + 1");

        var unresolvedActions = await RequestActionsAsync(
            unresolvedManager, uriText, unresolvedRange, "refactor.extract");
        var unresolvedAction = Assert.Single(
            unresolvedActions, action => action.Title.StartsWith("提取为变量", StringComparison.Ordinal));
        Assert.Null(unresolvedAction.Edit);
        Assert.NotNull(unresolvedAction.Disabled);
        Assert.Contains("无法解析绑定", unresolvedAction.Disabled!.Reason);

        // 只读请求不得修改已打开文档或版本。
        Assert.Equal(code, manager.GetDocument(uriText)!.Text);
        Assert.Equal(6, manager.GetDocument(uriText)!.DocumentVersion);
        Assert.Equal(unresolvedCode, unresolvedManager.GetDocument(uriText)!.Text);
        Assert.Equal(7, unresolvedManager.GetDocument(uriText)!.DocumentVersion);
    }
}
