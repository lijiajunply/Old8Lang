using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

/// <summary>
/// J1/J2：只读的更改签名影响清单，以及无逃逸、非导出函数参数改名的受限应用。
/// </summary>
public class ChangeSignatureTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-change-signature-" + Guid.NewGuid().ToString("N"));

    public ChangeSignatureTests()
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

    private static Position FindPosition(string code, string needle, int occurrence = 0)
    {
        var index = -1;
        var from = 0;
        for (var i = 0; i <= occurrence; i++)
        {
            index = code.IndexOf(needle, from, StringComparison.Ordinal);
            Assert.True(index >= 0, $"未找到第 {occurrence + 1} 个 '{needle}'");
            from = index + 1;
        }

        var prefix = code[..index];
        var line = prefix.Count(ch => ch == '\n');
        var lastNewline = prefix.LastIndexOf('\n');
        var column = lastNewline >= 0 ? index - lastNewline - 1 : index;
        return new Position(line, column);
    }

    private static string ApplyEdits(string code, IEnumerable<TextEdit> edits)
    {
        var ordered = edits
            .OrderByDescending(edit => edit.Range.Start.Line)
            .ThenByDescending(edit => edit.Range.Start.Character)
            .ToList();
        foreach (var edit in ordered)
        {
            var start = OffsetOf(code, edit.Range.Start.Line, edit.Range.Start.Character);
            var end = OffsetOf(code, edit.Range.End.Line, edit.Range.End.Character);
            code = code[..start] + (edit.NewText) + code[end..];
        }

        return code;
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

    private (DocumentManager Manager, WorkspaceIndex Index, string Uri, string Path) OpenInWorkspace(
        string fileName,
        string code,
        int? documentVersion = null)
    {
        var path = Path.Combine(_root, fileName);
        File.WriteAllText(path, code);
        var uri = DocumentUri.FromFileSystemPath(path).ToString();
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code, documentVersion: documentVersion);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);
        return (manager, index, uri, path);
    }

    private static async Task<ChangeSignatureImpactResponse> RequestImpactAsync(
        DocumentManager manager,
        WorkspaceIndex? index,
        string uri,
        Position position,
        string? parameterName = null,
        string? newName = null)
    {
        var handler = new ChangeSignatureImpactHandler(manager, index);
        return await handler.Handle(new ChangeSignatureImpactRequest
        {
            Uri = uri,
            Line = position.Line,
            Character = position.Character,
            ParameterName = parameterName,
            NewName = newName
        }, CancellationToken.None);
    }

    private static async Task<WorkspaceEdit?> RequestParameterRenameAsync(
        DocumentManager manager,
        WorkspaceIndex? index,
        string uri,
        Position position,
        string newName)
    {
        var handler = new RenameHandler(manager, index);
        return await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position,
            NewName = newName
        }, CancellationToken.None);
    }

    [Fact]
    public async Task J1_FunctionPassedThroughVariable_DynamicCandidateVisibleAndApplyBlocked()
    {
        var code =
            "func greet(name: string) -> string {\n" +
            "    return name\n" +
            "}\n" +
            "alias <- greet\n" +
            "result <- alias(\"bob\")\n" +
            "direct <- greet(\"ann\")\n";
        var (manager, index, uri, _) = OpenInWorkspace("main.old8", code, documentVersion: 2);

        var response = await RequestImpactAsync(
            manager, index, uri, FindPosition(code, "greet"));

        Assert.NotNull(response.Target);
        Assert.Equal("greet", response.Target!.Name);
        Assert.True(response.Counts.Declarations >= 1);
        Assert.True(response.Counts.DirectCalls >= 1);
        Assert.NotEmpty(response.UncertainCandidates);
        Assert.Contains(response.UncertainCandidates, item => item.Range.Start.Line == 3);
        Assert.Contains(response.UncertainCandidates, item => item.Range.Start.Line == 4);
        Assert.False(response.CanApply);
        Assert.NotNull(response.BlockedReason);
        Assert.Contains("无法确认", response.BlockedReason);
        Assert.Equal(response.BlockedReason, response.ApplyDisabledReason);
        Assert.Null(response.Preview);

        var rename = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "name:"), "who");
        Assert.Null(rename);
    }

    [Fact]
    public async Task J1_CleanFunction_ClassifiesDeclarationAndDirectCalls_PreviewIsReadOnly()
    {
        var code =
            "func add(a: int, b: int) -> int {\n" +
            "    return a + b\n" +
            "}\n" +
            "x <- add(1, 2)\n" +
            "y <- add(b: 3, a: 4)\n";
        var (manager, index, uri, path) = OpenInWorkspace("clean.old8", code, documentVersion: 5);
        var beforeDisk = File.ReadAllText(path);

        var response = await RequestImpactAsync(
            manager, index, uri, FindPosition(code, "add"), parameterName: "a", newName: "left");

        Assert.NotNull(response.Target);
        Assert.Equal("add", response.Target!.Name);
        Assert.True(response.IsIndexComplete);
        Assert.Equal(1, response.Counts.Declarations);
        Assert.Equal(2, response.Counts.DirectCalls);
        Assert.Equal(0, response.Counts.UncertainCandidates);
        Assert.Equal(0, response.Counts.UnwritableTargets);
        Assert.True(response.CanApply);
        Assert.Null(response.BlockedReason);

        Assert.NotNull(response.Preview);
        Assert.True(response.Preview!.IsAllowed);
        Assert.Equal("a", response.Preview.Parameter);
        Assert.Equal("left", response.Preview.NewName);
        var previewFile = Assert.Single(response.Preview.Files);
        Assert.Equal(uri, previewFile.Uri);
        Assert.Equal(5, previewFile.DocumentVersion);
        Assert.True(previewFile.IsOpen);
        Assert.Equal(3, previewFile.Edits.Count); // 参数声明 + 函数体引用 + 命名实参键
        Assert.NotNull(previewFile.Diff);
        Assert.Contains("left", previewFile.Diff!);
        Assert.Contains("a", previewFile.Diff!);

        // 只读预览不得改动磁盘或打开文档快照。
        Assert.Equal(beforeDisk, File.ReadAllText(path));
        var stillOpen = manager.GetDocument(uri);
        Assert.NotNull(stillOpen);
        Assert.Equal(code, stillOpen.Text);
        Assert.Equal(5, stillOpen.DocumentVersion);
    }

    [Fact]
    public async Task J2_ParameterRename_SynchronizesDeclarationBodyAndNamedArguments_Versioned()
    {
        var code =
            "func add(a: int, b: int) -> int {\n" +
            "    return a + b\n" +
            "}\n" +
            "x <- add(1, 2)\n" +
            "y <- add(b: 3, a: 4)\n";
        var (manager, index, uri, _) = OpenInWorkspace("rename.old8", code, documentVersion: 5);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:"), "left");

        Assert.NotNull(result);
        var changes = result.DocumentChanges!.Select(change => change.TextDocumentEdit!).ToList();
        var change = Assert.Single(changes);
        Assert.Equal(uri, change.TextDocument.Uri.ToString());
        Assert.Equal(5, change.TextDocument.Version);

        var edits = change.Edits.ToList();
        Assert.Equal(3, edits.Count);
        Assert.All(edits, edit => Assert.Equal("left", edit.NewText));
        var positions = edits
            .Select(edit => (edit.Range.Start.Line, edit.Range.Start.Character))
            .OrderBy(position => position.Line)
            .ThenBy(position => position.Character)
            .ToList();
        Assert.Contains((0, 9), positions);  // 参数声明 a
        Assert.Contains((1, 11), positions); // 函数体引用 a
        Assert.Contains((4, 15), positions); // 命名实参键 a
        Assert.DoesNotContain(positions, position => position.Line == 3); // 位置实参保持不变

        Assert.NotNull(result.Changes);
        var applied = ApplyEdits(code, result.Changes![new Uri(uri)]);
        Assert.Contains("func add(left: int, b: int)", applied);
        Assert.Contains("return left + b", applied);
        Assert.Contains("x <- add(1, 2)", applied);
        Assert.Contains("y <- add(b: 3, left: 4)", applied);
    }

    [Fact]
    public async Task J2_ParameterRename_FromNamedArgumentKey_SynchronizesWholeGroup()
    {
        var code =
            "func add(a: int, b: int) -> int {\n" +
            "    return a + b\n" +
            "}\n" +
            "x <- add(1, 2)\n" +
            "y <- add(b: 3, a: 4)\n";
        var (manager, index, uri, _) = OpenInWorkspace("rename-key.old8", code, documentVersion: 3);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:", occurrence: 1), "left");

        Assert.NotNull(result);
        var change = Assert.Single(result.DocumentChanges!.Select(c => c.TextDocumentEdit!));
        Assert.Equal(3, change.TextDocument.Version);
        var edits = change.Edits.ToList();
        Assert.Equal(3, edits.Count);
        Assert.Contains(edits, edit => edit.Range.Start.Line == 0);
        Assert.Contains(edits, edit => edit.Range.Start.Line == 1);
        Assert.Contains(edits, edit => edit.Range.Start.Line == 4);
    }

    [Fact]
    public async Task J2_ParameterRename_PublicFunction_BlockedWithZeroEdits()
    {
        var code =
            "public func add(a: int) -> int {\n" +
            "    return a\n" +
            "}\n" +
            "x <- add(1)\n";
        var (manager, index, uri, _) = OpenInWorkspace("public.old8", code);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:"), "left");

        Assert.Null(result);
    }

    [Fact]
    public async Task J2_ParameterRename_FunctionValueEscape_BlockedWithZeroEdits()
    {
        var code =
            "func add(a: int) -> int {\n" +
            "    return a\n" +
            "}\n" +
            "alias <- add\n" +
            "x <- alias(1)\n";
        var (manager, index, uri, _) = OpenInWorkspace("escape.old8", code);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:"), "left");

        Assert.Null(result);
    }

    [Fact]
    public async Task J2_ParameterRename_ExistingParameterAndBodyConflict_Blocked()
    {
        var parameterConflict =
            "func add(a: int, b: int) -> int {\n" +
            "    return a + b\n" +
            "}\n" +
            "x <- add(1, 2)\n";
        var (manager, index, uri, _) = OpenInWorkspace("conflict-param.old8", parameterConflict);
        Assert.Null(await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(parameterConflict, "a:"), "b"));

        var bodyConflict =
            "func add(a: int) -> int {\n" +
            "    total <- 1\n" +
            "    return a + total\n" +
            "}\n" +
            "x <- add(1)\n";
        var (manager2, index2, uri2, _) = OpenInWorkspace("conflict-body.old8", bodyConflict);
        Assert.Null(await RequestParameterRenameAsync(
            manager2, index2, uri2, FindPosition(bodyConflict, "a:"), "total"));
    }

    [Fact]
    public async Task J2_ParameterRename_UnresolvedNamedArgumentCallInBody_Blocked()
    {
        var code =
            "func add(a: int) -> int {\n" +
            "    x <- unknownCall(a: 1)\n" +
            "    return a\n" +
            "}\n" +
            "y <- add(1)\n";
        var (manager, index, uri, _) = OpenInWorkspace("unresolved.old8", code);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:"), "left");

        Assert.Null(result);
    }

    [Fact]
    public async Task J1J2_ExternalFileConsumer_ClassifiedUnwritableAndBlocksRename()
    {
        var defs = "func add(a: int) -> int {\n    return a\n}\n";
        var usage =
            "import { add } from \"./left.old8\"\n" +
            "result <- add(1)\n";
        var leftPath = Path.Combine(_root, "left.old8");
        var rightPath = Path.Combine(_root, "right.old8");
        File.WriteAllText(leftPath, defs);
        File.WriteAllText(rightPath, usage);
        var leftUri = DocumentUri.FromFileSystemPath(leftPath).ToString();
        var rightUri = DocumentUri.FromFileSystemPath(rightPath).ToString();

        var manager = new DocumentManager();
        manager.UpdateDocument(leftUri, defs, documentVersion: 1);
        manager.UpdateDocument(rightUri, usage, documentVersion: 2);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);

        var impact = await RequestImpactAsync(manager, index, leftUri, FindPosition(defs, "add"));
        Assert.NotNull(impact.Target);
        Assert.Equal(1, impact.Counts.Declarations);
        Assert.Contains(impact.DirectCalls, item => item.Uri == rightUri);
        Assert.NotEmpty(impact.UnwritableTargets);
        Assert.False(impact.CanApply);
        Assert.NotNull(impact.BlockedReason);

        var rename = await RequestParameterRenameAsync(
            manager, index, leftUri, FindPosition(defs, "a:"), "left");
        Assert.Null(rename);
    }

    [Fact]
    public async Task J1J2_IncompleteIndex_BlocksPreviewAndRename()
    {
        var code =
            "func add(a: int) -> int {\n" +
            "    return a\n" +
            "}\n" +
            "x <- add(1)\n";
        var (manager, index, uri, _) = OpenInWorkspace("incomplete.old8", code, documentVersion: 4);
        File.WriteAllText(Path.Combine(_root, "broken.old8"), "func broken( {\n    return\n");

        var impact = await RequestImpactAsync(
            manager, index, uri, FindPosition(code, "add"), newName: null);
        Assert.False(impact.IsIndexComplete);
        Assert.NotNull(impact.IndexIncompleteReason);
        Assert.False(impact.CanApply);
        Assert.NotNull(impact.BlockedReason);

        var rename = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "a:"), "left");
        Assert.Null(rename);
    }

    [Fact]
    public async Task J2_ParameterRename_MethodParameter_Blocked()
    {
        var code =
            "class Greeter {\n" +
            "    func greet(name: string) -> string {\n" +
            "        return name\n" +
            "    }\n" +
            "}\n";
        var (manager, index, uri, _) = OpenInWorkspace("method.old8", code);

        var result = await RequestParameterRenameAsync(
            manager, index, uri, FindPosition(code, "name:"), "who");

        Assert.Null(result);
    }
}
