using System.Text.RegularExpressions;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public sealed record InlineVariableResult(
    bool IsAllowed,
    bool IsApplicable,
    string? Reason = null,
    string? VariableName = null,
    WorkspaceEdit? Edit = null)
{
    public static InlineVariableResult NotCandidate() => new(false, false);

    public static InlineVariableResult Refused(string variableName, string reason)
        => new(false, true, reason, variableName);

    public static InlineVariableResult Success(string variableName, WorkspaceEdit edit)
        => new(true, true, null, variableName, edit);
}

/// <summary>
/// 首版内联变量：仅处理局部变量的纯标量字面量初始化，且变量恰好被读取一次、无重新赋值、
/// 无闭包捕获、无相邻注释歧义；不内联任意表达式，也不修改文件（只返回版本化编辑）。
/// </summary>
public static class InlineVariableAnalyzer
{
    private static readonly Regex SimpleDeclarationLine = new(
        @"^(?<indent>[ \t]*)(?<name>[A-Za-z_][A-Za-z0-9_]*)[ \t]*<-[ \t]*(?<rhs>.+?)[ \t]*$",
        RegexOptions.Compiled);

    public static InlineVariableResult Analyze(
        DocumentParseResult document,
        Range range,
        WorkspaceIndex? workspaceIndex = null)
    {
        if (range.Start.Line != range.End.Line)
        {
            return InlineVariableResult.NotCandidate();
        }

        if (document.Ast == null || document.Tokens == null || document.TokenIndex == null ||
            document.RootScope == null)
        {
            return InlineVariableResult.NotCandidate();
        }

        var lspLine = range.Start.Line;
        var startChar = range.Start.Character;
        var endChar = range.End.Character;
        if (lspLine < 0 || startChar < 0 || endChar < startChar)
        {
            return InlineVariableResult.NotCandidate();
        }

        (LangToken Token, int Index)? tokenMatch;
        if (startChar == endChar)
        {
            tokenMatch = document.TokenIndex.FindTokenAtPosition(lspLine, startChar);
        }
        else
        {
            var first = document.TokenIndex.FindTokenAtPosition(lspLine, startChar);
            if (first == null)
            {
                return InlineVariableResult.NotCandidate();
            }

            var token = first.Value.Token;
            if (token.Column != startChar || token.Column + token.Value.Length != endChar)
            {
                return InlineVariableResult.NotCandidate();
            }

            tokenMatch = first;
        }

        if (tokenMatch == null)
        {
            return InlineVariableResult.NotCandidate();
        }

        var targetToken = tokenMatch.Value.Token;
        if (targetToken.Type != LangTokenType.Identifier)
        {
            return InlineVariableResult.NotCandidate();
        }

        var cursorColumn = Math.Clamp(startChar, targetToken.Column, Math.Max(targetToken.Column, targetToken.Column + targetToken.Value.Length - 1));
        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);
        if (currentFile == null)
        {
            return InlineVariableResult.NotCandidate();
        }

        var binding = resolver.ResolveAt(currentFile, lspLine, cursorColumn);
        if (binding == null || binding.Symbol == null)
        {
            return InlineVariableResult.NotCandidate();
        }

        var symbol = binding.Symbol;
        if (symbol.Kind == SymbolKind.Parameter)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "不支持内联参数；首版只支持带纯字面量初始化的局部变量。");
        }

        if (symbol.Kind != SymbolKind.Variable)
        {
            return InlineVariableResult.NotCandidate();
        }

        if (binding.Kind != BindingKind.Local || symbol.IsTopLevel)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "只能内联当前函数或块作用域内的局部变量，顶层变量可能被其他模块引用。");
        }

        if (binding.IsSpeculative)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                $"变量 '{symbol.Name}' 的绑定是推测结果，无法证明内联后引用不变。");
        }

        var declLine = symbol.Location.Line;
        var declColumn = symbol.Location.Column;
        var lines = SafeEditText.SplitLinesWithoutCr(document.Text);
        if (declLine < 0 || declLine >= lines.Length)
        {
            return InlineVariableResult.Refused(symbol.Name, "变量声明位置无效，无法安全内联。");
        }

        var declarationLine = lines[declLine];
        if (SafeEditText.ContainsComment(declarationLine))
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "变量声明行包含注释，无法保证移除声明后注释归属不变。");
        }

        if ((declLine > 0 && SafeEditText.IsCommentOnlyLine(lines[declLine - 1])) ||
            (declLine + 1 < lines.Length && SafeEditText.IsCommentOnlyLine(lines[declLine + 1])))
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "变量声明相邻行包含注释，注释可能属于该声明，无法安全移除。");
        }

        var declarationMatch = SimpleDeclarationLine.Match(declarationLine);
        if (!declarationMatch.Success ||
            !string.Equals(declarationMatch.Groups["name"].Value, symbol.Name, StringComparison.Ordinal) ||
            declarationMatch.Groups["indent"].Value.Length != declColumn)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "变量初始化不是独立的单行字面量赋值（例如多变量声明、解构或多行表达式），无法安全内联。");
        }

        var rhs = declarationMatch.Groups["rhs"].Value.Trim();
        if (!IsPureLiteral(rhs))
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "初始化表达式不是纯标量字面量（数字/字符串/字符/布尔/null），首版不支持内联可能产生副作用的表达式。");
        }

        // 检查变量所有出现位置，必须恰好一次读取且不存在写入/重新赋值/闭包捕获/无法解析的同名引用。
        var targetLocation = symbol.Location;
        var declarationSeen = false;
        var reads = new List<SourceLocation>();
        for (var i = 0; i < document.Tokens.Count; i++)
        {
            var token = document.Tokens[i];
            if (token.Type != LangTokenType.Identifier ||
                !string.Equals(token.Value, symbol.Name, StringComparison.Ordinal))
            {
                continue;
            }

            var line = token.Line - 1;
            var column = token.Column;
            LangToken? previousToken = i > 0 ? document.Tokens[i - 1] : null;
            LangToken? nextToken = i + 1 < document.Tokens.Count ? document.Tokens[i + 1] : null;

            if (IsKeyToken(document.Tokens, i))
            {
                continue;
            }

            var tokenBinding = resolver.ResolveToken(currentFile, i);
            if (tokenBinding == null)
            {
                if (previousToken is { Type: LangTokenType.Dot or LangTokenType.QuestionDot })
                {
                    // 动态成员访问中的同名成员不是局部变量引用。
                    continue;
                }

                if (line == targetLocation.Line && column == targetLocation.Column)
                {
                    return InlineVariableResult.Refused(
                        symbol.Name,
                        $"无法解析变量 '{symbol.Name}' 的声明绑定，无法证明内联安全。");
                }

                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"存在无法解析的同名标识符 '{symbol.Name}'，无法确认引用集合。");
            }

            if (tokenBinding.IsSpeculative)
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 的引用存在推测绑定，无法证明引用集合完整。");
            }

            if (!SymbolFinder.IsSameSymbol(tokenBinding.Symbol, symbol))
            {
                continue;
            }

            if (line == targetLocation.Line && column == targetLocation.Column)
            {
                declarationSeen = true;
                continue;
            }

            if (nextToken is { Type: LangTokenType.Assignment or LangTokenType.PlusPlus or LangTokenType.MinusMinus })
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 被重新赋值或递变，并非只读的单次使用变量。");
            }

            if (nextToken is { Type: LangTokenType.Dot or LangTokenType.QuestionDot or LangTokenType.LeftBracket or LangTokenType.LeftParen })
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 被用于成员/索引访问或调用，内联纯字面量可能改变求值形态。");
            }

            if (previousToken is { Type: LangTokenType.For or LangTokenType.Catch or LangTokenType.Using or LangTokenType.In })
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 出现在绑定/迭代目标位置，无法证明内联安全。");
            }

            if (line == declLine)
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    "变量在同一行被额外使用，无法安全移除声明行。");
            }

            reads.Add(new SourceLocation
            {
                Uri = document.Uri,
                Line = line,
                Column = column,
                EndLine = line,
                EndColumn = column + token.Value.Length
            });
        }

        if (!declarationSeen)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "未找到变量声明位置，无法证明内联后删除的声明完整。");
        }

        if (reads.Count == 0)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                "变量没有被读取；首版不内联未使用变量（会删除声明并改变代码结构）。");
        }

        if (reads.Count > 1)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                $"变量被读取 {reads.Count} 次，首版只支持恰好一次读取的局部变量。");
        }

        var read = reads[0];
        var declScope = document.RootScope.FindInnermostScope(declLine, declColumn);
        var readScope = document.RootScope.FindInnermostScope(read.Line, read.Column);
        if (declScope == null || readScope == null)
        {
            return InlineVariableResult.Refused(symbol.Name, "无法确定变量作用域，无法证明内联安全。");
        }

        var scopeCursor = readScope;
        while (scopeCursor != null && !ReferenceEquals(scopeCursor, declScope))
        {
            if (scopeCursor.Kind == ScopeKind.Lambda)
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 被闭包/lambda 捕获，首版不支持内联闭包捕获变量。");
            }

            if (scopeCursor.Kind is ScopeKind.Function or ScopeKind.Method &&
                (declScope.OwnerSymbol == null ||
                 !ReferenceEquals(scopeCursor.OwnerSymbol, declScope.OwnerSymbol)))
            {
                return InlineVariableResult.Refused(
                    symbol.Name,
                    $"变量 '{symbol.Name}' 被嵌套函数捕获，首版不支持跨函数内联。");
            }

            scopeCursor = scopeCursor.Parent;
        }

        if (scopeCursor == null)
        {
            return InlineVariableResult.Refused(
                symbol.Name,
                $"变量 '{symbol.Name}' 的读取位置不在声明作用域内，无法证明内联安全。");
        }

        var deleteRange = BuildDeleteLineRange(document.Text, declLine, lines);
        var edits = new List<TextEdit>
        {
            new()
            {
                Range = deleteRange,
                NewText = string.Empty
            },
            new()
            {
                Range = new Range(
                    new Position(read.Line, read.Column),
                    new Position(read.EndLine, read.EndColumn)),
                NewText = rhs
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

        return InlineVariableResult.Success(symbol.Name, edit);
    }

    private static Range BuildDeleteLineRange(string text, int line, string[] lines)
    {
        _ = text;
        if (line + 1 < lines.Length)
        {
            return new Range(new Position(line, 0), new Position(line + 1, 0));
        }

        return new Range(new Position(line, 0), new Position(line, lines[line].Length));
    }

    private static bool IsPureLiteral(string rhs)
    {
        if (string.IsNullOrWhiteSpace(rhs) || SafeEditText.ContainsComment(rhs))
        {
            return false;
        }

        List<LangToken> tokens;
        try
        {
            tokens = [.. LangTokenizer.Tokenize(rhs).Where(token => token.Type is not LangTokenType.EndOfFile and not LangTokenType.DocComment)];
        }
        catch (Exception caughtException) when (caughtException is Error.Old8Exception or ArgumentException)
        {
            return false;
        }

        if (tokens.Count == 1)
        {
            return tokens[0].Type is LangTokenType.Number or LangTokenType.String or LangTokenType.Char
                or LangTokenType.Null or LangTokenType.True or LangTokenType.False;
        }

        return tokens.Count == 2 &&
               tokens[0].Type is LangTokenType.Minus or LangTokenType.Plus &&
               tokens[1].Type == LangTokenType.Number;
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
}
