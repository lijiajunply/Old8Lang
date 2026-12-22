using Old8Lang.LanguageServer.Services;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// WorkspaceIndex 跨文件索引测试
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class WorkspaceIndexTests : IDisposable
{
    private readonly string _root;

    public WorkspaceIndexTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "old8lang-workspace-index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理失败
        }
    }

    private string WriteFile(string relativePath, string content)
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

    [Fact]
    public void GetFiles_ScansDiskAndSkipsExcludedDirectories()
    {
        WriteFile("a.old8", "func alpha() -> int {\n    return 1\n}\n");
        WriteFile("bin/skip.old8", "func skipped() -> int {\n    return 2\n}\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var files = index.GetFiles();

        Assert.Single(files);
        Assert.Contains(files, file => file.FilePath != null && file.FilePath.EndsWith("a.old8"));
        Assert.Contains(files, file => file.Symbols.ContainsKey("alpha"));
    }

    [Fact]
    public void GetFiles_OpenDocumentOverridesDiskContent()
    {
        var path = WriteFile("a.old8", "func onDisk() -> int {\n    return 1\n}\n");
        var uri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(path).ToString();

        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, "func inEditor() -> int {\n    return 2\n}\n");

        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var file = Assert.Single(index.GetFiles());
        Assert.True(file.IsOpen);
        Assert.Contains("inEditor", file.Symbols.Keys);
        Assert.DoesNotContain("onDisk", file.Symbols.Keys);
    }

    [Fact]
    public void TryResolveSymbol_FindsSymbolInAnotherFile()
    {
        var definitionPath = WriteFile("defs.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");
        var definitionUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(definitionPath).ToString();

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        Assert.True(index.TryResolveSymbol("sharedAdd", null, out var symbol, out var file));
        Assert.NotNull(symbol);
        Assert.NotNull(file);
        Assert.Equal(definitionUri, symbol.Location.Uri);
        Assert.Equal(0, symbol.Location.Line);
        Assert.True(file.TryGetSymbol("sharedAdd", out var cachedSymbol));
        Assert.Same(symbol, cachedSymbol);
        Assert.False(file.TryGetSymbol("missing", out var missingSymbol));
        Assert.Null(missingSymbol);
        Assert.False(index.TryResolveSymbol("missing", null, out var missing, out var missingFile));
        Assert.Null(missing);
        Assert.Null(missingFile);
    }

    [Fact]
    public void FindReferences_CollectsAcrossFiles()
    {
        var definitionPath = WriteFile("defs.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");
        var definitionUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(definitionPath).ToString();
        WriteFile("usage.old8", "result <- sharedAdd(1, 2)\nPrintLine(result)\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var references = index.FindReferences("sharedAdd", definitionUri);

        Assert.Equal(2, references.Count);
        Assert.Contains(references, location => location.Uri == definitionUri);
        Assert.Contains(references, location => location.Uri != definitionUri);
    }

    [Fact]
    public void FindReferences_SkipsParameterDeclarations()
    {
        WriteFile("defs.old8",
            "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        // 签名中的参数声明不应计入引用，但函数体里对 a 的使用应计入
        var references = index.FindReferences("a");

        var location = Assert.Single(references);
        Assert.Equal(1, location.Line);
    }

    [Fact]
    public void FindReferences_SkipsFilesDeclaringTheirOwnSymbol()
    {
        var definitionPath = WriteFile("defs.old8", "func helper() -> int {\n    return 1\n}\n");
        var definitionUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(definitionPath).ToString();

        // 另一个独立脚本也定义了 helper，应整体跳过，避免跨程序误报
        WriteFile("other.old8", "func helper() -> int {\n    return 2\n}\n\nhelper()\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var references = index.FindReferences("helper", definitionUri);

        Assert.Single(references);
        Assert.Equal(definitionUri, references[0].Uri);
    }

    [Fact]
    public void FindRenameLocations_GroupsByFile()
    {
        var definitionPath = WriteFile("defs.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");
        var definitionUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(definitionPath).ToString();
        WriteFile("usage.old8", "sharedAdd(1, 2)\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var locations = index.FindRenameLocations("sharedAdd", definitionUri);

        Assert.Equal(2, locations.Count);
        Assert.Single(locations[definitionUri]);
    }

    [Fact]
    public void NoRoots_FallsBackToOpenDocumentsOnly()
    {
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument("file:///only-open.old8", "func onlyOpen() -> int {\n    return 1\n}\n");

        var index = new WorkspaceIndex(documentManager);

        var file = Assert.Single(index.GetFiles());
        Assert.True(file.IsOpen);
        Assert.Contains("onlyOpen", file.Symbols.Keys);
    }

    [Fact]
    public void BudgetTruncation_ReportsStatusAndContinueIndexesRest()
    {
        for (var i = 1; i <= 5; i++)
        {
            WriteFile($"f{i}.old8", $"func f{i}() -> int {{\n    return {i}\n}}\n");
        }

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetFileBudget(2);
        index.SetRoots([_root]);

        var status = index.GetStatus();
        Assert.True(status.IsTruncated);
        Assert.False(status.IsComplete);
        Assert.Equal(2, status.FileBudget);
        Assert.Equal(2, status.IndexedFileCount);

        var continued = index.ContinueIndexing(10);
        Assert.False(continued.IsTruncated);
        Assert.True(continued.IsComplete);
        Assert.Equal(12, continued.FileBudget);
        Assert.Equal(5, continued.IndexedFileCount);

        var rebuilt = index.RebuildIndex();
        Assert.True(rebuilt.IsComplete);
        Assert.Equal(5, rebuilt.IndexedFileCount);
    }

    [Fact]
    public void Watcher_DetectsCreatedAndDeletedFiles()
    {
        var first = WriteFile("first.old8", "func first() -> int {\n    return 1\n}\n");
        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        Assert.Single(index.GetFiles());
        var second = WriteFile("second.old8", "func second() -> int {\n    return 2\n}\n");

        var sawSecond = false;
        for (var i = 0; i < 80 && !sawSecond; i++)
        {
            Thread.Sleep(50);
            sawSecond = index.GetFiles().Any(file =>
                string.Equals(file.FilePath, Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase));
        }

        Assert.True(sawSecond, "创建文件后索引应通过监听刷新");

        File.Delete(second);
        var sawDeleted = false;
        for (var i = 0; i < 80 && !sawDeleted; i++)
        {
            Thread.Sleep(50);
            sawDeleted = !index.GetFiles().Any(file =>
                string.Equals(file.FilePath, Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase));
        }

        Assert.True(sawDeleted, "删除文件后索引应通过监听刷新");
        Assert.NotNull(first);
        index.Dispose();
    }

    [Fact]
    public void OpenDocumentSnapshot_CarriesDocumentVersionAndOverridesUnsavedContent()
    {
        var uri = "file:///unsaved-snapshot.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, "func oldName() -> int {\n    return 1\n}\n", documentVersion: 4);

        var index = new WorkspaceIndex(documentManager);
        var first = Assert.Single(index.GetFiles());
        Assert.True(first.IsOpen);
        Assert.Equal(4, first.DocumentVersion);
        Assert.True(first.Version > 0);
        Assert.Contains("oldName", first.Symbols.Keys);

        documentManager.UpdateDocument(uri, "func newName() -> int {\n    return 2\n}\n", documentVersion: 5);
        var updated = Assert.Single(index.GetFiles());
        Assert.Equal(5, updated.DocumentVersion);
        Assert.True(updated.Version > first.Version);
        Assert.Contains("newName", updated.Symbols.Keys);
        Assert.DoesNotContain("oldName", updated.Symbols.Keys);
    }

    [Fact]
    public void TryResolveSymbol_IsScopedToPreferredProject()
    {
        WriteFile("项目 A/o8package.json", "{\"projectName\":\"a\"}");
        var aMain = WriteFile("项目 A/main.old8", "main <- 1\n");
        var aLib = WriteFile("项目 A/lib.old8", "func same() -> int {\n    return 1\n}\n");
        WriteFile("项目 B/o8package.json", "{\"projectName\":\"b\"}");
        var bMain = WriteFile("项目 B/main.old8", "main <- 2\n");
        var bLib = WriteFile("项目 B/lib.old8", "func same() -> int {\n    return 2\n}\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        index.SetRoots([_root]);

        var aMainUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(aMain).ToString();
        var bMainUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(bMain).ToString();

        Assert.True(index.TryResolveSymbol("same", aMainUri, out var aSymbol, out var aFile));
        Assert.Equal(
            OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(aLib).ToString(),
            aSymbol.Location.Uri);
        Assert.Equal(aLib, aFile.FilePath);

        Assert.True(index.TryResolveSymbol("same", bMainUri, out var bSymbol, out var bFile));
        Assert.Equal(bLib, bFile.FilePath);
        Assert.NotEqual(aLib, bFile.FilePath);
        Assert.Equal(OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(bLib).ToString(),
            bSymbol.Location.Uri);
    }
}
