using System.Text.RegularExpressions;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

public sealed record ExtractVariableResult(
    bool IsAllowed,
    bool IsApplicable,
    string? Reason = null,
    string? VariableName = null,
    WorkspaceEdit? Edit = null)
{
    public static ExtractVariableResult NotApplicable(string reason) => new(false, false, reason);

    public static ExtractVariableResult SafetyDenied(string reason) => new(false, true, reason);

    public static ExtractVariableResult Success(string variableName, WorkspaceEdit edit)
        => new(true, true, null, variableName, edit);
}

/// <summary>
/// 安全提取变量：仅放行单行简单赋值右侧的完整 token 表达式（不含控制流/声明/导入/注释/部分 token），
/// 并要求表达式无函数调用/赋值等副作用、所有引用可唯一解析、结果可版本化应用。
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
        LangTokenType.Defer, LangTokenType.Using, LangTokenType.At, LangTokenType.Assignment,
        LangTokenType.PlusPlus, LangTokenType.MinusMinus, LangTokenType.Arrow
    ];

    private static readonly HashSet<LangTokenType> SideEffectTokens =
    [
        LangTokenType.Assignment, LangTokenType.PlusPlus, LangTokenType.MinusMinus,
        LangTokenType.Await, LangTokenType.Yield, LangTokenType.Throw, LangTokenType.New,
        LangTokenType.At, LangTokenType.Arrow
    ];

    public static ExtractVariableResult Analyze(
        DocumentParseResult document,
        OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range,
        WorkspaceIndex? workspaceIndex = null)
    {
        if (document.Ast == null || document.Tokens == null)
        {
            return ExtractVariableResult.NotApplicable("文档存在解析错误，无法证明提取安全。");
        }

        if (range.Start.Line != range.End.Line)
        {
            return ExtractVariableResult.NotApplicable("只能提取同一行内的表达式。");
        }

        var lines = document.Text.Split('\n');
        if (range.Start.Line < 0 || range.Start.Line >= lines.Length)
        {
            return ExtractVariableResult.NotApplicable("选区行号无效。");
        }

        var line = lines[range.Start.Line].TrimEnd('\r');
        var startChar = (int)range.Start.Character;
        var endChar = (int)range.End.Character;
        if (startChar < 0 || endChar <= startChar || endChar > line.Length)
        {
            return ExtractVariableResult.NotApplicable("选区范围无效，无法提取。");
        }

        var selected = line[startChar..endChar];
        var expression = selected.Trim();
        if (expression.Length == 0)
        {
            return ExtractVariableResult.NotApplicable("选区为空，无法提取。");
        }

        if (SafeEditText.ContainsComment(expression))
        {
            return ExtractVariableResult.NotApplicable("选区包含注释，无法保证提取后语义与注释位置不变。");
        }

        var match = SimpleAssignmentLine.Match(line);
        if (!match.Success)
        {
            return ExtractVariableResult.NotApplicable("只能从简单赋值语句（标识符 <- 表达式）的右侧提取变量。");
        }

        var rhs = match.Groups["rhs"].Value.TrimEnd();
        if (!string.Equals(expression, rhs, StringComparison.Ordinal))
        {
            return ExtractVariableResult.NotApplicable("选区必须是简单赋值语句右侧的完整表达式。");
        }

        var lineTokens = document.Tokens
            .Where(token => token.Line == range.Start.Line + 1 && token.Type != LangTokenType.EndOfFile)
            .OrderBy(token => token.Column)
            .ToList();
        foreach (var token in lineTokens)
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
                // String/Char tokens 的 Value 不包含引号，按其真实源码宽度放宽边界检查。
                if (token.Type is not (LangTokenType.String or LangTokenType.Char) ||
                    tokenStart < startChar || tokenEnd > endChar + 2)
                {
                    return ExtractVariableResult.NotApplicable("选区切断了 token，无法安全提取。");
                }
            }

            if (ForbiddenTokens.Contains(token.Type))
            {
                return ExtractVariableResult.NotApplicable("选区包含声明、控制流或导入等语句片段，无法安全提取。");
            }
        }

        // 语义安全门禁：拒绝函数调用、赋值/递变等副作用表达式。
        for (var i = 0; i < lineTokens.Count; i++)
        {
            var token = lineTokens[i];
            var tokenStart = token.Column;
            var tokenEnd = token.Column + Math.Max(1, token.Value.Length);
            var overlaps = tokenStart < endChar && tokenEnd > startChar;
            if (!overlaps)
            {
                continue;
            }

            if (SideEffectTokens.Contains(token.Type))
            {
                return ExtractVariableResult.SafetyDenied(
                    "选区包含赋值、递变、await 或其他可能产生副作用的运算，无法证明只读。");
            }

            if (token.Type == LangTokenType.New)
            {
                return ExtractVariableResult.SafetyDenied(
                    "选区包含对象创建表达式，可能产生副作用，无法证明只读。");
            }

            if (token.Type == LangTokenType.LeftParen && i > 0)
            {
                var previous = lineTokens[i - 1];
                if (previous.Type is LangTokenType.Identifier or LangTokenType.RightParen
                    or LangTokenType.RightBracket or LangTokenType.QuestionDot)
                {
                    return ExtractVariableResult.SafetyDenied(
                        "选区包含函数或方法调用，可能产生副作用，无法证明只读。");
                }
            }
        }

        // 语义安全门禁：选区内所有标识符必须能唯一解析（跳过成员名与命名/字典键）。
        if (document.RootScope != null)
        {
            var resolver = BindingResolver.ForDocument(document, workspaceIndex);
            var currentFile = resolver.FindFileByUri(document.Uri);
            if (currentFile == null)
            {
                return ExtractVariableResult.SafetyDenied("无法定位当前文档的文件绑定，无法证明提取安全。");
            }

            for (var i = 0; i < lineTokens.Count; i++)
            {
                var token = lineTokens[i];
                if (token.Type != LangTokenType.Identifier)
                {
                    continue;
                }

                var tokenStart = token.Column;
                var tokenEnd = token.Column + token.Value.Length;
                if (tokenStart < startChar || tokenEnd > endChar)
                {
                    continue;
                }

                if (i > 0 && lineTokens[i - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
                {
                    continue;
                }

                if (IsKeyToken(lineTokens, i))
                {
                    continue;
                }

                var binding = resolver.ResolveAt(currentFile, token.Line - 1, token.Column);
                if (binding == null)
                {
                    return ExtractVariableResult.SafetyDenied(
                        $"标识符 '{token.Value}' 无法解析绑定，无法证明提取后引用不变。");
                }

                if (binding.IsSpeculative)
                {
                    return ExtractVariableResult.SafetyDenied(
                        $"标识符 '{token.Value}' 只有推测绑定，无法证明提取后引用不变。");
                }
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

        return ExtractVariableResult.Success(variableName, edit);
    }

    private static bool IsKeyToken(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon)
        {
            return false;
        }

        if (index == 0)
        {
            return true;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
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
