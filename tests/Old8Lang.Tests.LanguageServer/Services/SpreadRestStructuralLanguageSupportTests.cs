using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// High-6 回归：剩余解构、结构模式绑定与集合展开对 LSP 的诊断/符号表可见，
/// 新语法零假阳性，同时真实未定义变量仍能被检出。
/// </summary>
public class SpreadRestStructuralLanguageSupportTests : IDisposable
{
    private readonly string _root;

    public SpreadRestStructuralLanguageSupportTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "old8lang-spread-rest-lsp-" + Guid.NewGuid().ToString("N"));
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
    public void RestDestructuring_TargetsEnterSymbolTable()
    {
        const string code = """
            [head, ..tail] <- [1, 2, 3]
            """;

        var root = BuildRootScope("rest_symbols.old8", code);

        Assert.Contains("head", root.Symbols.Keys);
        Assert.Contains("tail", root.Symbols.Keys);
        Assert.DoesNotContain("_", root.Symbols.Keys);
    }

    [Fact]
    public void RestDestructuring_References_NoUndefinedDiagnostics()
    {
        const string code = """
            [head, ..tail] <- [1, 2, 3]
            PrintLine(head.ToStr())
            PrintLine(tail[0].ToStr())
            """;

        var diagnostics = AnalyzeCode("rest_refs.old8", code);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号"));
    }

    [Fact]
    public void StructuralPattern_ListAndObjectBindings_NoUndefinedDiagnostics()
    {
        const string code = """
            func classify(value) {
                return switch value {
                    case [x, ..rest] if x > 0 -> x + Len(rest)
                    case {name: n} -> n
                    default -> 0
                }
            }
            PrintLine(classify([1, 2]).ToStr())
            PrintLine(classify({"name": 3}).ToStr())
            """;

        var diagnostics = AnalyzeCode("structural_bindings.old8", code);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号"));
    }

    [Fact]
    public void ForInPatternBindings_NoUndefinedDiagnostics()
    {
        const string code = """
            func scan(pairs) {
                for (k, v) in pairs if k != "" {
                    PrintLine(k)
                    PrintLine(v)
                }
                async for (ak, av) in pairs if ak != "" {
                    PrintLine(ak)
                    PrintLine(av)
                }
            }
            scan([("a", 1)])
            """;

        var diagnostics = AnalyzeCode("for_in_pattern_bindings.old8", code);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号 'k'"));
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号 'v'"));
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号 'ak'"));
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未定义的符号 'av'"));
    }

    [Fact]
    public void SpreadOnlyUsage_IsCountedAsRead_NoUnusedWarning()
    {
        const string code = """
            func wrap(items) {
                return [0, ...items]
            }
            PrintLine(Len(wrap([1, 2])).ToStr())
            """;

        var diagnostics = AnalyzeCode("spread_read.old8", code);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("未使用的变量"));
    }

    [Fact]
    public void SpreadSource_UndefinedVariable_IsReported()
    {
        const string code = """
            items <- [1, 2]
            built <- [0, ...missingItems]
            PrintLine(Len(built).ToStr())
            """;

        var diagnostics = AnalyzeCode("spread_undefined.old8", code);
        Assert.Contains(diagnostics, d => d.Message.Contains("未定义的符号 'missingItems'"));
    }

    [Fact]
    public void SpreadOfDeletedVariable_IsReported()
    {
        const string code = """
            x <- 1
            del x
            arr <- [...x]
            PrintLine(Len(arr).ToStr())
            """;

        var diagnostics = AnalyzeCode("spread_deleted.old8", code);
        Assert.Contains(diagnostics, d => d.Message.Contains("已删除"));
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
