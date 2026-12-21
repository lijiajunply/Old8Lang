using System.Text.Json;
using AvaloniaEdit.Document;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 桌面端 1B 安全门禁验收：LSP 版本保留、严格编辑校验、补全附加编辑单次撤销、
/// 工作区编辑提交前验证、多文件预览与部分写入失败回滚。
/// </summary>
public class IdeWorkspaceEditSafetyTests
{
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-workspace-edit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static LspTextEdit Replace(int line, int startChar, int endChar, string newText)
        => new(new LspRange(new LspPosition(line, startChar), new LspPosition(line, endChar)), newText);

    private static LspWorkspaceEdit VersionedEdit(params LspTextDocumentEdit[] edits)
        => new(new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal), edits);

    private static LspTextDocumentEdit DocumentEdit(string uri, int? version, params LspTextEdit[] edits)
        => new(uri, version, edits);

    private sealed class FakeTarget(string uri, string filePath, string text, bool isOpen, int? version)
    {
        public string Uri { get; } = uri;
        public string FilePath { get; } = filePath;
        public string Text { get; set; } = text;
        public bool IsOpen { get; set; } = isOpen;
        public bool Exists { get; set; } = true;
        public bool IsReadOnly { get; set; }
        public bool IsDirty { get; set; }
        public int? DocumentVersion { get; set; } = version;
        public bool HasExternalConflict { get; set; }
    }

    private sealed class FakeBackend : IWorkspaceEditBackend
    {
        private readonly Dictionary<string, FakeTarget> _byUri = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _captureCounts = new(StringComparer.Ordinal);

        public List<string> Calls { get; } = [];
        public List<string> RefreshedUris { get; } = [];
        public HashSet<string> FailWriteUris { get; } = new(StringComparer.Ordinal);
        public HashSet<string> FailRestoreUris { get; } = new(StringComparer.Ordinal);
        public Action<string, int>? AfterCapture { get; set; }

        public FakeTarget Add(string uri, string filePath, string text, bool isOpen = true, int? version = null)
        {
            var target = new FakeTarget(uri, filePath, text, isOpen, version);
            _byUri[uri] = target;
            return target;
        }

        private FakeTarget FindByPath(string filePath)
            => _byUri.Values.Single(target => target.FilePath == filePath);

        public Task<WorkspaceEditTargetSnapshot> CaptureAsync(string uri, CancellationToken cancellationToken)
        {
            Calls.Add("capture:" + uri);
            var target = _byUri[uri];
            var count = _captureCounts.GetValueOrDefault(uri) + 1;
            _captureCounts[uri] = count;
            var snapshot = new WorkspaceEditTargetSnapshot(
                uri,
                target.FilePath,
                target.IsOpen,
                target.Exists,
                target.IsReadOnly,
                target.IsDirty,
                target.Text,
                target.DocumentVersion,
                target.HasExternalConflict);
            AfterCapture?.Invoke(uri, count);
            return Task.FromResult(snapshot);
        }

        public Task ApplyOpenDocumentAsync(string uri, string updatedText, CancellationToken cancellationToken)
        {
            Calls.Add("apply-open:" + uri);
            if (FailWriteUris.Contains(uri))
            {
                throw new IOException("模拟打开文档写入失败");
            }

            var target = _byUri[uri];
            target.Text = updatedText;
            target.IsDirty = true;
            target.DocumentVersion = (target.DocumentVersion ?? 0) + 1;
            return Task.CompletedTask;
        }

        public Task WriteDiskAsync(string filePath, string updatedText, CancellationToken cancellationToken)
        {
            Calls.Add("write-disk:" + filePath);
            var target = FindByPath(filePath);
            if (FailWriteUris.Contains(target.Uri))
            {
                throw new IOException("模拟磁盘写入失败");
            }

            target.Text = updatedText;
            return Task.CompletedTask;
        }

        public Task RestoreOpenDocumentAsync(
            string uri,
            string originalText,
            bool originalIsDirty,
            CancellationToken cancellationToken)
        {
            Calls.Add("restore-open:" + uri);
            if (FailRestoreUris.Contains(uri))
            {
                throw new IOException("模拟恢复失败");
            }

            var target = _byUri[uri];
            target.Text = originalText;
            target.IsDirty = originalIsDirty;
            return Task.CompletedTask;
        }

        public Task RestoreDiskAsync(string filePath, string originalText, CancellationToken cancellationToken)
        {
            Calls.Add("restore-disk:" + filePath);
            var target = FindByPath(filePath);
            if (FailRestoreUris.Contains(target.Uri))
            {
                throw new IOException("模拟恢复失败");
            }

            target.Text = originalText;
            return Task.CompletedTask;
        }

        public Task RefreshAsync(string uri, CancellationToken cancellationToken)
        {
            Calls.Add("refresh:" + uri);
            RefreshedUris.Add(uri);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void LspModels_ParseWorkspaceEditPreservesDocumentVersionsAndAdditionalTextEdits()
    {
        using var json = JsonDocument.Parse("""
        {
          "changes": {
            "file:///tmp/legacy.old8": [
              { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 1 } }, "newText": "x" }
            ]
          },
          "documentChanges": [
            {
              "textDocument": { "uri": "file:///tmp/a.old8", "version": 7 },
              "edits": [
                { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 1 } }, "newText": "a" }
              ]
            },
            {
              "textDocument": { "uri": "file:///tmp/b.old8", "version": null },
              "edits": [
                { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } }, "newText": "b" }
              ]
            }
          ]
        }
        """);

        var parsed = LspClient.ParseWorkspaceEdit(json.RootElement);
        Assert.NotNull(parsed);
        Assert.True(parsed!.Changes.ContainsKey("file:///tmp/legacy.old8"));
        Assert.Equal(2, parsed.AffectedFileCount);
        var effective = parsed.EffectiveDocumentChanges;
        Assert.Equal(2, effective.Count);
        Assert.Equal("file:///tmp/a.old8", effective[0].Uri);
        Assert.Equal(7, effective[0].Version);
        Assert.Equal("a", Assert.Single(effective[0].Edits).NewText);
        Assert.Equal("file:///tmp/b.old8", effective[1].Uri);
        Assert.Null(effective[1].Version);

        using var legacy = JsonDocument.Parse("""
        {
          "changes": {
            "file:///tmp/a.old8": [
              { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 1 } }, "newText": "x" }
            ]
          }
        }
        """);
        var legacyParsed = LspClient.ParseWorkspaceEdit(legacy.RootElement);
        Assert.NotNull(legacyParsed);
        var legacyChange = Assert.Single(legacyParsed!.EffectiveDocumentChanges);
        Assert.Null(legacyChange.Version);
        Assert.Equal("file:///tmp/a.old8", legacyChange.Uri);

        using var resourceOperation = JsonDocument.Parse("""
        { "documentChanges": [ { "kind": "create", "uri": "file:///tmp/new.old8" } ] }
        """);
        Assert.Null(LspClient.ParseWorkspaceEdit(resourceOperation.RootElement));

        using var malformed = JsonDocument.Parse("""
        { "documentChanges": [ { "textDocument": { "uri": "file:///tmp/a.old8", "version": "bad" }, "edits": [] } ] }
        """);
        Assert.Null(LspClient.ParseWorkspaceEdit(malformed.RootElement));

        var completion = JsonSerializer.Deserialize<LspCompletionItem>("""
        {
          "label": "helper",
          "textEdit": {
            "range": { "start": { "line": 0, "character": 9 }, "end": { "line": 0, "character": 15 } },
            "newText": "helper($0)"
          },
          "additionalTextEdits": [
            {
              "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } },
              "newText": "import Math\n"
            }
          ]
        }
        """);
        Assert.NotNull(completion);
        Assert.NotNull(completion!.TextEdit);
        var additional = Assert.Single(completion.AdditionalTextEdits!);
        Assert.Equal("import Math\n", additional.NewText);
        Assert.Equal(new LspPosition(0, 0), additional.Range.Start);
    }

    [Fact]
    public void TextEditApplier_RejectsInvalidOverlappingAndSurrogateSplitEdits()
    {
        var text = "a <- \"你好🚀\"\r\nb <- 1\r\n";
        Assert.True(TextEditApplier.TryApplyEdits(
            text,
            [Replace(0, 8, 10, "星"), Replace(1, 5, 6, "42")],
            out var updated,
            out var error));
        Assert.Null(error);
        Assert.Equal("a <- \"你好星\"\r\nb <- 42\r\n", updated);

        Assert.False(TextEditApplier.TryApplyEdits(
            "a\n",
            [new LspTextEdit(new LspRange(new LspPosition(2, 0), new LspPosition(2, 0)), "x")],
            out var outOfLine,
            out var lineError));
        Assert.Contains("越界", lineError);
        Assert.Equal("a\n", outOfLine);

        Assert.False(TextEditApplier.TryApplyEdits(
            "a\n",
            [new LspTextEdit(new LspRange(new LspPosition(0, 2), new LspPosition(0, 2)), "x")],
            out _,
            out var columnError));
        Assert.Contains("越界", columnError);

        Assert.False(TextEditApplier.TryApplyEdits(
            "abcdef",
            [Replace(0, 2, 1, "x")],
            out _,
            out var reverseError));
        Assert.Contains("起点晚于终点", reverseError);

        Assert.False(TextEditApplier.TryApplyEdits(
            "abcdef",
            [Replace(0, 0, 3, "x"), Replace(0, 2, 4, "y")],
            out _,
            out var overlapError));
        Assert.Contains("重叠", overlapError);

        Assert.False(TextEditApplier.TryApplyEdits(
            "abcdef",
            [Replace(0, 2, 2, "x"), Replace(0, 2, 2, "y")],
            out _,
            out var duplicateInsertError));
        Assert.Contains("重叠", duplicateInsertError);

        const string emojiLine = "x <- \"🚀\"\n";
        Assert.False(TextEditApplier.TryApplyEdits(
            emojiLine,
            [Replace(0, 6, 7, "X")],
            out var surrogateOut,
            out var surrogateError));
        Assert.Contains("代理对", surrogateError);
        Assert.Equal(emojiLine, surrogateOut);
    }

    [Fact]
    public void TextEditApplier_CombinesMainAndAdditionalEditsWithSingleUndo()
    {
        const string original = "value <- helper(1)\n";
        var additional = new LspTextEdit(
            new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)),
            "import Math\n");

        Assert.True(TextEditApplier.TryApplyCompletionEdits(
            original,
            9,
            15,
            "compute",
            -1,
            [additional],
            out var updated,
            out var caret,
            out var error));
        Assert.Null(error);
        Assert.Equal("import Math\nvalue <- compute(1)\n", updated);
        Assert.Equal("import Math\nvalue <- compute".Length, caret);

        Assert.False(TextEditApplier.TryApplyCompletionEdits(
            original,
            9,
            15,
            "compute",
            -1,
            [Replace(0, 10, 12, "X")],
            out var invalidUpdated,
            out _,
            out var overlapError));
        Assert.Equal(original, invalidUpdated);
        Assert.Contains("重叠", overlapError);

        const string crlf = "a\r\nb";
        Assert.False(TextEditApplier.TryApplyCompletionEdits(
            crlf,
            2,
            2,
            "X",
            -1,
            null,
            out var crlfUpdated,
            out _,
            out var crlfError));
        Assert.Equal(crlf, crlfUpdated);
        Assert.Contains("CRLF", crlfError);

        var document = new TextDocument(original);
        document.UndoStack.StartUndoGroup();
        try
        {
            document.Replace(0, document.TextLength, updated);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        Assert.Equal(updated, document.Text);
        Assert.True(document.UndoStack.CanUndo);
        document.UndoStack.Undo();
        Assert.Equal(original, document.Text);
        Assert.False(document.UndoStack.CanUndo);
    }

    [Fact]
    public async Task WorkspaceEditCoordinator_SingleOpenDocumentAppliesVersionedEditsAtomically()
    {
        const string uri = "file:///fake/a.old8";
        var backend = new FakeBackend();
        var target = backend.Add(uri, "/fake/a.old8", "x <- 1\ny <- 2\n", isOpen: true, version: 5);
        var coordinator = new WorkspaceEditCoordinator(backend);
        var edit = VersionedEdit(DocumentEdit(
            uri,
            5,
            Replace(0, 5, 6, "10"),
            Replace(1, 5, 6, "20")));

        var result = await coordinator.ApplyAsync(edit);

        Assert.True(result.Success);
        Assert.False(result.Conflict);
        Assert.Equal("x <- 10\ny <- 20\n", target.Text);
        Assert.True(target.IsDirty);
        Assert.Equal(6, target.DocumentVersion);
        Assert.Equal(2, backend.Calls.Count(call => call == "capture:" + uri));
        Assert.Equal(1, backend.Calls.Count(call => call == "apply-open:" + uri));
        Assert.DoesNotContain(backend.Calls, call => call.StartsWith("write-disk:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WorkspaceEditCoordinator_InvalidVersionExternalConflictAndReadOnlyTargetsAbortWithoutWrites()
    {
        const string uri = "file:///fake/a.old8";

        var overlapBackend = new FakeBackend();
        var overlapTarget = overlapBackend.Add(uri, "/fake/a.old8", "abcdef\n", isOpen: true, version: 3);
        var overlapCoordinator = new WorkspaceEditCoordinator(overlapBackend);
        var overlapResult = await overlapCoordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            3,
            Replace(0, 0, 3, "x"),
            Replace(0, 2, 4, "y"))));
        Assert.False(overlapResult.Success);
        Assert.False(overlapResult.Conflict);
        Assert.Contains("重叠", overlapResult.Message);
        Assert.Equal("abcdef\n", overlapTarget.Text);
        Assert.DoesNotContain(overlapBackend.Calls, IsWriteCall);

        var versionBackend = new FakeBackend();
        var versionTarget = versionBackend.Add(uri, "/fake/a.old8", "x <- 1\n", isOpen: true, version: 5);
        var versionCoordinator = new WorkspaceEditCoordinator(versionBackend);
        var versionResult = await versionCoordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            4,
            Replace(0, 5, 6, "2"))));
        Assert.False(versionResult.Success);
        Assert.True(versionResult.Conflict);
        Assert.Contains("版本冲突", versionResult.Message);
        Assert.Contains(uri, versionBackend.RefreshedUris);
        Assert.Equal("x <- 1\n", versionTarget.Text);
        Assert.DoesNotContain(versionBackend.Calls, IsWriteCall);

        var closedVersionBackend = new FakeBackend();
        var closedVersionTarget = closedVersionBackend.Add(uri, "/fake/a.old8", "x <- 1\n", isOpen: false, version: null);
        var closedVersionCoordinator = new WorkspaceEditCoordinator(closedVersionBackend);
        var closedVersionResult = await closedVersionCoordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            1,
            Replace(0, 5, 6, "2"))));
        Assert.False(closedVersionResult.Success);
        Assert.True(closedVersionResult.Conflict);
        Assert.Contains("无法验证", closedVersionResult.Message);
        Assert.Contains(uri, closedVersionBackend.RefreshedUris);
        Assert.Equal("x <- 1\n", closedVersionTarget.Text);
        Assert.DoesNotContain(closedVersionBackend.Calls, IsWriteCall);

        var conflictBackend = new FakeBackend();
        var conflictTarget = conflictBackend.Add(uri, "/fake/a.old8", "x <- 1\n", isOpen: true, version: 2);
        conflictTarget.HasExternalConflict = true;
        var conflictCoordinator = new WorkspaceEditCoordinator(conflictBackend);
        var conflictResult = await conflictCoordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            2,
            Replace(0, 5, 6, "2"))));
        Assert.False(conflictResult.Success);
        Assert.True(conflictResult.Conflict);
        Assert.Contains("外部修改冲突", conflictResult.Message);
        Assert.Contains(uri, conflictBackend.RefreshedUris);
        Assert.Equal("x <- 1\n", conflictTarget.Text);
        Assert.DoesNotContain(conflictBackend.Calls, IsWriteCall);

        var readOnlyBackend = new FakeBackend();
        var readOnlyTarget = readOnlyBackend.Add(uri, "/fake/a.old8", "x <- 1\n", isOpen: true, version: 2);
        readOnlyTarget.IsReadOnly = true;
        var readOnlyCoordinator = new WorkspaceEditCoordinator(readOnlyBackend);
        var readOnlyResult = await readOnlyCoordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            2,
            Replace(0, 5, 6, "2"))));
        Assert.False(readOnlyResult.Success);
        Assert.Contains("只读", readOnlyResult.Message);
        Assert.Equal("x <- 1\n", readOnlyTarget.Text);
        Assert.DoesNotContain(readOnlyBackend.Calls, IsWriteCall);
    }

    [Fact]
    public async Task WorkspaceEditCoordinator_DetectsExternalChangeBetweenValidationAndCommit()
    {
        const string uri = "file:///fake/a.old8";
        var backend = new FakeBackend();
        var target = backend.Add(uri, "/fake/a.old8", "x <- 1\n", isOpen: true, version: 2);
        backend.AfterCapture = (capturedUri, count) =>
        {
            if (capturedUri == uri && count == 1)
            {
                target.Text = "x <- 99\n";
                target.DocumentVersion = 3;
            }
        };

        var coordinator = new WorkspaceEditCoordinator(backend);
        var result = await coordinator.ApplyAsync(VersionedEdit(DocumentEdit(
            uri,
            2,
            Replace(0, 5, 6, "2"))));

        Assert.False(result.Success);
        Assert.True(result.Conflict);
        Assert.Contains("提交前", result.Message);
        Assert.Contains(uri, backend.RefreshedUris);
        Assert.Equal("x <- 99\n", target.Text);
        Assert.DoesNotContain(backend.Calls, IsWriteCall);
    }

    [Fact]
    public async Task WorkspaceEditCoordinator_MultiFilePreviewCancelApproveAndConflictRefresh()
    {
        const string uriA = "file:///fake/a.old8";
        const string uriB = "file:///fake/b.old8";

        var cancelBackend = new FakeBackend();
        var cancelA = cancelBackend.Add(uriA, "/fake/a.old8", "a <- 1\n", isOpen: true, version: 4);
        var cancelB = cancelBackend.Add(uriB, "/fake/b.old8", "b <- 2\n", isOpen: false, version: null);
        var cancelCoordinator = new WorkspaceEditCoordinator(cancelBackend);
        var previews = new List<WorkspaceEditPreviewItem>();
        cancelCoordinator.ConfirmPreviewAsync = items =>
        {
            previews.AddRange(items);
            Assert.DoesNotContain(cancelBackend.Calls, IsWriteCall);
            return Task.FromResult(false);
        };
        var edit = VersionedEdit(
            DocumentEdit(uriA, 4, Replace(0, 5, 6, "11")),
            DocumentEdit(uriB, null, Replace(0, 5, 6, "22")));

        var cancelled = await cancelCoordinator.ApplyAsync(edit);
        Assert.False(cancelled.Success);
        Assert.True(cancelled.Cancelled);
        Assert.Contains("已取消", cancelled.Message);
        Assert.Equal(2, previews.Count);
        Assert.Contains(previews, item =>
            item.FilePath == "/fake/a.old8" &&
            item.EditCount == 1 &&
            item.Summary.Contains("→", StringComparison.Ordinal));
        Assert.Equal("a <- 1\n", cancelA.Text);
        Assert.False(cancelA.IsDirty);
        Assert.Equal(4, cancelA.DocumentVersion);
        Assert.Equal("b <- 2\n", cancelB.Text);
        Assert.DoesNotContain(cancelBackend.Calls, IsWriteCall);
        Assert.Equal(1, cancelBackend.Calls.Count(call => call == "capture:" + uriA));
        Assert.Equal(1, cancelBackend.Calls.Count(call => call == "capture:" + uriB));

        cancelBackend.Calls.Clear();
        previews.Clear();
        cancelCoordinator.ConfirmPreviewAsync = items =>
        {
            previews.AddRange(items);
            Assert.DoesNotContain(cancelBackend.Calls, IsWriteCall);
            return Task.FromResult(true);
        };

        var approved = await cancelCoordinator.ApplyAsync(edit);
        Assert.True(approved.Success);
        Assert.Equal(2, previews.Count);
        Assert.Equal("a <- 11\n", cancelA.Text);
        Assert.True(cancelA.IsDirty);
        Assert.Equal(5, cancelA.DocumentVersion);
        Assert.Equal("b <- 22\n", cancelB.Text);
        Assert.Equal(1, cancelBackend.Calls.Count(call => call == "apply-open:" + uriA));
        Assert.Equal(1, cancelBackend.Calls.Count(call => call == "write-disk:/fake/b.old8"));
        Assert.Equal(2, cancelBackend.Calls.Count(call => call == "capture:" + uriA));
        Assert.Equal(2, cancelBackend.Calls.Count(call => call == "capture:" + uriB));

        var conflictBackend = new FakeBackend();
        var conflictA = conflictBackend.Add(uriA, "/fake/a.old8", "a <- 1\n", isOpen: true, version: 4);
        var conflictB = conflictBackend.Add(uriB, "/fake/b.old8", "b <- 2\n", isOpen: false, version: null);
        conflictB.HasExternalConflict = true;
        var conflictCoordinator = new WorkspaceEditCoordinator(conflictBackend);
        var previewCalled = false;
        conflictCoordinator.ConfirmPreviewAsync = _ =>
        {
            previewCalled = true;
            return Task.FromResult(true);
        };

        var conflict = await conflictCoordinator.ApplyAsync(edit);
        Assert.False(conflict.Success);
        Assert.True(conflict.Conflict);
        Assert.False(previewCalled);
        Assert.Contains(uriB, conflictBackend.RefreshedUris);
        Assert.Equal("a <- 1\n", conflictA.Text);
        Assert.Equal("b <- 2\n", conflictB.Text);
        Assert.DoesNotContain(conflictBackend.Calls, IsWriteCall);
    }

    [Fact]
    public async Task WorkspaceEditCoordinator_MultiFilePartialWriteFailureRollsBackAndReports()
    {
        const string uriA = "file:///fake/a.old8";
        const string uriB = "file:///fake/b.old8";
        const string uriC = "file:///fake/c.old8";
        var backend = new FakeBackend();
        var targetA = backend.Add(uriA, "/fake/a.old8", "a <- 1\n", isOpen: true, version: 2);
        var targetB = backend.Add(uriB, "/fake/b.old8", "b <- 2\n", isOpen: false, version: null);
        var targetC = backend.Add(uriC, "/fake/c.old8", "c <- 3\n", isOpen: false, version: null);
        backend.FailWriteUris.Add(uriB);
        var coordinator = new WorkspaceEditCoordinator(backend);
        var edit = VersionedEdit(
            DocumentEdit(uriA, 2, Replace(0, 5, 6, "11")),
            DocumentEdit(uriB, null, Replace(0, 5, 6, "22")),
            DocumentEdit(uriC, null, Replace(0, 5, 6, "33")));

        var result = await coordinator.ApplyAsync(edit);

        Assert.False(result.Success);
        Assert.False(result.Conflict);
        Assert.Equal("a <- 1\n", targetA.Text);
        Assert.False(targetA.IsDirty);
        Assert.Equal("b <- 2\n", targetB.Text);
        Assert.Equal("c <- 3\n", targetC.Text);
        Assert.Equal(["/fake/a.old8"], result.WrittenFiles);
        Assert.Equal(["/fake/a.old8", "/fake/b.old8", "/fake/c.old8"], result.AffectedFiles);
        var failure = Assert.Single(result.FailedFiles);
        Assert.Equal("/fake/b.old8", failure.FilePath);
        Assert.Contains("模拟磁盘写入失败", failure.Reason);
        Assert.Equal(["/fake/a.old8"], result.RestoredFiles);
        Assert.Empty(result.UnrestoredFiles);
        Assert.Contains("b.old8", result.Message);
        Assert.Contains("受影响文件", result.Message);
        Assert.Contains("已恢复", result.Message);
        Assert.Contains("模拟磁盘写入失败", result.Message);
        Assert.Contains("restore-open:" + uriA, backend.Calls);
        Assert.DoesNotContain("write-disk:/fake/c.old8", backend.Calls);

        const string uriD = "file:///fake/d.old8";
        const string uriE = "file:///fake/e.old8";
        var unrestoredBackend = new FakeBackend();
        var targetD = unrestoredBackend.Add(uriD, "/fake/d.old8", "d <- 4\n", isOpen: true, version: 6);
        var targetE = unrestoredBackend.Add(uriE, "/fake/e.old8", "e <- 5\n", isOpen: false, version: null);
        unrestoredBackend.FailWriteUris.Add(uriE);
        unrestoredBackend.FailRestoreUris.Add(uriD);
        var unrestoredCoordinator = new WorkspaceEditCoordinator(unrestoredBackend);
        var unrestoredEdit = VersionedEdit(
            DocumentEdit(uriD, 6, Replace(0, 5, 6, "44")),
            DocumentEdit(uriE, null, Replace(0, 5, 6, "55")));

        var unrestoredResult = await unrestoredCoordinator.ApplyAsync(unrestoredEdit);

        Assert.False(unrestoredResult.Success);
        Assert.Empty(unrestoredResult.RestoredFiles);
        var unrestored = Assert.Single(unrestoredResult.UnrestoredFiles);
        Assert.Equal("/fake/d.old8", unrestored.FilePath);
        Assert.Contains("模拟恢复失败", unrestored.Reason);
        Assert.Equal("d <- 44\n", targetD.Text);
        Assert.Equal("e <- 5\n", targetE.Text);
        Assert.Contains("需要手动恢复/检查", unrestoredResult.Message);
        Assert.Contains("d.old8", unrestoredResult.Message);
        Assert.Contains("模拟恢复失败", unrestoredResult.Message);
    }

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public void Complete() => _queue.CompleteAdding();

        public void Pump()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }

    private static void RunOnSingleThreadContext(Func<Task> body)
    {
        var context = new SingleThreadSynchronizationContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var task = body();
            task.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
            context.Pump();
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void MainViewModel_WorkspaceEdit_UpdatesOpenTabAndRejectsStaleOrExternallyModifiedTargets()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            try
            {
                var settingsStore = new IdeSettingsStore(Path.Combine(dir, "settings.json"));
                var file = Path.Combine(dir, "open.txt");
                File.WriteAllText(file, "alpha\nbeta\n");
                await using var vm = new MainViewModel(settingsStore);
                var tab = new DocumentTabViewModel(file, "alpha\nbeta\n");
                vm.OpenTabs.Add(tab);
                vm.ActiveTab = tab;
                var uri = LspClient.ToDocumentUri(file);
                Assert.Equal(1, tab.DocumentVersion);

                Assert.True(await vm.ApplyWorkspaceEditSafelyAsync(VersionedEdit(
                    DocumentEdit(uri, 1, Replace(1, 0, 4, "BETA")))));
                Assert.Equal("alpha\nBETA\n", tab.Document.Text);
                Assert.True(tab.IsDirty);
                Assert.Equal(2, tab.DocumentVersion);
                Assert.True(vm.LastWorkspaceEditResult!.Success);
                Assert.Contains("1 个文件", vm.StatusBarMessage);

                var staleResult = await vm.ApplyWorkspaceEditSafelyAsync(VersionedEdit(
                    DocumentEdit(uri, 1, Replace(0, 0, 5, "ALPHA"))));
                Assert.False(staleResult);
                Assert.True(vm.LastWorkspaceEditResult!.Conflict);
                Assert.Contains("版本冲突", vm.StatusBarMessage);
                Assert.Equal("alpha\nBETA\n", tab.Document.Text);

                var invalidResult = await vm.ApplyWorkspaceEditSafelyAsync(VersionedEdit(
                    DocumentEdit(uri, 2, Replace(5, 0, 1, "x"))));
                Assert.False(invalidResult);
                Assert.Contains("编辑校验失败", vm.StatusBarMessage);
                Assert.Equal("alpha\nBETA\n", tab.Document.Text);

                File.WriteAllText(file, "external\n");
                var externalResult = await vm.ApplyWorkspaceEditSafelyAsync(VersionedEdit(
                    DocumentEdit(uri, 2, Replace(0, 0, 5, "ALPHA"))));
                Assert.False(externalResult);
                Assert.True(vm.LastWorkspaceEditResult!.Conflict);
                Assert.True(tab.HasExternalConflict);
                Assert.Contains("外部修改", tab.LocalStatusMessage ?? "");
                Assert.Equal("alpha\nBETA\n", tab.Document.Text);
                Assert.Equal("external\n", File.ReadAllText(file));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void MainViewModel_WorkspaceEdit_PreviewsAndAppliesOpenAndDiskFilesTogether()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            try
            {
                var settingsStore = new IdeSettingsStore(Path.Combine(dir, "settings.json"));
                var openFile = Path.Combine(dir, "open.txt");
                var diskFile = Path.Combine(dir, "disk.txt");
                File.WriteAllText(openFile, "one\ntwo\n");
                File.WriteAllText(diskFile, "three\nfour\n");
                await using var vm = new MainViewModel(settingsStore);
                var tab = new DocumentTabViewModel(openFile, "one\ntwo\n");
                vm.OpenTabs.Add(tab);
                vm.ActiveTab = tab;
                var edit = VersionedEdit(
                    DocumentEdit(LspClient.ToDocumentUri(openFile), tab.DocumentVersion, Replace(0, 0, 3, "ONE")),
                    DocumentEdit(LspClient.ToDocumentUri(diskFile), null, Replace(0, 0, 5, "THREE")));
                var previews = new List<WorkspaceEditPreviewItem>();
                vm.ConfirmWorkspaceEditAsync = items =>
                {
                    previews.AddRange(items);
                    return Task.FromResult(false);
                };

                Assert.False(await vm.ApplyWorkspaceEditSafelyAsync(edit));
                Assert.True(vm.LastWorkspaceEditResult!.Cancelled);
                Assert.Contains("已取消", vm.StatusBarMessage);
                Assert.Equal(2, previews.Count);
                Assert.Equal("one\ntwo\n", tab.Document.Text);
                Assert.Equal("three\nfour\n", File.ReadAllText(diskFile));

                previews.Clear();
                vm.ConfirmWorkspaceEditAsync = items =>
                {
                    previews.AddRange(items);
                    return Task.FromResult(true);
                };

                Assert.True(await vm.ApplyWorkspaceEditSafelyAsync(edit));
                Assert.Equal("ONE\ntwo\n", tab.Document.Text);
                Assert.True(tab.IsDirty);
                Assert.Equal("THREE\nfour\n", File.ReadAllText(diskFile));
                Assert.Equal(2, previews.Count);
                Assert.Contains(previews, item =>
                    item.FilePath.EndsWith("open.txt", StringComparison.Ordinal) &&
                    item.EditCount == 1 &&
                    item.Summary.Contains("one", StringComparison.Ordinal) &&
                    item.Summary.Contains("ONE", StringComparison.Ordinal));
                Assert.Contains(previews, item =>
                    item.FilePath.EndsWith("disk.txt", StringComparison.Ordinal) &&
                    item.EditCount == 1);
                Assert.True(vm.LastWorkspaceEditResult!.Success);
                Assert.Contains("2 个文件", vm.StatusBarMessage);
                Assert.Equal(2, vm.LastWorkspaceEditResult.WrittenFiles.Count);
                Assert.Contains(openFile, vm.LastWorkspaceEditResult.WrittenFiles);
                Assert.Contains(diskFile, vm.LastWorkspaceEditResult.WrittenFiles);
                Assert.Equal("one\ntwo\n", File.ReadAllText(openFile));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void MainViewModel_WorkspaceEdit_RejectsReadOnlyDiskFileWithoutWriting()
    {
        RunOnSingleThreadContext(async () =>
        {
            var dir = CreateTempDir();
            var file = Path.Combine(dir, "readonly.txt");
            try
            {
                File.WriteAllText(file, "locked\n");
                File.SetAttributes(file, FileAttributes.ReadOnly);
                var settingsStore = new IdeSettingsStore(Path.Combine(dir, "settings.json"));
                await using var vm = new MainViewModel(settingsStore);
                var uri = LspClient.ToDocumentUri(file);

                var result = await vm.ApplyWorkspaceEditSafelyAsync(VersionedEdit(
                    DocumentEdit(uri, null, Replace(0, 0, 6, "CHANGED"))));

                Assert.False(result);
                Assert.Contains("只读", vm.StatusBarMessage);
                Assert.Equal("locked\n", File.ReadAllText(file));
            }
            finally
            {
                if (File.Exists(file))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    private static bool IsWriteCall(string call)
        => call.StartsWith("apply-open:", StringComparison.Ordinal) ||
           call.StartsWith("write-disk:", StringComparison.Ordinal) ||
           call.StartsWith("restore-open:", StringComparison.Ordinal) ||
           call.StartsWith("restore-disk:", StringComparison.Ordinal);
}
