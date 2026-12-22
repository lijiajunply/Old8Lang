using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

/// <summary>G 批：已安装包入口导出索引、自动导入建议、包升级失效与状态计数。</summary>
public class PackageIndexAutoImportTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-package-index-" + Guid.NewGuid().ToString("N"));

    public PackageIndexAutoImportTests()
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
            // 忽略清理失败
        }
    }

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string CreateProject(out string packageEntry)
    {
        Write("o8package.json", "{\"projectName\":\"host\"}");
        Write("packages/demo/o8package.json", "{\"projectName\":\"demo\",\"version\":\"1.0.0\",\"main\":\"src/demo.old8\"}");
        packageEntry = Write("packages/demo/src/demo.old8",
            "func demoFunc() -> string {\n    return \"demo\"\n}\n");
        return Write("main.old8", "func demo() -> void {\n    PrintLine(demoFunc)\n}\n");
    }

    private (DocumentManager Manager, WorkspaceIndex Index, string MainUri, string MainText, Old8Lang.LanguageServer.Models.DocumentParseResult Document)
        OpenMain(string mainPath, string mainText)
    {
        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);
        var mainUri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(mainPath).ToString();
        var document = manager.UpdateDocument(mainUri, mainText);
        return (manager, index, mainUri, mainText, document);
    }

    [Fact]
    public async Task PackageExport_OffersAutoImportQuickFixAndCompletion()
    {
        var mainPath = CreateProject(out var packageEntry);
        var mainText = File.ReadAllText(mainPath);
        var (manager, index, mainUri, _, document) = OpenMain(mainPath, mainText);

        var info = document.Diagnostics.FirstOrDefault(d => d.Message.Contains("未定义的符号 'demoFunc'"));
        Assert.NotNull(info);

        var diagnostic = new Diagnostic
        {
            Message = info.Message,
            Range = new Range(new Position(info.Line - 1, info.Column), new Position(info.Line - 1, info.Column)),
            Severity = DiagnosticSeverity.Error
        };
        var codeActionHandler = new CodeActionHandler(manager);
        var actions = await codeActionHandler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(mainUri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>(diagnostic) }
        }, CancellationToken.None);
        var editAction = actions!
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .SingleOrDefault(action => action.Title.Contains("从 \"demo\" 导入 'demoFunc'"));
        Assert.NotNull(editAction);
        var edit = Assert.Single(editAction.Edit!.Changes![new Uri(mainUri)]);
        Assert.Contains("import { demoFunc } from \"demo\"", edit.NewText);

        // 包内入口本身也可通过 `import { ... } from "demo"` 解析
        var importedText = "import { demoFunc } from \"demo\"\nPrintLine(demoFunc())\n";
        var (importedManager, importedIndex, importedUri, _, _) = OpenMain(mainPath, importedText);
        var resolver = BindingResolver.ForFile(importedUri, importedIndex);
        var importedFile = resolver.FindFileByUri(importedUri)!;
        var binding = resolver.ResolveAt(importedFile, 1, 12);
        Assert.NotNull(binding);
        Assert.Equal(BindingKind.ImportedExport, binding.Kind);
        Assert.Equal(Path.GetFullPath(packageEntry), Path.GetFullPath(binding.DefinitionFile!.FilePath!));
        Assert.NotNull(importedManager);

        // 补全附加编辑：输入缺失名字的补全应带包导入
        var completionHandler = new CompletionHandler(manager, index);
        var completions = await completionHandler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(mainUri) },
            Position = new Position(1, 16)
        }, CancellationToken.None);
        var item = completions.Items.FirstOrDefault(entry =>
            entry.Label == "demoFunc" && entry.Detail != null && entry.Detail.Contains("\"demo\""));
        Assert.NotNull(item);
        Assert.NotNull(item.AdditionalTextEdits);
        Assert.Single(item.AdditionalTextEdits!);
    }


    [Fact]
    public void VersionedPackages_SelectHighestVersionEntry()
    {
        Write("o8package.json", "{\"projectName\":\"host\"}");
        Write("packages/versioned@1.0.0/o8package.json", "{\"projectName\":\"versioned\",\"version\":\"1.0.0\",\"main\":\"index.old8\"}");
        Write("packages/versioned@1.0.0/index.old8", "func oldFunc() -> int {\n    return 1\n}\n");
        Write("packages/versioned@2.0.0/o8package.json", "{\"projectName\":\"versioned\",\"version\":\"2.0.0\",\"main\":\"index.old8\"}");
        Write("packages/versioned@2.0.0/index.old8", "func newFunc() -> int {\n    return 2\n}\n");
        var mainPath = Write("main.old8", "PrintLine(1)\n");

        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var package = index.GetInstalledPackages(mainPath).Single(entry => entry.PackageName == "versioned");
        Assert.Equal("2.0.0", package.Version);
        Assert.Contains("newFunc", package.Exports.Keys);
        Assert.DoesNotContain("oldFunc", package.Exports.Keys);
    }

    [Fact]
    public void MultiRootWorkspace_PackagesAreProjectScoped()
    {
        Write("项目A/o8package.json", "{\"projectName\":\"A\"}");
        Write("项目A/packages/pkgA/o8package.json", "{\"projectName\":\"pkgA\",\"main\":\"index.old8\"}");
        Write("项目A/packages/pkgA/index.old8", "func funcA() -> int {\n    return 1\n}\n");
        Write("项目B/o8package.json", "{\"projectName\":\"B\"}");
        Write("项目B/packages/pkgB/o8package.json", "{\"projectName\":\"pkgB\",\"main\":\"index.old8\"}");
        Write("项目B/packages/pkgB/index.old8", "func funcB() -> int {\n    return 2\n}\n");
        var fileA = Write("项目A/main.old8", "PrintLine(1)\n");
        var fileB = Write("项目B/main.old8", "PrintLine(2)\n");

        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([Path.Combine(_root, "项目A"), Path.Combine(_root, "项目B")]);

        var packagesA = index.GetInstalledPackages(fileA);
        var packagesB = index.GetInstalledPackages(fileB);
        Assert.Contains(packagesA, package => package.PackageName == "pkgA");
        Assert.DoesNotContain(packagesA, package => package.PackageName == "pkgB");
        Assert.Contains(packagesB, package => package.PackageName == "pkgB");
        Assert.DoesNotContain(packagesB, package => package.PackageName == "pkgA");
    }

    [Fact]
    public async Task PackageAlias_IsReusedByQuickFixAndCompletion()
    {
        CreateProject(out _);
        var main = Write(
            "main.old8",
            "import \"demo\" as demo\nfunc demo() -> void {\n    PrintLine(demoFunc)\n}\n");
        var mainText = File.ReadAllText(main);
        var (manager, index, mainUri, _, document) = OpenMain(main, mainText);

        var info = Assert.Single(document.Diagnostics, d => d.Message.Contains("demoFunc"));
        var diagnostic = new Diagnostic
        {
            Message = info.Message,
            Range = new Range(new Position(info.Line - 1, info.Column), new Position(info.Line - 1, info.Column)),
            Severity = DiagnosticSeverity.Error
        };
        var codeActions = await new CodeActionHandler(manager).Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(mainUri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>(diagnostic) }
        }, CancellationToken.None);
        var action = codeActions!
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .SingleOrDefault(item => item.Title.Contains("通过模块别名 'demo' 访问 'demoFunc'"));
        Assert.NotNull(action);
        var edit = Assert.Single(action.Edit!.Changes![new Uri(mainUri)]);
        Assert.Equal("demo.demoFunc", edit.NewText);

        var completions = await new CompletionHandler(manager, index).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(mainUri) },
            Position = new Position(2, 16)
        }, CancellationToken.None);
        var item = completions.Items.SingleOrDefault(entry =>
            entry.Label == "demoFunc" && entry.InsertText == "demo.demoFunc");
        Assert.NotNull(item);
        Assert.Null(item.AdditionalTextEdits);
    }

    [Fact]
    public void PackageUpgrade_InvalidatesExportIndex()
    {
        var mainPath = CreateProject(out var packageEntry);
        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var first = index.GetInstalledPackages(mainPath).Single(package => package.PackageName == "demo");
        Assert.Contains("demoFunc", first.Exports.Keys);
        Assert.True(index.GetStatus().InstalledPackageCount >= 1);

        File.WriteAllText(packageEntry,
            "func upgradedFunc() -> string {\n    return \"upgraded package\"\n}\n");

        var second = index.GetInstalledPackages(mainPath).Single(package => package.PackageName == "demo");
        Assert.DoesNotContain("demoFunc", second.Exports.Keys);
        Assert.Contains("upgradedFunc", second.Exports.Keys);

        // 工作区显式失效同样清空包缓存
        index.Invalidate();
        File.WriteAllText(packageEntry, "func afterInvalidate() -> int {\n    return 1\n}\n");
        var third = index.GetInstalledPackages(mainPath).Single(package => package.PackageName == "demo");
        Assert.Contains("afterInvalidate", third.Exports.Keys);
    }
}
