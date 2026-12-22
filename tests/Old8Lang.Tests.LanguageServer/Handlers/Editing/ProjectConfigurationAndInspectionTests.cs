using Newtonsoft.Json.Linq;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

public class ProjectConfigurationAndInspectionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-config-" + Guid.NewGuid().ToString("N"));

    public ProjectConfigurationAndInspectionTests()
    {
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

    private static string UriOf(string path) => DocumentUri.FromFileSystemPath(path).ToString();

    private static JToken Settings(string json) => JToken.Parse(json);

    [Fact]
    public async Task Configuration_IsolatedPerRoot_ReanalyzesGuiAcrossModesWithoutFalseRestriction()
    {
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        var fileA = Path.Combine(rootA, "main.old8");
        var fileB = Path.Combine(rootB, "main.old8");
        var badFile = Path.Combine(rootA, "bad.old8");
        const string guiSource = "import \"Gui\"\nPrintLine(1)\n";
        const string badSource = "result <- unknownVar\n";
        await File.WriteAllTextAsync(fileA, guiSource);
        await File.WriteAllTextAsync(fileB, guiSource);
        await File.WriteAllTextAsync(badFile, badSource);

        var documentManager = new DocumentManager();
        var store = new WorkspaceConfigurationStore();
        documentManager.AttachConfigurationStore(store);
        var uriA = UriOf(fileA);
        var uriB = UriOf(fileB);
        var uriBad = UriOf(badFile);
        documentManager.UpdateDocument(uriA, guiSource, documentVersion: 1);
        documentManager.UpdateDocument(uriB, guiSource, documentVersion: 1);
        documentManager.UpdateDocument(uriBad, badSource, documentVersion: 1);

        var settings = Settings($$"""
            {
              "old8lang": {
                "projects": [
                  { "rootUri": "{{UriOf(rootA)}}", "mode": "il" },
                  { "rootUri": "{{UriOf(rootB)}}", "mode": "interpreter" }
                ]
              }
            }
            """);
        var handler = new DidChangeConfigurationHandler(documentManager, store);
        await handler.Handle(new WorkspaceConfigurationNotification
        {
            Settings = settings,
            ConfigRevision = 7
        }, CancellationToken.None);

        Assert.Equal(7, store.Revision);
        Assert.Equal("il", store.GetExplicit(rootA)!.Mode);
        Assert.Equal("interpreter", store.GetExplicit(rootB)!.Mode);
        var resultA = documentManager.GetDocument(uriA)!;
        var resultB = documentManager.GetDocument(uriB)!;
        Assert.DoesNotContain(resultA.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.DoesNotContain(resultB.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.Contains(documentManager.GetDocument(uriBad)!.Diagnostics, d => d.Code == DiagnosticCodes.UndefinedSymbol);

        // 规则级别覆盖只作用于对应项目根。
        var withRule = Settings($$"""
            {
              "projects": [
                { "rootUri": "{{UriOf(rootA)}}", "mode": "interpreter", "rules": { "O8-SEM-001": "off" } },
                { "rootUri": "{{UriOf(rootB)}}", "mode": "vm" }
              ]
            }
            """);
        store.Apply(withRule);
        var reanalyzed = documentManager.ReanalyzeOpenDocuments();
        Assert.Equal(3, reanalyzed.Count);
        Assert.DoesNotContain(documentManager.GetDocument(uriA)!.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.DoesNotContain(documentManager.GetDocument(uriB)!.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.DoesNotContain(documentManager.GetDocument(uriBad)!.Diagnostics, d => d.Code == DiagnosticCodes.UndefinedSymbol);
        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(rootA)}}", "mode": "vm", "rules": { "O8-SEM-001": "warning" } } ] }
            """));
        var reanalyzedRule = documentManager.ReanalyzeOpenDocuments();
        Assert.Equal(3, reanalyzedRule.Count);
        var diagBadWarning = Assert.Single(documentManager.GetDocument(uriBad)!.Diagnostics, d => d.Code == DiagnosticCodes.UndefinedSymbol);
        Assert.Equal(Old8Lang.LanguageServer.Models.DiagnosticSeverity.Warning, diagBadWarning.Severity);

        // 未知模式回退通用检查并给警告。
        var unknown = Settings($$"""{ "projects": [ { "rootUri": "{{UriOf(rootA)}}", "mode": "jit" } ] }""");
        store.Apply(unknown);
        Assert.NotNull(store.LastWarning);
        Assert.Contains("jit", store.LastWarning);
        Assert.Null(store.GetExplicit(rootA)!.Mode);
        var unknownDoc = documentManager.ParseForInspection(uriA, guiSource);
        Assert.DoesNotContain(unknownDoc.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
    }

    [Fact]
    public void DynamicGuiTemplate_WithVmModeSelected_HasNoFalseModeDiagnostics()
    {
        var project = Path.Combine(_root, "gui-vm");
        Directory.CreateDirectory(project);
        var file = Path.Combine(project, "main.old8");
        const string source = """
                              import "Gui"

                              count <- Gui.State(0)

                              func NextCount(value) {
                                  return value + 1
                              }
                              """;
        File.WriteAllText(file, source);
        var documentManager = new DocumentManager();
        var store = new WorkspaceConfigurationStore();
        documentManager.AttachConfigurationStore(store);
        store.Apply(Settings($$"""
            { "projects": [ { "rootUri": "{{UriOf(project)}}", "mode": "vm", "configRevision": 1 } ] }
            """));

        var uri = UriOf(file);
        var document = documentManager.UpdateDocument(uri, source, documentVersion: 1);

        Assert.DoesNotContain(document.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);
        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("Gui", StringComparison.Ordinal));
        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("需要具体类型", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Configuration_ManifestRuntimeFallback_AndInlayCodeLensVisibility()
    {
        var project = Path.Combine(_root, "manifest-project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "o8package.json"),
            """{ "name": "demo", "old8lang": { "runtime": "vm" } }""");
        var file = Path.Combine(project, "main.old8");
        const string source = """
                              func add(a: int, b: int) -> int {
                                  return a + b
                              }

                              x <- 1
                              add(1, 2)
                              """;
        await File.WriteAllTextAsync(file, source);

        var documentManager = new DocumentManager();
        var store = new WorkspaceConfigurationStore();
        documentManager.AttachConfigurationStore(store);
        var uri = UriOf(file);
        documentManager.UpdateDocument(uri, "import \"Gui\"\n" + source, documentVersion: 1);

        var parsed = documentManager.GetDocument(uri)!;
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Code == DiagnosticCodes.UnsupportedModeFeature);

        var inlayDefault = new InlayHintHandler(documentManager, null, store);
        var defaultHints = await inlayDefault.Handle(new InlayHintParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 100, 0)
        }, CancellationToken.None);
        Assert.Equal(2, defaultHints!.Count());
        Assert.All(defaultHints!, hint => Assert.Equal(InlayHintKind.Parameter, hint.Kind));

        store.Apply(Settings($$"""
            {
              "projects": [
                { "rootUri": "{{UriOf(project)}}", "mode": "interpreter", "parameterHints": false, "inferredTypes": true, "codeLensReferences": false }
              ]
            }
            """));
        var inlayConfigured = await inlayDefault.Handle(new InlayHintParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 100, 0)
        }, CancellationToken.None);
        var typeHint = Assert.Single(inlayConfigured!);
        Assert.Equal(InlayHintKind.Type, typeHint.Kind);
        Assert.Equal(": int", typeHint.Label.String);
        Assert.Equal(new Position(5, 1), typeHint.Position);

        var lenses = new CodeLensHandler(documentManager, null, store);
        var lensResult = await lenses.Handle(new CodeLensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);
        Assert.Empty(lensResult!);
    }

    [Fact]
    public async Task Inspection_OpenBufferPriority_PackageSkip_AndNoGhostsAfterDeleteOrRename()
    {
        var project = Path.Combine(_root, "inspect");
        Directory.CreateDirectory(project);
        var badFile = Path.Combine(project, "bad.old8");
        var cleanFile = Path.Combine(project, "clean.old8");
        var syntaxFile = Path.Combine(project, "broken.old8");
        await File.WriteAllTextAsync(badFile, "result <- unknownVar\nPrintLine(result)\n");
        await File.WriteAllTextAsync(cleanFile, "x <- 1\nPrintLine(x)\n");
        await File.WriteAllTextAsync(syntaxFile, "func broken( {\n");
        var packagesDir = Path.Combine(project, "packages", "pkg");
        Directory.CreateDirectory(packagesDir);
        var packageFile = Path.Combine(packagesDir, "lib.old8");
        await File.WriteAllTextAsync(packageFile, "pkgBad <- unknownPkg\n");
        Directory.CreateDirectory(Path.Combine(project, "bin"));
        await File.WriteAllTextAsync(Path.Combine(project, "bin", "ignored.old8"), "ignored <- unknownIgnored\n");

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        var store = new WorkspaceConfigurationStore();
        documentManager.AttachWorkspaceIndex(index);
        documentManager.AttachConfigurationStore(store);
        var handler = new ProjectInspectionHandler(documentManager, index, store);
        var rootUri = UriOf(project);

        var first = await handler.Handle(new ProjectInspectionRequest
        {
            RootUri = rootUri,
            RunId = "run-1",
            FileBudget = 100
        }, CancellationToken.None);

        Assert.Equal(rootUri, first.RootUri);
        Assert.Equal("run-1", first.RunId);
        Assert.False(string.IsNullOrEmpty(first.SnapshotId));
        Assert.Equal(3, first.Total); // broken + clean + bad，package/bin 排除
        Assert.Equal(3, first.Analyzed);
        Assert.Equal(1, first.Skipped);
        Assert.Equal(0, first.Failed);
        Assert.Equal(0, first.Pending);
        Assert.False(first.IsPartial);
        Assert.False(first.IsCancelled);
        Assert.Contains(first.SkippedFiles, f => f.Reason == "package-directory" && f.Uri.Contains("packages"));
        var resultUris = first.Issues.Select(i => i.Uri).ToList();
        Assert.Contains(UriOf(badFile), resultUris);
        Assert.Contains(UriOf(syntaxFile), resultUris);
        Assert.DoesNotContain(UriOf(cleanFile), resultUris);
        Assert.DoesNotContain(resultUris, u => u.Contains("lib.old8"));
        Assert.DoesNotContain(resultUris, u => u.Contains("ignored.old8"));
        var semantic = first.Issues.Single(i => i.Uri == UriOf(badFile));
        Assert.Contains(semantic.Diagnostics, d => d.Code == "O8-SEM-001");
        Assert.False(semantic.FromOpenBuffer);
        Assert.Equal("result <- unknownVar\nPrintLine(result)\n", await File.ReadAllTextAsync(badFile));

        // 未保存缓冲优先：磁盘仍是错误内容，但打开缓冲已修复则不报告问题。
        var uriBad = UriOf(badFile);
        documentManager.UpdateDocument(uriBad, "result <- 1\nPrintLine(result)\n", documentVersion: 1);
        var withOpen = await handler.Handle(new ProjectInspectionRequest
        {
            RootUri = rootUri,
            RunId = "run-2",
            FileBudget = 100
        }, CancellationToken.None);
        Assert.NotEqual(first.SnapshotId, withOpen.SnapshotId);
        Assert.DoesNotContain(withOpen.Issues, i => i.Uri == uriBad);
        Assert.Equal(3, withOpen.Analyzed);

        // 删除/重命名后重跑没有幽灵问题。
        File.Delete(syntaxFile);
        var renamed = Path.Combine(project, "renamed.old8");
        File.Move(badFile, renamed);
        var afterRename = await handler.Handle(new ProjectInspectionRequest
        {
            RootUri = rootUri,
            RunId = "run-3",
            FileBudget = 100
        }, CancellationToken.None);
        Assert.Equal(3, afterRename.Total);
        Assert.DoesNotContain(afterRename.Issues, i => i.Uri == UriOf(syntaxFile));
    }

    [Fact]
    public async Task Inspection_BudgetChunksAndCancellationReturnPartialResult()
    {
        var project = Path.Combine(_root, "budget");
        Directory.CreateDirectory(project);
        for (var i = 0; i < 5; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(project, $"f{i}.old8"),
                $"value{i} <- unknown{i}\nPrintLine(value{i})\n");
        }

        var documentManager = new DocumentManager();
        var index = new WorkspaceIndex(documentManager);
        var store = new WorkspaceConfigurationStore();
        var handler = new ProjectInspectionHandler(documentManager, index, store);
        var rootUri = UriOf(project);

        var budgeted = await handler.Handle(new ProjectInspectionRequest
        {
            RootUri = rootUri,
            RunId = "budget-run",
            FileBudget = 2,
            ChunkSize = 1
        }, CancellationToken.None);
        Assert.Equal(5, budgeted.Total);
        Assert.Equal(2, budgeted.Analyzed);
        Assert.Equal(3, budgeted.Pending);
        Assert.True(budgeted.IsPartial);
        Assert.False(budgeted.IsCancelled);
        Assert.Equal(2, budgeted.FileBudget);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var cancelled = await handler.Handle(new ProjectInspectionRequest
        {
            RootUri = rootUri,
            RunId = "cancel-run",
            FileBudget = 100
        }, cts.Token);
        Assert.True(cancelled.IsCancelled);
        Assert.True(cancelled.IsPartial);
        Assert.True(cancelled.Analyzed < 5);
        Assert.Equal("cancel-run", cancelled.RunId);
        Assert.Equal(5, cancelled.Total);
    }
}
