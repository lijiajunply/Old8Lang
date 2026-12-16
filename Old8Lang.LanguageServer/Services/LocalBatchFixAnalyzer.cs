using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

public sealed record LocalBatchFixResult(
    bool IsAllowed,
    bool IsApplicable,
    string? Reason = null,
    WorkspaceEdit? Edit = null,
    int FixCount = 0)
{
    public static LocalBatchFixResult NotApplicable() => new(false, false);

    public static LocalBatchFixResult Refused(string reason) => new(false, true, reason);

    public static LocalBatchFixResult Success(WorkspaceEdit edit, int fixCount) => new(true, true, null, edit, fixCount);
}

/// <summary>
/// 当前文件的本地安全批量修复：只包含大小写唯一更正与唯一来源自动导入，
/// 不生成占位定义；任一候选歧义、无法生成导入或编辑相互冲突时整组拒绝，零写入。
/// </summary>
public static class LocalBatchFixAnalyzer
{
    private sealed record AutoImportCandidate(
        IndexedFile TargetFile,
        SymbolInfo Symbol,
        string? ModuleSpecifier);

    private sealed record NewImportInsertion(
        Position Position,
        string NewText);

    public static LocalBatchFixResult Analyze(DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (document.Ast == null || document.Tokens == null || document.TokenIndex == null)
        {
            return LocalBatchFixResult.Refused("文档存在解析错误，无法证明批量修复安全。");
        }

        if (document.RootScope == null)
        {
            return LocalBatchFixResult.NotApplicable();
        }

        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);

        var diagnostics = document.Diagnostics
            .Where(diagnostic => diagnostic.Code is DiagnosticCodes.UndefinedSymbol or DiagnosticCodes.SpeculativeBinding)
            .OrderBy(diagnostic => diagnostic.Line)
            .ThenBy(diagnostic => diagnostic.Column)
            .ToList();
        if (diagnostics.Count == 0)
        {
            return LocalBatchFixResult.NotApplicable();
        }

        var replacementEdits = new Dictionary<(int Line, int Column, int EndLine, int EndColumn), string>();
        var insertions = new Dictionary<(int Line, int Column), string>();
        var seenDiagnosticLocations = new HashSet<(int Line, int Column)>();
        var fixCount = 0;
        var eol = SafeEditText.DetectLineEnding(document.Text);

        foreach (var diagnostic in diagnostics)
        {
            var lspLine = Math.Max(0, diagnostic.Line - 1);
            var column = diagnostic.Column;
            var tokenIndex = document.TokenIndex.FindTokenIndexAtExactStart(lspLine, column);
            if (tokenIndex < 0 || tokenIndex >= document.Tokens.Count)
            {
                continue;
            }

            var token = document.Tokens[tokenIndex];
            if (token.Type != LangTokenType.Identifier ||
                token.Line - 1 != lspLine ||
                token.Column != column)
            {
                continue;
            }

            if (tokenIndex > 0 &&
                document.Tokens[tokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
            {
                // 成员访问缺失不是安全可批量补全的符号。
                continue;
            }

            if (!seenDiagnosticLocations.Add((lspLine, column)))
            {
                continue;
            }

            var symbolName = token.Value;

            // 1. 大小写唯一更正（与快速修复同源：仅在可见符号大小写不敏感匹配唯一时成立）。
            var matches = document.RootScope.GetVisibleSymbols(lspLine, column)
                .Where(symbol => string.Equals(symbol.Name, symbolName, StringComparison.OrdinalIgnoreCase))
                .Select(symbol => symbol.Name)
                .Distinct(StringComparer.Ordinal)
                .Take(2)
                .ToList();
            if (matches.Count == 1 && !string.Equals(matches[0], symbolName, StringComparison.Ordinal))
            {
                replacementEdits[(lspLine, column, lspLine, column + symbolName.Length)] = matches[0];
                fixCount++;
                continue;
            }

            // 2. 唯一来源自动导入；不生成占位变量/函数。
            if (currentFile == null)
            {
                continue;
            }

            var binding = resolver.ResolveAt(currentFile, lspLine, column);
            if (binding != null && !binding.IsSpeculative)
            {
                continue;
            }

            var candidates = CollectCandidates(resolver, currentFile, symbolName);
            if (candidates.Count > 1)
            {
                return LocalBatchFixResult.Refused(
                    $"符号 '{symbolName}' 存在多个不同的导入来源，无法自动批量选择。");
            }

            if (candidates.Count == 0)
            {
                continue;
            }

            var candidate = candidates[0];
            var reference = new SourceLocation
            {
                Uri = document.Uri,
                Line = lspLine,
                Column = column,
                EndLine = lspLine,
                EndColumn = column + symbolName.Length
            };

            var existingAliasPlan = AutoImportPlanner.PlanExistingAlias(
                resolver, currentFile, candidate.TargetFile, symbolName, reference);
            if (existingAliasPlan != null)
            {
                if (!existingAliasPlan.AddsImport)
                {
                    AddReplacement(
                        replacementEdits,
                        lspLine,
                        column,
                        lspLine,
                        column + symbolName.Length,
                        existingAliasPlan.Edit.NewText ?? symbolName);
                    fixCount++;
                    continue;
                }
            }

            var newImportPlan = AutoImportPlanner.PlanNewImport(
                document,
                currentFile,
                candidate.TargetFile,
                symbolName,
                candidate.ModuleSpecifier);
            if (newImportPlan == null)
            {
                return LocalBatchFixResult.Refused(
                    $"符号 '{symbolName}' 的来源模块无法生成安全的导入路径。");
            }

            var insertionLine = newImportPlan.Edit.Range.Start.Line;
            var insertionColumn = newImportPlan.Edit.Range.Start.Character;
            var newText = newImportPlan.Edit.NewText ?? string.Empty;
            var key = (insertionLine, insertionColumn);
            if (insertions.TryGetValue(key, out var existingText))
            {
                if (newText.StartsWith(eol, StringComparison.Ordinal))
                {
                    newText = newText[eol.Length..];
                }

                insertions[key] = existingText + newText;
            }
            else
            {
                insertions[key] = newText;
            }

            fixCount++;
        }

        if (fixCount == 0)
        {
            return LocalBatchFixResult.NotApplicable();
        }

        var edits = replacementEdits
            .Select(pair => new TextEdit
            {
                Range = new Range(
                    new Position(pair.Key.Line, pair.Key.Column),
                    new Position(pair.Key.EndLine, pair.Key.EndColumn)),
                NewText = pair.Value
            })
            .Concat(insertions.Select(pair => new TextEdit
            {
                Range = new Range(
                    new Position(pair.Key.Line, pair.Key.Column),
                    new Position(pair.Key.Line, pair.Key.Column)),
                NewText = pair.Value
            }))
            .OrderBy(edit => edit.Range.Start.Line)
            .ThenBy(edit => edit.Range.Start.Character)
            .ThenBy(edit => edit.Range.End.Line)
            .ThenBy(edit => edit.Range.End.Character)
            .ToList();

        for (var i = 1; i < edits.Count; i++)
        {
            if (EditsOverlap(edits[i - 1], edits[i]))
            {
                return LocalBatchFixResult.Refused("批量修复的编辑范围相互冲突，已取消整组写入。");
            }
        }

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

        return LocalBatchFixResult.Success(edit, fixCount);
    }

    private static void AddReplacement(
        Dictionary<(int Line, int Column, int EndLine, int EndColumn), string> replacements,
        int startLine,
        int startColumn,
        int endLine,
        int endColumn,
        string newText)
    {
        var key = (startLine, startColumn, endLine, endColumn);
        if (!replacements.ContainsKey(key))
        {
            replacements[key] = newText;
        }
    }

    private static List<AutoImportCandidate> CollectCandidates(
        BindingResolver resolver,
        IndexedFile currentFile,
        string symbolName)
    {
        var candidates = new List<AutoImportCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (_, entries) in resolver.GetExportCandidates(currentFile, symbolName)
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (entries.Count == 0)
            {
                continue;
            }

            var entry = entries[0];
            var identity = $"{entry.File.Uri}|{entry.Symbol.Location.Line}:{entry.Symbol.Location.Column}";
            if (seen.Add(identity))
            {
                candidates.Add(new AutoImportCandidate(entry.File, entry.Symbol, null));
            }
        }

        foreach (var (moduleSpecifier, targetFile, symbol) in resolver.GetPackageExportCandidates(currentFile, symbolName))
        {
            var identity = $"{targetFile.Uri}|{symbol.Location.Line}:{symbol.Location.Column}";
            if (seen.Add(identity))
            {
                candidates.Add(new AutoImportCandidate(targetFile, symbol, moduleSpecifier));
            }
        }

        return candidates;
    }

    private static bool EditsOverlap(TextEdit left, TextEdit right)
    {
        var leftStart = left.Range.Start;
        var leftEnd = left.Range.End;
        var rightStart = right.Range.Start;
        var rightEnd = right.Range.End;

        var leftIsEmpty = Compare(leftStart, leftEnd) == 0;
        var rightIsEmpty = Compare(rightStart, rightEnd) == 0;

        if (leftIsEmpty && rightIsEmpty)
        {
            return Compare(leftStart, rightStart) == 0;
        }

        if (leftIsEmpty)
        {
            return Compare(leftStart, rightStart) >= 0 && Compare(leftStart, rightEnd) <= 0;
        }

        if (rightIsEmpty)
        {
            return Compare(rightStart, leftStart) >= 0 && Compare(rightStart, leftEnd) <= 0;
        }

        return Compare(leftStart, rightEnd) < 0 && Compare(rightStart, leftEnd) < 0;
    }

    private static int Compare(Position left, Position right)
    {
        var line = left.Line.CompareTo(right.Line);
        return line != 0 ? line : left.Character.CompareTo(right.Character);
    }
}
