using System.Text.RegularExpressions;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

public sealed record ExtractVariableResult(
    bool IsAllowed,
    string? Reason = null,
    string? VariableName = null,
    WorkspaceEdit? Edit = null)
{
    public static ExtractVariableResult Denied(string reason) => new(false, reason);
}

/// <summary>
/// 安全提取变量：仅放行单行简单赋值右侧的完整 token 表达式（不含控制流/声明/导入/注释/部分 token）。
/// </summary>
public static class ExtractVariableAnalyzer
{
    private static readonly Regex SimpleAssignmentLine = new(
        @"^(?<indent>[ \t]*)(?<name>[A-Za-z_][A-Za-z0-9_]*)[ \t]*<-[ \t]*(?<rhs>.+?)[ \t]*$",
        RegexOptions.Compiled);

    private static readonly HashSet<LangTokenType> ForbiddenTokens =
    [
        LangTokenType.Func, LangTokenType.Async, LangTokenType.Class, LangTokenType.Interface,
        LangTokenType.Mixin, LangTokenType.Enum, LangTokenType.Extension, LangTokenType.Implements,
        LangTokenType.Import, LangTokenType.From, LangTokenType.Extern, LangTokenType.Return,
        LangTokenType.If, LangTokenType.Else, LangTokenType.For, LangTokenType.While,
        LangTokenType.Try, LangTokenType.Catch, LangTokenType.Finally, LangTokenType.Throw,
        LangTokenType.Break, LangTokenType.Continue, LangTokenType.Yield, LangTokenType.Await,
        LangTokenType.Defer, LangTokenType.Using, LangTokenType.At, LangTokenType.Assignment
    ];

    public static ExtractVariableResult Analyze(
        DocumentParseResult document,
        OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range)
    {
        if (document.Ast == null || document.Tokens == null)
        {
            return ExtractVariableResult.Denied("文档存在解析错误，无法证明提取安全。");
        }

        if (range.Start.Line != range.End.Line)
        {
            return ExtractVariableResult.Denied("只能提取同一行内的表达式。");
        }

        var lines = document.Text.Split('\n');
        if (range.Start.Line < 0 || range.Start.Line >= lines.Length)
        {
            return ExtractVariableResult.Denied("选区行号无效。");
        }

        var line = lines[range.Start.Line].TrimEnd('\r');
        var startChar = (int)range.Start.Character;
        var endChar = (int)range.End.Character;
        if (startChar < 0 || endChar <= startChar || endChar > line.Length)
        {
            return ExtractVariableResult.Denied("选区范围无效，无法提取。");
        }

        var selected = line[startChar..endChar];
        var expression = selected.Trim();
        if (expression.Length == 0)
        {
            return ExtractVariableResult.Denied("选区为空，无法提取。");
        }

        if (expression.Contains("//", StringComparison.Ordinal) ||
            expression.Contains("/*", StringComparison.Ordinal) ||
            expression.Contains("*/", StringComparison.Ordinal))
        {
            return ExtractVariableResult.Denied("选区包含注释，无法保证提取后语义与注释位置不变。");
        }

        var match = SimpleAssignmentLine.Match(line);
        if (!match.Success)
        {
            return ExtractVariableResult.Denied("只能从简单赋值语句（标识符 <- 表达式）的右侧提取变量。");
        }

        var rhs = match.Groups["rhs"].Value.TrimEnd();
        if (!string.Equals(expression, rhs, StringComparison.Ordinal))
        {
            return ExtractVariableResult.Denied("选区必须是简单赋值语句右侧的完整表达式。");
        }

        var tokens = document.Tokens
            .Where(token => token.Line == range.Start.Line + 1)
            .ToList();
        foreach (var token in tokens)
        {
            var tokenStart = token.Column;
            var tokenEnd = token.Column + Math.Max(1, token.Value.Length);
            var overlaps = tokenStart < endChar && tokenEnd > startChar;
            if (!overlaps)
            {
                continue;
            }

            if (tokenStart < startChar || tokenEnd > endChar)
            {
                return ExtractVariableResult.Denied("选区切断了 token，无法安全提取。");
            }

            if (ForbiddenTokens.Contains(token.Type))
            {
                return ExtractVariableResult.Denied("选区包含声明、控制流或导入等语句片段，无法安全提取。");
            }
        }

        var variableName = ChooseName(document, match.Groups["name"].Value);
        var indent = match.Groups["indent"].Value;
        var usesCrLf = document.Text.Contains("\r\n", StringComparison.Ordinal);
        var newline = usesCrLf ? "\r\n" : "\n";
        var edits = new List<TextEdit>
        {
            new()
            {
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                    new Position(range.Start.Line, 0),
                    new Position(range.Start.Line, 0)),
                NewText = $"{indent}{variableName} <- {rhs}{newline}"
            },
            new()
            {
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                    new Position(range.Start.Line, startChar),
                    new Position(range.Start.Line, endChar)),
                NewText = variableName
            }
        };

        var documentUri = DocumentUri.From(document.Uri);
        var edit = new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [documentUri] = edits
            },
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier
                    {
                        Uri = documentUri,
                        Version = document.DocumentVersion
                    },
                    Edits = new TextEditContainer(edits)
                }))
        };

        return new ExtractVariableResult(true, null, variableName, edit);
    }

    private static string ChooseName(DocumentParseResult document, string lhsName)
    {
        var used = new HashSet<string>(StringComparer.Ordinal)
        {
            lhsName
        };
        if (document.Tokens != null)
        {
            foreach (var token in document.Tokens)
            {
                if (token.Type == LangTokenType.Identifier)
                {
                    used.Add(token.Value);
                }
            }
        }

        const string baseName = "extractedValue";
        if (!used.Contains(baseName))
        {
            return baseName;
        }

        for (var index = 2; index < 10_000; index++)
        {
            var candidate = $"{baseName}{index}";
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }

        return $"{baseName}_{Guid.NewGuid():N}"[..32];
    }
}
