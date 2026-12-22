using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// LSP 对 `del` 与弃元的支持：删除目标的标识符出现在引用/重命名位置，
/// 且包含弃元与 `del` 的代码可以正常解析。
/// </summary>
public class DiscardAndDeleteLanguageSupportTests : IDisposable
{
    private readonly string _root;

    public DiscardAndDeleteLanguageSupportTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "old8lang-discard-del-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void DelTarget_IdentifierIsIndexedForReferencesAndRename()
    {
        var path = Path.Combine(_root, "del_refs.old8");
        File.WriteAllText(path, "x <- 1\ndel x\nx <- 2\n");
        var uri = DocumentUri.FromFileSystemPath(path).ToString();

        var index = new WorkspaceIndex(new DocumentManager());
        index.SetRoots([_root]);

        var references = index.FindReferences("x", uri);
        Assert.Equal(3, references.Count);
        Assert.Contains(references, location => location.Line == 1);

        var renameLocations = index.FindRenameLocations("x", uri);
        var locations = Assert.Single(renameLocations.Values);
        Assert.Equal(3, locations.Count);
    }

    [Fact]
    public void DiscardAndDeleteSyntax_ParsesWithoutDiagnostics()
    {
        const string code = """
            x <- 1
            y <- 2
            _ <- x;
            (a, _, _) <- (x, y, 3)
            del y
            """;

        var tokens = LangTokenizer.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code, "discard_del.old8");
        var program = parser.ParseProgram();

        Assert.NotNull(program);
        Assert.NotEmpty(program.OtherStatements);
        Assert.True(program.OtherStatements.Count >= 4);
    }

    [Fact]
    public void ProvableUseAfterDelete_IsReported()
    {
        const string code = """
            x <- 1
            del x
            PrintLine(x)
            """;

        var diagnostics = AnalyzeCode("use_after_del.old8", code);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("已删除"));
    }

    [Fact]
    public void UseAfterDelete_AfterRestoringAssignment_IsNotReported()
    {
        const string code = """
            x <- 1
            del x
            x <- 2
            PrintLine(x)
            """;

        var diagnostics = AnalyzeCode("restored_after_del.old8", code);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("已删除"));
    }

    [Fact]
    public void UseAfterDelete_WhenEarlierArgumentMayRestore_IsNotReported()
    {
        const string code = """
            restore <- () -> 1
            x <- 1
            del x
            PrintLine(restore(), x)
            """;

        var diagnostics = AnalyzeCode("possible_restore_del.old8", code);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("已删除"));
    }

    [Fact]
    public void UseAfterDelete_InNestedBlock_IsNotReportedFromOuterBlock()
    {
        const string code = """
            x <- 1
            del x
            if true {
                PrintLine(x)
            }
            """;

        var diagnostics = AnalyzeCode("nested_use_after_del.old8", code);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("已删除"));
    }

    [Fact]
    public void DiscardBindings_DoNotEnterOrdinarySymbolTable()
    {
        const string code = """
            _ <- 1
            _ <- 2
            f <- (_, _) -> 42
            """;

        var root = BuildRootScope("discard_symbols.old8", code);

        Assert.DoesNotContain("_", root.Symbols.Keys);

        var lambdaScope = Assert.Single(root.Children, child => child.Kind == ScopeKind.Lambda);
        Assert.DoesNotContain("_", lambdaScope.Symbols.Keys);
    }

    [Fact]
    public void UnderscoreBindings_NeverEnterSymbolTable()
    {
        const string code = """
            _ <- 1
            f <- (_) -> 1
            func g(_, b) {
                return b
            }
            for _ in {1, 2} {
                PrintLine("tick")
            }
            """;

        var root = BuildRootScope("underscore_never_symbols.old8", code);

        var scopes = new List<SymbolScope>();
        CollectScopes(root, scopes);
        Assert.All(scopes, scope => Assert.DoesNotContain("_", scope.Symbols.Keys));
    }

    private static void CollectScopes(SymbolScope scope, List<SymbolScope> results)
    {
        results.Add(scope);
        foreach (var child in scope.Children)
        {
            CollectScopes(child, results);
        }
    }

    [Fact]
    public void ReadingUnderscore_IsReportedAsError()
    {
        const string code = """
            f <- (_) -> _ + 1
            """;

        var diagnostics = AnalyzeCode("read_underscore.old8", code);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("弃元"));
    }

    private static SymbolScope BuildRootScope(string fileName, string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code, fileName);
        var program = parser.ParseProgram();
        return new SymbolTableBuilder(fileName, tokens).BuildWithScope(program);
    }

    private List<DiagnosticInfo> AnalyzeCode(string fileName, string code)
    {
        var path = Path.Combine(_root, fileName);
        var uri = DocumentUri.FromFileSystemPath(path).ToString();
        var manager = new DocumentManager();
        return manager.UpdateDocument(uri, code).Diagnostics;
    }
}
