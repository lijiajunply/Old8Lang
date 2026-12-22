using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// 项目感知绑定解析（D 批）测试：导入、别名、模块别名、同名覆盖、项目隔离与推测绑定。
/// </summary>
public class ProjectBindingResolverTests : IDisposable
{
    private readonly string _root;

    public ProjectBindingResolverTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "old8lang-binding-" + Guid.NewGuid().ToString("N"));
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

    private void Open(DocumentManager manager, string path, string content)
    {
        manager.UpdateDocument(ToUri(path), content);
    }

    [Fact]
    public void TwoProjectsSameExport_ImportsResolveToOwnProject()
    {
        Write("项目 A/o8package.json", "{\"projectName\":\"a\"}");
        var aLib = Write("项目 A/lib.old8", "func sharedExport() -> int {\n    return 1\n}\n");
        var aMain = Write("项目 A/main.old8",
            "import { sharedExport } from \"./lib.old8\"\nresult <- sharedExport()\n");
        Write("项目 B/o8package.json", "{\"projectName\":\"b\"}");
        var bLib = Write("项目 B/lib.old8", "func sharedExport() -> int {\n    return 2\n}\n");
        var bMain = Write("项目 B/main.old8",
            "import { sharedExport } from \"./lib.old8\"\nresult <- sharedExport()\n");

        var manager = new DocumentManager();
        Open(manager, aMain, File.ReadAllText(aMain));
        Open(manager, bMain, File.ReadAllText(bMain));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(aMain), index);
        var file = resolver.FindFileByUri(ToUri(aMain))!;
        var binding = resolver.ResolveAt(file, 1, 12);

        Assert.NotNull(binding);
        Assert.Equal(BindingKind.ImportedExport, binding.Kind);
        Assert.Equal(ToUri(aLib), binding.Symbol.Location.Uri);
        Assert.Equal("a", resolver.GetProject(binding.DefinitionFile!).ProjectName);

        var bResolver = BindingResolver.ForFile(ToUri(bMain), index);
        var bFile = bResolver.FindFileByUri(ToUri(bMain))!;
        var bBinding = bResolver.ResolveAt(bFile, 1, 12);
        Assert.NotNull(bBinding);
        Assert.Equal(ToUri(bLib), bBinding.Symbol.Location.Uri);

        // 引用与重命名不跨项目
        var references = resolver.FindReferences(binding, includeDeclaration: true);
        Assert.Equal(3, references.Count);
        Assert.All(references, location =>
            Assert.True(location.Uri == ToUri(aLib) || location.Uri == ToUri(aMain)));
        Assert.DoesNotContain(references, location => location.Uri == ToUri(bLib) || location.Uri == ToUri(bMain));

        var renameResolver = BindingResolver.ForFile(ToUri(aLib), index);
        var declarationFile = renameResolver.FindFileByUri(ToUri(aLib))!;
        var declaration = renameResolver.ResolveAt(declarationFile, 0, 5);
        Assert.NotNull(declaration);
        Assert.True(renameResolver.TryCollectRenameLocations(declaration, out var grouped, out _));
        Assert.Equal(2, grouped.Count);
        Assert.Contains(grouped.Keys, uri => uri == ToUri(aLib));
        Assert.Contains(grouped.Keys, uri => uri == ToUri(aMain));
        Assert.DoesNotContain(grouped.Keys, uri => uri == ToUri(bLib) || uri == ToUri(bMain));
    }

    [Fact]
    public void LaterImportOverridesEarlierSameName()
    {
        Write("o8package.json", "{\"projectName\":\"override\"}");
        var first = Write("first.old8", "func pick() -> int {\n    return 1\n}\n");
        Write("second.old8", "func pick() -> int {\n    return 2\n}\n");
        var main = Write("main.old8",
            "import { pick } from \"./first.old8\"\n" +
            "import { pick } from \"./second.old8\"\n" +
            "value <- pick()\n");

        var manager = new DocumentManager();
        Open(manager, main, File.ReadAllText(main));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(main), index);
        var file = resolver.FindFileByUri(ToUri(main))!;
        var binding = resolver.ResolveAt(file, 2, 10);

        Assert.NotNull(binding);
        Assert.Equal("second.old8", Path.GetFileName(binding.DefinitionFile!.FilePath));
        Assert.NotEqual(ToUri(first), binding.Symbol.Location.Uri);
    }

    [Fact]
    public async Task SelectiveAlias_DefinitionAndRenameStayLocal()
    {
        Write("o8package.json", "{\"projectName\":\"alias\"}");
        var lib = Write("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n");
        var main = Write("main.old8",
            "import { greet as hello } from \"./lib.old8\"\n" +
            "PrintLine(hello())\n");
        var libText = File.ReadAllText(lib);

        var manager = new DocumentManager();
        Open(manager, lib, libText);
        Open(manager, main, File.ReadAllText(main));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(main), index);
        var file = resolver.FindFileByUri(ToUri(main))!;
        var aliasBinding = resolver.ResolveAt(file, 1, 12);

        Assert.NotNull(aliasBinding);
        Assert.Equal(BindingKind.ImportAlias, aliasBinding.Kind);
        Assert.Equal(0, aliasBinding.Symbol.Location.Line);

        var definitionHandler = new DefinitionHandler(manager, index);
        var definition = await definitionHandler.Handle(new DefinitionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(main)) },
            Position = new Position(1, 12)
        }, CancellationToken.None);

        var definitionLocation = Assert.Single(definition!.ToList());
        Assert.Equal(ToUri(main), definitionLocation.Location!.Uri.ToString());
        Assert.Equal(0, definitionLocation.Location.Range.Start.Line);

        // 重命名本地别名只改本文件的别名声明与使用
        var renameHandler = new RenameHandler(manager, index);
        var aliasRename = await renameHandler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(main)) },
            Position = new Position(1, 12),
            NewName = "hi"
        }, CancellationToken.None);

        Assert.NotNull(aliasRename);
        var aliasUris = aliasRename.Changes!.Select(pair => pair.Key.ToString()).ToList();
        Assert.Equal([ToUri(main)], aliasUris);
        var aliasEdits = aliasRename.Changes![new Uri(ToUri(main))].ToList();
        Assert.Equal(2, aliasEdits.Count);
        Assert.All(aliasEdits, edit => Assert.Equal("hi", edit.NewText));
        Assert.Equal(libText, File.ReadAllText(lib));

        // 重命名导出名只改定义与 import 中的原名，不改别名与别名使用
        var exportRename = await renameHandler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(lib)) },
            Position = new Position(0, 5),
            NewName = "welcome"
        }, CancellationToken.None);

        Assert.NotNull(exportRename);
        Assert.Single(exportRename.Changes![new Uri(ToUri(lib))]);
        var mainEdits = exportRename.Changes![new Uri(ToUri(main))].ToList();
        var mainEdit = Assert.Single(mainEdits);
        Assert.Equal(0, mainEdit.Range.Start.Line);
        Assert.Equal("welcome", mainEdit.NewText);
    }

    [Fact]
    public async Task ModuleAliasMember_ResolvesAndRenamesMemberAndAlias()
    {
        Write("o8package.json", "{\"projectName\":\"module-alias\"}");
        var lib = Write("lib.old8", "func compute() -> int {\n    return 3\n}\n");
        var main = Write("main.old8",
            "import \"./lib.old8\" as lib\n" +
            "value <- lib.compute()\n");

        var manager = new DocumentManager();
        Open(manager, main, File.ReadAllText(main));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(main), index);
        var file = resolver.FindFileByUri(ToUri(main))!;
        var memberBinding = resolver.ResolveAt(file, 1, 15);

        Assert.NotNull(memberBinding);
        Assert.Equal(BindingKind.ModuleAliasMember, memberBinding.Kind);
        Assert.Equal(ToUri(lib), memberBinding.Symbol.Location.Uri);

        var handler = new RenameHandler(manager, index);
        var memberRename = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(main)) },
            Position = new Position(1, 15),
            NewName = "calculate"
        }, CancellationToken.None);

        Assert.NotNull(memberRename);
        Assert.Single(memberRename.Changes![new Uri(ToUri(lib))]);
        var memberEdit = Assert.Single(memberRename.Changes![new Uri(ToUri(main))]);
        Assert.Equal(1, memberEdit.Range.Start.Line);
        Assert.Equal("calculate", memberEdit.NewText);

        var aliasRename = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(main)) },
            Position = new Position(1, 10),
            NewName = "m"
        }, CancellationToken.None);

        Assert.NotNull(aliasRename);
        Assert.Equal([ToUri(main)], aliasRename.Changes!.Select(pair => pair.Key.ToString()));
        var aliasEdits = aliasRename.Changes![new Uri(ToUri(main))].ToList();
        Assert.Equal(2, aliasEdits.Count);
        Assert.All(aliasEdits, edit => Assert.Equal("m", edit.NewText));
    }

    [Fact]
    public async Task StandaloneUniqueCandidate_IsSpeculativeAndCannotRename()
    {
        var defs = Write("defs.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");
        var usage = Write("usage.old8", "result <- sharedAdd(1, 2)\n");

        var manager = new DocumentManager();
        Open(manager, usage, File.ReadAllText(usage));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(usage), index);
        var file = resolver.FindFileByUri(ToUri(usage))!;
        var binding = resolver.ResolveAt(file, 0, 12);

        Assert.NotNull(binding);
        Assert.True(binding.IsSpeculative);
        Assert.Equal(ToUri(defs), binding.Symbol.Location.Uri);

        var handler = new RenameHandler(manager, index);
        var rename = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(usage)) },
            Position = new Position(0, 12),
            NewName = "combine"
        }, CancellationToken.None);

        Assert.Null(rename);

        var hoverHandler = new HoverHandler(manager, index);
        var hover = await hoverHandler.Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(ToUri(usage)) },
            Position = new Position(0, 12)
        }, CancellationToken.None);
        Assert.NotNull(hover);
        var markup = hover.Contents.MarkupContent;
        Assert.NotNull(markup);
        Assert.Contains("推测", markup.Value);
    }

    [Fact]
    public void AmbiguousSameNameCandidates_ProduceNoBinding()
    {
        Write("defs1.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a + b\n}\n");
        Write("defs2.old8", "func sharedAdd(a: int, b: int) -> int {\n    return a - b\n}\n");
        var usage = Write("usage.old8", "result <- sharedAdd(1, 2)\n");

        var manager = new DocumentManager();
        Open(manager, usage, File.ReadAllText(usage));
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var resolver = BindingResolver.ForFile(ToUri(usage), index);
        var file = resolver.FindFileByUri(ToUri(usage))!;
        var binding = resolver.ResolveAt(file, 0, 12);

        Assert.Null(binding);
    }

    [Fact]
    public void Diagnostics_UseSharedBindingResolution()
    {
        Write("o8package.json", "{\"projectName\":\"diag\"}");
        var lib = Write("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n");
        var main = Write("main.old8",
            "import { missing } from \"./lib.old8\"\n" +
            "func demo() -> int {\n" +
            "    return unknownName\n" +
            "}\n");

        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);
        var result = manager.UpdateDocument(ToUri(main), File.ReadAllText(main));

        Assert.NotNull(lib);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Severity == Old8Lang.LanguageServer.Models.DiagnosticSeverity.Error &&
            diagnostic.Message.Contains("不存在导出符号 'missing'"));
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Severity == Old8Lang.LanguageServer.Models.DiagnosticSeverity.Error &&
            diagnostic.Message.Contains("未定义的符号 'unknownName'"));
    }
}
