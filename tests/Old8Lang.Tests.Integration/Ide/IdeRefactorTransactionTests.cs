using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Tests.Integration.Ide;

public sealed class IdeRefactorTransactionTests
{
    private sealed class FakeWorkspaceEditBackend : IWorkspaceEditBackend
    {
        public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> OpenUris { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<WorkspaceEditTargetSnapshot> CaptureAsync(string uri, CancellationToken cancellationToken)
        {
            var text = Files[uri];
            return Task.FromResult(new WorkspaceEditTargetSnapshot(
                uri, uri, OpenUris.Contains(uri), true, false, false, text, 1, false));
        }

        public Task ApplyOpenDocumentAsync(string uri, string updatedText, CancellationToken cancellationToken)
        {
            Files[uri] = updatedText;
            return Task.CompletedTask;
        }

        public Task WriteDiskAsync(string filePath, string updatedText, CancellationToken cancellationToken)
        {
            Files[filePath] = updatedText;
            return Task.CompletedTask;
        }

        public Task RestoreOpenDocumentAsync(string uri, string originalText, bool originalIsDirty, CancellationToken cancellationToken)
        {
            Files[uri] = originalText;
            return Task.CompletedTask;
        }

        public Task RestoreDiskAsync(string filePath, string originalText, CancellationToken cancellationToken)
        {
            Files[filePath] = originalText;
            return Task.CompletedTask;
        }

        public Task RefreshAsync(string uri, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task RefactorTransactionHistory_UndoesAcrossOpenAndDiskFilesAndAbortsOnExternalEdit()
    {
        var backend = new FakeWorkspaceEditBackend();
        backend.Files["file:///a.old8"] = "new_name()";
        backend.Files["file:///b.old8"] = "import \"./a\"\nnew_name()";
        backend.OpenUris.Add("file:///a.old8");

        var history = new RefactorTransactionHistory();
        history.Record("重命名 old_name -> new_name",
        [
            new RefactorFileTransactionEntry(
                "file:///a.old8", "file:///a.old8", true, false,
                "old_name()", "new_name()",
                RefactorTransactionHistory.ComputeHash("old_name()"),
                RefactorTransactionHistory.ComputeHash("new_name()")),
            new RefactorFileTransactionEntry(
                "file:///b.old8", "file:///b.old8", false, false,
                "import \"./a\"\nold_name()", "import \"./a\"\nnew_name()",
                RefactorTransactionHistory.ComputeHash("import \"./a\"\nold_name()"),
                RefactorTransactionHistory.ComputeHash("import \"./a\"\nnew_name()"))
        ]);

        // 模拟外部修改冲突：必须中止且不修改任何文件
        backend.Files["file:///b.old8"] = "import \"./a\"\nnew_name() // edited";
        var conflictResult = await history.UndoLatestAsync(backend);
        Assert.False(conflictResult.Success);
        Assert.True(conflictResult.HasConflict);
        Assert.Single(conflictResult.ConflictFiles);
        Assert.Equal("new_name()", backend.Files["file:///a.old8"]);
        Assert.Equal(1, history.Count);

        // 恢复期望内容后，原子撤销全部文件
        backend.Files["file:///b.old8"] = "import \"./a\"\nnew_name()";
        var undoResult = await history.UndoLatestAsync(backend);
        Assert.True(undoResult.Success);
        Assert.False(undoResult.HasConflict);
        Assert.Equal(2, undoResult.RestoredFiles.Count);
        Assert.Equal("old_name()", backend.Files["file:///a.old8"]);
        Assert.Equal("import \"./a\"\nold_name()", backend.Files["file:///b.old8"]);
        Assert.Equal(0, history.Count);
    }
}
