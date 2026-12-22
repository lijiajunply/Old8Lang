using System.Text.RegularExpressions;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>为补全构造不会进入文档缓存或工作区索引的临时作用域。</summary>
internal static class CompletionRecovery
{
    private static readonly Regex DanglingDotPattern = new(
        @"(?<![0-9.])(?<question>\??)\.(?=\s*(?:\r?\n|$|[)\]}]))",
        RegexOptions.Compiled);

    private static readonly Regex BareMemberStatementPattern = new(
        @"^[ \t]*[\p{L}_][\p{L}\p{Nd}_]*(?:(?:\?\.|\.)[\p{L}_][\p{L}\p{Nd}_]*)+[ \t]*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static DocumentParseResult? TryCloseCurrentLineCalls(
        DocumentParseResult source, Position position, CancellationToken cancellationToken)
    {
        if (source.Tokens is null) return null;
        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var next = source.Text.IndexOf('\n', lineStart);
            if (next < 0) return null;
            lineStart = next + 1;
        }

        var lineEnd = source.Text.IndexOf('\n', lineStart);
        if (lineEnd < 0) lineEnd = source.Text.Length;
        if (lineEnd > lineStart && source.Text[lineEnd - 1] == '\r') lineEnd--;
        var caret = lineStart + position.Character;
        if (caret < lineStart || caret > lineEnd) return null;

        // 只修复本行未闭合的括号；其他错误保守放弃。
        var balance = 0;
        foreach (var token in source.Tokens)
        {
            if (token.Line != position.Line + 1) continue;
            if (token.Type == LangTokenType.LeftParen) balance++;
            else if (token.Type == LangTokenType.RightParen) balance--;
            if (balance < 0) return null;
        }
        if (balance > 16) return null;

        var missingBraces = CountMissingClosingBraces(source.Tokens);
        var braceSuffix = missingBraces > 0
            ? (source.Text.EndsWith('\n') ? "" : "\n") + new string('}', missingBraces)
            : "";

        var lineText = source.Text[lineStart..lineEnd];
        var dotRepair = TryRepairIncompleteMemberAccessInLine(source.Text, lineStart, caret, lineEnd);
        var candidates = new List<string>();
        void AddCandidate(string? candidateLine)
        {
            if (candidateLine is null) return;
            var repairedLine = balance > 0
                ? candidateLine + new string(')', balance)
                : candidateLine;
            var candidate = source.Text[..lineStart] + repairedLine + source.Text[lineEnd..] + braceSuffix;
            candidate = DanglingDotPattern.Replace(
                candidate,
                match => $"{match.Groups["question"].Value}.__old8_complete__()");
            candidate = BareMemberStatementPattern.Replace(
                candidate,
                match => $"{match.Value.TrimEnd()}()");
            if (!candidates.Contains(candidate, StringComparer.Ordinal))
            {
                candidates.Add(candidate);
            }
        }

        if (dotRepair is not null)
        {
            AddCandidate(dotRepair);
        }

        AddCandidate(lineText);
        // 独立输入到一半的标识符会被语法分析器视为非法表达式语句；临时补成调用以恢复当前作用域。
        if (IsSingleIdentifierLine(source.Tokens, position.Line + 1, lineText))
        {
            AddCandidate(lineText.TrimEnd() + "()");
        }

        if (NeedsExpressionPlaceholder(lineText))
        {
            var needsSpace = lineText.Length > 0 &&
                             !char.IsWhiteSpace(lineText[^1]) &&
                             !lineText.EndsWith('(') &&
                             !lineText.EndsWith('[');
            AddCandidate(lineText + (needsSpace ? " " : "") + "__old8_complete__");
        }

        // 若当前行修复仍失败，再尝试只补齐未闭合块（最多两次额外解析尝试）。
        if (missingBraces > 0)
        {
            var onlyBraces = DanglingDotPattern.Replace(
                source.Text,
                match => $"{match.Groups["question"].Value}.__old8_complete__()");
            onlyBraces = BareMemberStatementPattern.Replace(
                onlyBraces,
                match => $"{match.Value.TrimEnd()}()");
            onlyBraces = onlyBraces + braceSuffix;
            if (!candidates.Contains(onlyBraces, StringComparer.Ordinal))
            {
                candidates.Add(onlyBraces);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        foreach (var repairedText in candidates.Take(2))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var (repairedTokens, repairedHeaderTokens) = StaticSemanticFrontend.Tokenize(repairedText);
                cancellationToken.ThrowIfCancellationRequested();
                var ast = StaticSemanticFrontend.ParseOrThrow(
                    repairedTokens, repairedHeaderTokens, repairedText, source.Uri, null).Ast!;
                var builder = new SymbolTableBuilder(source.Uri, repairedTokens);
                var scope = builder.BuildWithScope(ast);
                cancellationToken.ThrowIfCancellationRequested();
                return new DocumentParseResult
                {
                    Uri = source.Uri,
                    Text = source.Text,
                    Version = source.Version,
                    DocumentVersion = source.DocumentVersion,
                    Tokens = source.Tokens,
                    Ast = ast,
                    RootScope = scope,
                    SymbolTable = scope.Symbols,
                    Diagnostics = source.Diagnostics
                };
            }
            catch (Old8Exception)
            {
                // 尝试下一种保守修复。
            }
        }

        return null;
    }

    private static int CountMissingClosingBraces(List<LangToken> tokens)
    {
        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Type == LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (token.Type == LangTokenType.RightBrace)
            {
                if (depth == 0) return 0;
                depth--;
            }
        }

        return depth is > 0 and <= 8 ? depth : 0;
    }

    private static bool IsSingleIdentifierLine(List<LangToken> tokens, int lineNumber, string lineText)
    {
        var trimmed = lineText.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        LangToken? only = null;
        foreach (var token in tokens)
        {
            if (token.Line != lineNumber) continue;
            if (only is not null) return false;
            only = token;
        }

        return only is { Type: LangTokenType.Identifier } &&
               string.Equals(only.Value.Value, trimmed, StringComparison.Ordinal);
    }

    private static bool NeedsExpressionPlaceholder(string lineText)
    {
        var trimmed = lineText.TrimEnd();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.EndsWith("<-", StringComparison.Ordinal) ||
            trimmed.EndsWith("->", StringComparison.Ordinal) ||
            trimmed.EndsWith("=>", StringComparison.Ordinal) ||
            trimmed.EndsWith('=') ||
            trimmed.EndsWith('+') ||
            trimmed.EndsWith('-') ||
            trimmed.EndsWith('*') ||
            trimmed.EndsWith('/') ||
            trimmed.EndsWith('%') ||
            trimmed.EndsWith('&') ||
            trimmed.EndsWith('|') ||
            trimmed.EndsWith(',') ||
            trimmed.EndsWith('(') ||
            trimmed.EndsWith('[') ||
            trimmed.EndsWith('?'))
        {
            return true;
        }

        return trimmed.EndsWith("return", StringComparison.Ordinal) ||
               trimmed.EndsWith("throw", StringComparison.Ordinal) ||
               trimmed.EndsWith("case", StringComparison.Ordinal);
    }

    /// <summary>
    /// 光标处是未完成的成员访问点号（如 <c>obj.</c>、<c>obj.prefix</c>、<c>obj?.</c>）时，
    /// 把点号及其后未完成成员前缀替换为临时成员调用，使后续表达式（如 <c>a. + b</c>）仍能通过解析。
    /// </summary>
    private static string? TryRepairIncompleteMemberAccessInLine(
        string text,
        int lineStart,
        int caret,
        int lineEnd)
    {
        var prefixStart = caret;
        while (prefixStart > lineStart && IsIdentifierPart(text[prefixStart - 1]))
        {
            prefixStart--;
        }

        var dot = prefixStart - 1;
        while (dot >= lineStart && text[dot] is ' ' or '\t')
        {
            dot--;
        }

        if (dot < lineStart || text[dot] != '.')
        {
            return null;
        }

        // 可选访问 ?. 也视为成员访问点号。
        var dotStart = dot > lineStart && text[dot - 1] == '?' ? dot - 1 : dot;

        // 数字小数点不是成员访问。
        if (dot > lineStart && char.IsDigit(text[dot - 1]))
        {
            var digitStart = dot - 1;
            while (digitStart > lineStart && (char.IsDigit(text[digitStart - 1]) || text[digitStart - 1] == '_'))
            {
                digitStart--;
            }

            if (digitStart == lineStart || !IsIdentifierPart(text[digitStart - 1]))
            {
                return null;
            }
        }

        var memberEnd = caret;
        while (memberEnd < lineEnd && IsIdentifierPart(text[memberEnd]))
        {
            memberEnd++;
        }

        var lineText = text[lineStart..lineEnd];
        var relativeDot = dotStart - lineStart;
        var relativeMemberEnd = memberEnd - lineStart;
        return lineText[..relativeDot] + ".__old8_complete__()" + lineText[relativeMemberEnd..];
    }

    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';

    /// <summary>
    /// 当前版本解析失败时，基于同一文档最近一次有效解析快照恢复可证明仍可见的绑定。
    /// 仅当整个改动区间可映射、声明文本与包含它的块深度未变化且未出现新遮蔽时保留；
    /// 返回 null 表示没有可用快照或映射不可靠（调用方再走保守 token 回退）。
    /// </summary>
    public static IReadOnlyList<SymbolInfo>? TryCollectRecentValidSymbols(
        DocumentParseResult document,
        Position position,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var previous = document.LastValidSnapshot;
        if (previous is null ||
            previous.Ast is null ||
            previous.SymbolTable is null ||
            previous.RootScope is null ||
            previous.Tokens is null ||
            string.IsNullOrEmpty(previous.Text) ||
            document.Tokens is null)
        {
            return null;
        }

        var currentOffset = OffsetOfPosition(document.Text, position);
        if (currentOffset < 0)
        {
            return null;
        }

        var mapping = BuildMapping(previous.Text, document.Text);
        if (mapping is null)
        {
            return null;
        }

        var previousOffset = mapping.MapCurrentToPrevious(currentOffset);
        if (previousOffset is null)
        {
            return null;
        }

        var previousPosition = CompletionRecoveryHeuristics.PositionFromOffset(previous.Text, previousOffset.Value);
        var previousLineStarts = CompletionRecoveryHeuristics.BuildLineStarts(previous.Text);
        var currentLineStarts = CompletionRecoveryHeuristics.BuildLineStarts(document.Text);
        var previousScope = new ScopeAnalyzer(
            previous.Ast,
            previousPosition,
            previous.SymbolTable,
            previous.Uri,
            previous.RootScope,
            null,
            []);
        var previousSymbols = previousScope.GetVisibleSymbols();
        var currentLocals = CompletionRecoveryHeuristics.TryCollectConservativeLocals(document, position, cancellationToken);
        var currentLocalOffsets = new List<(string Name, int Offset)>();
        foreach (var local in currentLocals)
        {
            var offset = CompletionRecoveryHeuristics.OffsetOfLocation(document.Text, currentLineStarts, local.Location);
            if (offset >= 0)
            {
                currentLocalOffsets.Add((local.Name, offset));
            }
        }

        var previousCursorDepth = CompletionRecoveryHeuristics.BraceDepthAt(previous.Tokens, previousLineStarts, previousOffset.Value);
        var currentCursorDepth = CompletionRecoveryHeuristics.BraceDepthAt(document.Tokens, currentLineStarts, currentOffset);
        var result = new List<SymbolInfo>();
        foreach (var symbol in previousSymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(symbol.Name))
            {
                continue;
            }

            var declarationPrevious = CompletionRecoveryHeuristics.OffsetOfLocation(previous.Text, previousLineStarts, symbol.Location);
            if (declarationPrevious < 0)
            {
                continue;
            }

            var declarationCurrent = mapping.MapPreviousToCurrent(declarationPrevious);
            if (declarationCurrent is null ||
                declarationCurrent.Value < 0 ||
                declarationCurrent.Value >= document.Text.Length ||
                !CompletionRecoveryHeuristics.NameStartsAt(document.Text, declarationCurrent.Value, symbol.Name))
            {
                continue;
            }

            if (symbol.Kind is SymbolKind.Variable or SymbolKind.Parameter &&
                declarationCurrent.Value > currentOffset)
            {
                continue;
            }

            if (!CompletionRecoveryHeuristics.DeclarationLineUnchanged(
                    previous.Text,
                    document.Text,
                    previousLineStarts,
                    currentLineStarts,
                    declarationPrevious,
                    declarationCurrent.Value))
            {
                continue;
            }

            var previousDeclarationDepth = CompletionRecoveryHeuristics.BraceDepthAt(previous.Tokens, previousLineStarts, declarationPrevious);
            var currentDeclarationDepth = CompletionRecoveryHeuristics.BraceDepthAt(
                document.Tokens,
                currentLineStarts,
                declarationCurrent.Value);
            if (currentCursorDepth - currentDeclarationDepth != previousCursorDepth - previousDeclarationDepth ||
                currentCursorDepth < currentDeclarationDepth)
            {
                continue;
            }

            if (currentLocalOffsets.Any(local =>
                    string.Equals(local.Name, symbol.Name, StringComparison.Ordinal) &&
                    local.Offset != declarationCurrent.Value))
            {
                continue;
            }

            result.Add(symbol);
        }

        var names = new HashSet<string>(result.Select(symbol => symbol.Name), StringComparer.Ordinal);
        foreach (var local in currentLocals)
        {
            if (names.Add(local.Name))
            {
                result.Add(local);
            }
        }

        return result;
    }

    private sealed record TextMapping(int PrefixLength, int SuffixLength, int PreviousLength, int CurrentLength)
    {
        public int? MapCurrentToPrevious(int offset)
        {
            if (CurrentLength == PreviousLength && PrefixLength == CurrentLength)
            {
                return offset;
            }

            if (offset < PrefixLength)
            {
                return offset;
            }

            var suffixStartCurrent = CurrentLength - SuffixLength;
            if (offset >= suffixStartCurrent)
            {
                var delta = offset - suffixStartCurrent;
                return PreviousLength - SuffixLength + delta;
            }

            return null;
        }

        public int? MapPreviousToCurrent(int offset)
        {
            if (CurrentLength == PreviousLength && PrefixLength == CurrentLength)
            {
                return offset;
            }

            if (offset < PrefixLength)
            {
                return offset;
            }

            var suffixStartPrevious = PreviousLength - SuffixLength;
            if (offset >= suffixStartPrevious)
            {
                var delta = offset - suffixStartPrevious;
                return CurrentLength - SuffixLength + delta;
            }

            return null;
        }
    }

    private static TextMapping BuildMapping(string previousText, string currentText)
    {
        if (string.Equals(previousText, currentText, StringComparison.Ordinal))
        {
            return new TextMapping(previousText.Length, 0, previousText.Length, currentText.Length);
        }

        var maxPrefix = Math.Min(previousText.Length, currentText.Length);
        var prefix = 0;
        while (prefix < maxPrefix && previousText[prefix] == currentText[prefix])
        {
            prefix++;
        }

        var maxSuffix = Math.Min(previousText.Length - prefix, currentText.Length - prefix);
        var suffix = 0;
        while (suffix < maxSuffix &&
               previousText[previousText.Length - 1 - suffix] == currentText[currentText.Length - 1 - suffix])
        {
            suffix++;
        }

        return new TextMapping(prefix, suffix, previousText.Length, currentText.Length);
    }

    private static int OffsetOfPosition(string text, Position position)
    {
        if (position.Line < 0 || position.Character < 0)
        {
            return -1;
        }

        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var newline = text.IndexOf('\n', lineStart);
            if (newline < 0)
            {
                return -1;
            }

            lineStart = newline + 1;
        }

        var lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        if (lineEnd > lineStart && text[lineEnd - 1] == '\r')
        {
            lineEnd--;
        }

        return lineStart + Math.Min(position.Character, lineEnd - lineStart);
    }
}

