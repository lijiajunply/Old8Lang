using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_ImportPositionTests
{
    [Theory]
    [InlineData("import |")]
    [InlineData("import { helper } from |")]
    public async Task ImportModulePositionOnlyOffersWorkspaceModulePaths(string marked)
    {
        var (items, _) = await CompleteAsync(marked, writeWorkspaceFile: true);

        Assert.Contains(items, item =>
            item.Kind == CompletionItemKind.Module &&
            item.Label != null &&
            item.Label.EndsWith("library.old8", StringComparison.Ordinal));
        Assert.All(items, item => Assert.Equal(CompletionItemKind.Module, item.Kind));
        Assert.Contains(items, item =>
            item.InsertText is { } insertText &&
            insertText.StartsWith('"') &&
            insertText.EndsWith('"') &&
            insertText.Contains("library.old8", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.Label == "PrintLine" || item.Label == "helper");
    }

    [Fact]
    public async Task ImportPositionWithoutWorkspaceIndexReturnsNoOrdinaryVariables()
    {
        var (items, _) = await CompleteAsync("import |", writeWorkspaceFile: false);

        Assert.Empty(items);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task IndentedFromWithoutImportIsNotTreatedAsImportPosition()
    {
        var (items, _) = await CompleteAsync(
            "func main() -> void {\n    from |\n}",
            writeWorkspaceFile: true);

        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Module);
    }

    [Fact]
    public async Task WordContainingImportDoesNotEnableFromModuleCompletion()
    {
        var (items, _) = await CompleteAsync(
            "// important note\nfunc main() -> void {\n    from |\n}",
            writeWorkspaceFile: true);

        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Module);
    }

    [Fact]
    public async Task ImportModulePositionExcludesFilesFromOtherWorkspaceRoots()
    {
        var firstRoot = Directory.CreateTempSubdirectory("old8-import-first-").FullName;
        var secondRoot = Directory.CreateTempSubdirectory("old8-import-second-").FullName;
        File.WriteAllText(Path.Combine(firstRoot, "ownLibrary.old8"), "func own() -> void {\n}\n");
        File.WriteAllText(Path.Combine(secondRoot, "foreign.old8"), "func foreign() -> void {\n}\n");
        var uri = new Uri(Path.Combine(firstRoot, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "import |");
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([firstRoot, secondRoot]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, "import ".Length)
        }, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label?.Contains("ownLibrary.old8", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(items, item => item.Label?.Contains("foreign.old8", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ImportModulePositionRespectsNestedProjectManifestBoundary()
    {
        var root = Directory.CreateTempSubdirectory("old8-import-manifest-").FullName;
        var packageA = Path.Combine(root, "pkgA");
        var packageB = Path.Combine(root, "pkgB");
        Directory.CreateDirectory(packageA);
        Directory.CreateDirectory(packageB);
        File.WriteAllText(Path.Combine(packageA, "o8package.json"), "{\"projectName\":\"pkgA\"}");
        File.WriteAllText(Path.Combine(packageA, "own.old8"), "func own() -> void {\n}\n");
        File.WriteAllText(Path.Combine(packageB, "foreign.old8"), "func foreign() -> void {\n}\n");
        var uri = new Uri(Path.Combine(packageA, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "import |");
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, "import ".Length)
        }, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label?.Contains("own.old8", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(items, item => item.Label?.Contains("foreign.old8", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ImportModulePositionIncludesInstalledPackageNames()
    {
        var root = Directory.CreateTempSubdirectory("old8-import-package-").FullName;
        var package = Path.Combine(root, "packages", "demo");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(root, "o8package.json"), "{\"projectName\":\"host\"}");
        File.WriteAllText(
            Path.Combine(package, "o8package.json"),
            "{\"projectName\":\"demo\",\"version\":\"1.0.0\",\"main\":\"index.old8\"}");
        File.WriteAllText(Path.Combine(package, "index.old8"), "func sampleExport() -> int {\n    return 1\n}\n");
        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "import |");
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, "import ".Length)
        }, CancellationToken.None);
        var items = result.Items.ToList();

        var packageItem = Assert.Single(items, item => item.Label == "demo");
        Assert.Equal(CompletionItemKind.Module, packageItem.Kind);
        Assert.Equal("\"demo\"", packageItem.InsertText);
    }

    [Theory]
    [InlineData("{not valid json")]
    [InlineData(null)]
    public async Task ImportModulePositionToleratesMissingOrMalformedPackageManifest(string? manifestText)
    {
        var root = Directory.CreateTempSubdirectory("old8-import-broken-package-").FullName;
        var package = Path.Combine(root, "packages", "broken");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(root, "o8package.json"), "{\"projectName\":\"host\"}");
        if (manifestText is not null)
        {
            File.WriteAllText(Path.Combine(package, "o8package.json"), manifestText);
        }

        File.WriteAllText(Path.Combine(package, "index.old8"), "func brokenExport() -> int {\n    return 1\n}\n");
        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "import |");
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, "import ".Length)
        }, CancellationToken.None);

        var item = Assert.Single(result.Items, candidate => candidate.Label == "broken");
        Assert.Equal(CompletionItemKind.Module, item.Kind);
        Assert.Equal("已安装包", item.Detail);
        Assert.Equal("\"broken\"", item.InsertText);
    }

    [Fact]
    public async Task ImportModulePositionIncludesStandardLibraryNames()
    {
        var (items, _) = await CompleteAsync("import |", writeWorkspaceFile: true);

        var mathItem = Assert.Single(items, item => item.Label == "Math");
        Assert.Equal(CompletionItemKind.Module, mathItem.Kind);
        Assert.Equal("标准库", mathItem.Detail);
        Assert.Equal("\"Math\"", mathItem.InsertText);
    }

    [Fact]
    public async Task ImportModulePositionEscapesBackslashAndQuoteInInsertText()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("old8-import-escapes-").FullName;
        File.WriteAllText(Path.Combine(root, "a\\b.old8"), "func slashName() -> void {\n}\n");
        File.WriteAllText(Path.Combine(root, "a\"b.old8"), "func quoteName() -> void {\n}\n");
        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, "import |");
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, "import ".Length)
        }, CancellationToken.None);
        var items = result.Items.ToList();

        var slashItem = Assert.Single(items, item => item.Label == "./a\\b.old8");
        Assert.Equal("\"./a\\\\b.old8\"", slashItem.InsertText);
        var quoteItem = Assert.Single(items, item => item.Label == "./a\"b.old8");
        Assert.Equal("\"./a\\\"b.old8\"", quoteItem.InsertText);

        foreach (var (marked, label, insertText) in new[]
                 {
                     ("import \"./a\\\\b|", "./a\\b.old8", "\"./a\\\\b.old8\""),
                     ("import \"./a\\\"b|", "./a\"b.old8", "\"./a\\\"b.old8\"")
                 })
        {
            var marker = marked.IndexOf('|');
            var text = marked.Remove(marker, 1);
            var prefixUri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
            var prefixManager = new DocumentManager();
            prefixManager.UpdateDocument(prefixUri, text);
            using var prefixWorkspace = new WorkspaceIndex(prefixManager);
            prefixWorkspace.SetRoots([root]);
            var prefixResult = await new CompletionHandler(prefixManager, prefixWorkspace).Handle(new CompletionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = new Uri(prefixUri) },
                Position = new Position(0, marker)
            }, CancellationToken.None);

            var item = Assert.Single(prefixResult.Items, candidate => candidate.Label == label);
            Assert.NotNull(item.TextEdit);
            Assert.Equal(insertText, item.TextEdit!.TextEdit!.NewText);
        }
    }

    [Theory]
    [InlineData("import \"./li|")]
    [InlineData("import \"./li|\"")]
    [InlineData("import ./li|")]
    [InlineData("import li|")]
    [InlineData("import { helper } from \"./li|")]
    public async Task ImportPositionWithTypedPrefixKeepsOnlyMatchingModulePaths(string marked)
    {
        var (items, position) = await CompleteAsync(marked, writeWorkspaceFile: true);

        Assert.NotEmpty(items);
        Assert.All(items, item =>
        {
            Assert.Equal(CompletionItemKind.Module, item.Kind);
            Assert.EndsWith("library.old8", item.Label, StringComparison.Ordinal);
            Assert.NotNull(item.TextEdit);
            Assert.True(item.TextEdit!.IsTextEdit);
            Assert.Equal(item.InsertText, item.TextEdit.TextEdit!.NewText);
            Assert.True(item.TextEdit.TextEdit.Range.Start.Character < position.Character);
            Assert.True(item.TextEdit.TextEdit.Range.End.Character >= position.Character);
        });
    }

    [Theory]
    [InlineData("import \"./li|\"")]
    [InlineData("import ./li|")]
    [InlineData("import \"./li|brary.old8\"")]
    [InlineData("import \"./li|brary.old8")]
    [InlineData("import ./li|brary.old8")]
    public async Task ImportPrefixReplacementProducesAValidQuotedImport(string marked)
    {
        var (items, _) = await CompleteAsync(marked, writeWorkspaceFile: true);
        var item = Assert.Single(items, candidate =>
            candidate.Label?.EndsWith("library.old8", StringComparison.Ordinal) == true);
        var edit = item.TextEdit!.TextEdit!;
        var original = marked.Remove(marked.IndexOf('|'), 1);
        var start = edit.Range.Start.Character;
        var end = edit.Range.End.Character;
        var replaced = original[..start] + edit.NewText + original[end..];

        Assert.Equal("import \"./library.old8\"", replaced);
    }

    [Fact]
    public async Task ImportBarePrefixFiltersStandardLibraryByTypedName()
    {
        var (items, _) = await CompleteAsync("import Ma|", writeWorkspaceFile: true);

        Assert.Contains(items, item => item.Label == "Math" && item.Kind == CompletionItemKind.Module);
        Assert.All(items, item => Assert.StartsWith("Ma", item.Label, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImportPrefixMatchesNestedProjectModulePath()
    {
        var root = Directory.CreateTempSubdirectory("old8-import-nested-").FullName;
        var helpers = Path.Combine(root, "helpers");
        Directory.CreateDirectory(helpers);
        File.WriteAllText(Path.Combine(helpers, "library.old8"), "func helper() -> void {\n}\n");

        foreach (var marked in new[] { "import \"./helpers/li|", "import helpers/li|" })
        {
            var marker = marked.IndexOf('|');
            var text = marked.Remove(marker, 1);
            var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
            var manager = new DocumentManager();
            manager.UpdateDocument(uri, text);
            using var workspace = new WorkspaceIndex(manager);
            workspace.SetRoots([root]);
            var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
                Position = new Position(0, marker)
            }, CancellationToken.None);

            var item = Assert.Single(result.Items, candidate => candidate.Label == "./helpers/library.old8");
            Assert.NotNull(item.TextEdit);
            Assert.Equal("\"./helpers/library.old8\"", item.TextEdit!.TextEdit!.NewText);
        }
    }

    [Fact]
    public async Task MultilineNamedImportFromPrefixReturnsModuleCandidates()
    {
        var (items, position) = await CompleteAsync(
            "import {\n    helper\n} from \"./li|",
            writeWorkspaceFile: true);

        var item = Assert.Single(items, candidate =>
            candidate.Label?.EndsWith("library.old8", StringComparison.Ordinal) == true);
        Assert.NotNull(item.TextEdit);
        Assert.True(item.TextEdit!.IsTextEdit);
        Assert.Equal(position.Line, item.TextEdit.TextEdit!.Range.End.Line);
        Assert.Equal(item.InsertText, item.TextEdit.TextEdit.NewText);
        Assert.DoesNotContain(items, candidate => candidate.Label == "PrintLine");
    }

    [Theory]
    [InlineData("li")]
    [InlineData("library")]
    [InlineData("../li")]
    public async Task ImportBarePrefixMatchesParentSiblingModuleDirectory(string typedPrefix)
    {
        var root = Directory.CreateTempSubdirectory("old8-import-sibling-").FullName;
        var source = Path.Combine(root, "src");
        var library = Path.Combine(root, "lib");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(library);
        File.WriteAllText(Path.Combine(library, "library.old8"), "func helper() -> void {\n}\n");
        var uri = new Uri(Path.Combine(source, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        var original = $"import {typedPrefix}";
        manager.UpdateDocument(uri, original);
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, $"import {typedPrefix}".Length)
        }, CancellationToken.None);

        var item = Assert.Single(result.Items, candidate => candidate.Label == "../lib/library.old8");
        Assert.NotNull(item.TextEdit);
        Assert.Equal("\"../lib/library.old8\"", item.TextEdit!.TextEdit!.NewText);
        var edit = item.TextEdit.TextEdit;
        var replaced = original[..edit.Range.Start.Character] + edit.NewText + original[edit.Range.End.Character..];
        Assert.Equal("import \"../lib/library.old8\"", replaced);
    }

    private static async Task<(IReadOnlyList<CompletionItem> Items, Position Position)> CompleteAsync(
        string marked,
        bool writeWorkspaceFile)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        var root = Directory.CreateTempSubdirectory("old8-import-completion-").FullName;
        if (writeWorkspaceFile)
        {
            File.WriteAllText(Path.Combine(root, "library.old8"), "func helper() -> void {\n}\n");
        }

        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var handler = writeWorkspaceFile
            ? new CompletionHandler(manager, workspace)
            : new CompletionHandler(manager);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return (result.Items.ToList(), position);
    }
}
