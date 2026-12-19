using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_ModuleMemberTests
{
    [Fact]
    public async Task ModuleAliasMemberCompletionOnlyOffersModuleExports()
    {
        var items = await CompleteAsync("""
            import "./library.old8" as library
            func main() -> void {
                result <- library.sam|
            }
            """);

        Assert.Contains(items, item => item.Label == "sampleExport");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Keyword);
    }

    [Fact]
    public async Task ModuleAliasMemberAfterBareDotOnlyOffersModuleExports()
    {
        var items = await CompleteAsync("""
            import "./library.old8" as library
            func main() -> void {
                result <- library.|
            }
            """);

        Assert.Contains(items, item => item.Label == "sampleExport");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Keyword);
    }

    [Fact]
    public async Task LocalVariableShadowingModuleAliasKeepsLocalClassMembers()
    {
        var items = await CompleteAsync("""
            import "./library.old8" as library
            class Holder {
                public name <- ""
            }
            func main() -> void {
                library <- Holder()
                result <- library.na|
            }
            """);

        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "sampleExport");
    }

    [Fact]
    public async Task StandardLibraryAliasMemberCompletionOffersExportedMembers()
    {
        var items = await CompleteAsync("""
            import "Math" as math
            func main() -> void {
                result <- math.Sq|
            }
            """);

        Assert.Contains(items, item => item.Label == "Sqrt");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Keyword);
    }

    [Fact]
    public async Task StandardLibraryAliasOptionalAccessMemberCompletionOffersExportedMembers()
    {
        var items = await CompleteAsync("""
            import "Math" as math
            func main() -> void {
                result <- math?.Sq|
            }
            """);

        Assert.Contains(items, item => item.Label == "Sqrt");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task StandardLibraryTypeModuleAliasListsExportedTypeNames()
    {
        var items = await CompleteAsync("""
            import "Vector" as vector
            func main() -> void {
                result <- vector.Vec|
            }
            """);

        Assert.Contains(items, item => item.Label == "Vector2");
        Assert.Contains(items, item => item.Kind == CompletionItemKind.Class);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task UnknownStandardLibraryAliasDoesNotFallBackToGlobals()
    {
        var items = await CompleteAsync("""
            import "NotARealStdLib" as missing
            func main() -> void {
                result <- missing.Sq|
            }
            """);

        Assert.Empty(items);
    }

    [Fact]
    public async Task InstalledPackageAliasMemberCompletionOffersExportedMembers()
    {
        var root = Directory.CreateTempSubdirectory("old8-package-alias-").FullName;
        var package = Path.Combine(root, "packages", "demo");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(root, "o8package.json"), "{\"projectName\":\"host\"}");
        File.WriteAllText(
            Path.Combine(package, "o8package.json"),
            "{\"projectName\":\"demo\",\"version\":\"1.0.0\",\"main\":\"index.old8\"}");
        File.WriteAllText(
            Path.Combine(package, "index.old8"),
            "func sampleExport() -> int {\n    return 1\n}\n");
        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, """
            import "demo" as demoModule
            func main() -> void {
                result <- demoModule.sam
            }
            """);
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(2, "    result <- demoModule.sam".Length)
        }, CancellationToken.None);
        var items = result.Items.ToList();

        Assert.Contains(items, item => item.Label == "sampleExport");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public void StandardLibraryMemberProviderDoesNotExposeSharedCachedList()
    {
        var first = StandardLibraryMemberCompletionProvider.Build("Math");
        Assert.NotNull(first);
        first!.Clear();

        var second = StandardLibraryMemberCompletionProvider.Build("Math");
        Assert.NotNull(second);
        Assert.NotEmpty(second);
        Assert.Contains(second, item => item.Label == "Sqrt");
    }

    [Fact]
    public async Task StandardLibraryMemberProviderSupportsConcurrentBuildCopies()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
            Task.Run(() => StandardLibraryMemberCompletionProvider.Build("Math"))));

        Assert.All(results, items =>
        {
            Assert.NotNull(items);
            Assert.Contains(items!, item => item.Label == "Sqrt");
            items!.Clear();
        });
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        var root = Directory.CreateTempSubdirectory("old8-module-members-").FullName;
        File.WriteAllText(
            Path.Combine(root, "library.old8"),
            "func sampleExport(value: int) -> int {\n    return value\n}\n");
        var uri = new Uri(Path.Combine(root, "app.old8")).AbsoluteUri;
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        using var workspace = new WorkspaceIndex(manager);
        workspace.SetRoots([root]);
        var result = await new CompletionHandler(manager, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return result.Items.ToList();
    }
}
