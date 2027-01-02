using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>W5 LSP：形参解构与 or 模式绑定的符号表/诊断适配。</summary>
public class SemanticAnalyzerW5Tests
{
    private static DocumentParseResult Parse(string code, string uri)
    {
        var manager = new DocumentManager();
        return manager.UpdateDocument(uri, code);
    }

    [Fact]
    public void ParameterDestructuring_DeclaresBindingsWithoutHiddenParameters()
    {
        const string code = """
            func dist((x1, y1), (x2, y2)) {
                dx <- x1 - x2
                dy <- y1 - y2
                return dx * dx + dy * dy
            }
            func greet({name, age}) {
                return name + age.ToStr()
            }
            PrintLine(dist((1, 2), (4, 6)))
            PrintLine(greet({"name": "Ada", "age": 36}))
            """;
        var document = Parse(code, "file:///param-destructuring.old8");
        var errors = document.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(d => $"{d.Line}:{d.Column} {d.Message}")));
        Assert.DoesNotContain(errors, diagnostic => diagnostic.Message.Contains("未定义"));
    }

    [Fact]
    public void OrPattern_BindingsInSwitchAndIs_AreDeclared()
    {
        const string code = """
            func pick(value) {
                return switch value {
                    case 1 | 2 -> "small"
                    case "a" | "b" -> "letters"
                    default -> "other"
                }
            }
            if {"kind": "a", "value": 3} is {kind: "a", value: v} | {kind: "b", value: v} {
                PrintLine(v)
            }
            PrintLine(pick(1))
            """;
        var document = Parse(code, "file:///or-pattern.old8");
        var errors = document.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

        Assert.DoesNotContain(errors, diagnostic => diagnostic.Message.Contains("未定义"));
    }
}
