using System.Text.RegularExpressions;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

public sealed record OrganizeImportsResult(
    bool IsAllowed,
    bool IsApplicable,
    string? Reason = null,
    WorkspaceEdit? Edit = null,
    int MergedImportCount = 0)
{
    public static OrganizeImportsResult NotApplicable() => new(false, false);

    public static OrganizeImportsResult Refused(string reason) => new(false, true, reason);

    public static OrganizeImportsResult Success(WorkspaceEdit edit, int merged) => new(true, true, null, edit, merged);
}

/// <summary>
/// 安全整理导入：只合并相邻、同模块、静态且无别名的选择性导入，并去除完全重复的导入项。
/// 不删除未使用导入、不重排不同模块、不跨越注释或预处理分区，注释与未覆盖行保持原样。
/// </summary>
public static class OrganizeImportsAnalyzer
{
    private static readonly Regex SingleLineSelectiveImport = new(
        @"^(?<indent>[ \t]*)import[ \t]*\{(?<specs>[^}]*)\}[ \t]*from[ \t]*(?<module>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*')[ \t]*;?[ \t]*$",
        RegexOptions.Compiled);

    private sealed record ImportLine(
        ModuleImportInfo Info,
        int StartLine,
        int EndLine,
        bool IsEligible,
        string? IneligibleReason,
        string Indent,
        string ModuleLiteral,
        List<(string Name, string Alias)> Specifiers);

    public static OrganizeImportsResult Analyze(DocumentParseResult document, WorkspaceIndex? workspace = null)
    {
        if (document.Ast == null || document.Tokens == null)
        {
            return OrganizeImportsResult.Refused("文档存在解析错误，无法证明整理导入后语义不变。");
        }

        var imports = ModuleImportExtractor.Extract(document.Ast, document.Tokens, document.Uri);
        if (imports.Count == 0)
        {
            return OrganizeImportsResult.NotApplicable();
        }

        var lines = SafeEditText.SplitLinesWithoutCr(document.Text);
        var importLines = new List<ImportLine>(imports.Count);
        foreach (var import in imports)
        {
            importLines.Add(BuildImportLine(import, lines));
        }

        importLines = importLines
            .OrderBy(line => line.StartLine)
            .ThenBy(line => line.EndLine)
            .ToList();

        var edits = new List<TextEdit>();
        var refusedReasons = new List<string>();
        var mergedCount = 0;
        var index = 0;
        while (index < importLines.Count)
        {
            var first = importLines[index];
            if (!IsMergeCandidate(first))
            {
                index++;
                continue;
            }

            var group = new List<ImportLine> { first };
            var next = index + 1;
            while (next < importLines.Count)
            {
                var candidate = importLines[next];
                if (!IsMergeCandidate(candidate) ||
                    !string.Equals(candidate.Info.ModuleName, first.Info.ModuleName, StringComparison.Ordinal))
                {
                    break;
                }

                var between = ClassifyBetween(lines, firstGroupEnd: group[^1].EndLine, candidate.StartLine);
                if (between == BetweenKind.OtherCodeOrImport)
                {
                    break;
                }

                if (between == BetweenKind.CommentOrPreprocessor)
                {
                    refusedReasons.Add(
                        $"同一模块 '{first.Info.ModuleName}' 的相邻选择性导入之间包含注释或预处理指令，无法在不跨越分区的情况下合并。");
                    index = next;
                    group = null!;
                    break;
                }

                group.Add(candidate);
                next++;
            }

            if (group == null)
            {
                continue;
            }

            // 若紧随其后的同模块导入本身不符合安全条件（跨行、带注释、带动态/懒加载等），显式拒绝而不是丢弃。
            if (next < importLines.Count)
            {
                var neighbor = importLines[next];
                if (string.Equals(neighbor.Info.ModuleName, first.Info.ModuleName, StringComparison.Ordinal) &&
                    !IsMergeCandidate(neighbor))
                {
                    var between = ClassifyBetween(lines, firstGroupEnd: group[^1].EndLine, neighbor.StartLine);
                    if (between != BetweenKind.OtherCodeOrImport)
                    {
                        refusedReasons.Add(neighbor.IneligibleReason ??
                            "同一模块的相邻导入结构不兼容，无法安全合并。");
                    }
                }
            }

            if (group.Count == 1)
            {
                var single = group[0];
                var deduped = DeduplicateSpecifiers(single.Specifiers, out var conflictReason);
                if (conflictReason != null)
                {
                    refusedReasons.Add(conflictReason);
                    index = next;
                    continue;
                }

                if (deduped.Count != single.Specifiers.Count)
                {
                    var replacement = RenderImportLine(single.Indent, deduped, single.ModuleLiteral);
                    var lineLength = LineContentLength(lines, single.EndLine);
                    if (!string.Equals(lines[single.StartLine], replacement, StringComparison.Ordinal))
                    {
                        edits.Add(CreateLineEdit(single.StartLine, single.EndLine, lineLength, replacement));
                    }
                }

                index = next;
                continue;
            }

            // 检查组内每个导入项的本地绑定；同一本地名绑定不同导出名时拒绝。
            var mergedSpecifiers = new List<(string Name, string Alias)>();
            var localToName = new Dictionary<string, string>(StringComparer.Ordinal);
            string? conflict = null;
            foreach (var item in group)
            {
                var deduped = DeduplicateSpecifiers(item.Specifiers, out var itemConflict);
                if (itemConflict != null)
                {
                    conflict = itemConflict;
                    break;
                }

                foreach (var (name, alias) in deduped)
                {
                    var local = string.IsNullOrEmpty(alias) ? name : alias;
                    if (localToName.TryGetValue(local, out var existingName) &&
                        !string.Equals(existingName, name, StringComparison.Ordinal))
                    {
                        conflict = $"本地名称 '{local}' 同时绑定了不同导出 '{existingName}' 与 '{name}'，无法安全合并。";
                        break;
                    }

                    localToName[local] = name;
                    if (!mergedSpecifiers.Contains((name, alias)))
                    {
                        mergedSpecifiers.Add((name, alias));
                    }
                }

                if (conflict != null)
                {
                    break;
                }
            }

            if (conflict != null)
            {
                refusedReasons.Add(conflict);
                index = next;
                continue;
            }

            if (mergedSpecifiers.Count == 0)
            {
                // 空导入列表没有可安全合并的绑定，保持原样。
                index = next;
                continue;
            }

            var firstLine = group[0];
            var lastLine = group[^1];
            var rendered = RenderImportLine(firstLine.Indent, mergedSpecifiers, firstLine.ModuleLiteral);
            var endLineLength = LineContentLength(lines, lastLine.EndLine);
            edits.Add(CreateLineEdit(firstLine.StartLine, lastLine.EndLine, endLineLength, rendered));
            mergedCount += group.Count;
            index = next;
        }

        if (refusedReasons.Count > 0)
        {
            return OrganizeImportsResult.Refused(refusedReasons[0]);
        }

        if (edits.Count == 0)
        {
            return OrganizeImportsResult.NotApplicable();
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

        return OrganizeImportsResult.Success(edit, mergedCount);
    }

    private static ImportLine BuildImportLine(ModuleImportInfo import, string[] lines)
    {
        var startLine = import.StatementLocation.Line;
        var endLine = Math.Max(startLine, import.EndLocation.Line);
        var eligible = true;
        string? reason = null;
        var indent = "";
        var moduleLiteral = "";
        var specifiers = import.Specifiers
            .Select(spec => (spec.Name, spec.Alias))
            .ToList();

        if (import.IsDynamic || import.IsLazy)
        {
            eligible = false;
            reason = "动态或懒加载导入无法安全合并。";
        }
        else if (!import.IsSelective)
        {
            eligible = false;
            reason = "普通模块导入不参与相邻合并。";
        }
        else if (!string.IsNullOrEmpty(import.ModuleAlias))
        {
            eligible = false;
            reason = "带模块别名的导入无法安全合并。";
        }
        else if (startLine < 0 || endLine >= lines.Length ||
                 startLine >= lines.Length || endLine < 0)
        {
            eligible = false;
            reason = "导入语句位置超出文档范围。";
        }
        else if (startLine != endLine)
        {
            eligible = false;
            reason = "跨行选择性导入无法在不改变注释与格式的情况下安全合并。";
        }
        else
        {
            var line = lines[startLine];
            if (SafeEditText.ContainsComment(line))
            {
                eligible = false;
                reason = "导入语句所在行包含注释，无法保证合并后注释归属不变。";
            }
            else if (line.TrimStart().StartsWith("#", StringComparison.Ordinal))
            {
                eligible = false;
                reason = "导入语句位于预处理分区内，无法安全合并。";
            }
            else
            {
                var match = SingleLineSelectiveImport.Match(line);
                if (!match.Success)
                {
                    eligible = false;
                    reason = "仅支持单行标准选择性导入（import { ... } from \"...\"）。";
                }
                else
                {
                    indent = match.Groups["indent"].Value;
                    moduleLiteral = match.Groups["module"].Value;
                    if (!IsIdentifierListValid(specifiers))
                    {
                        eligible = false;
                        reason = "导入项包含无法安全重排的非标识符内容。";
                    }
                }
            }
        }

        if (eligible && specifiers.Count == 0)
        {
            eligible = false;
            reason = "空导入列表无法证明合并收益与绑定安全。";
        }

        return new ImportLine(import, startLine, endLine, eligible, reason, indent, moduleLiteral, specifiers);
    }

    private static bool IsMergeCandidate(ImportLine line)
        => line.IsEligible && line.Info.IsSelective && !line.Info.IsDynamic && !line.Info.IsLazy &&
           string.IsNullOrEmpty(line.Info.ModuleAlias);

    private enum BetweenKind
    {
        BlankOnly,
        CommentOrPreprocessor,
        OtherCodeOrImport
    }

    private static BetweenKind ClassifyBetween(string[] lines, int firstGroupEnd, int nextStart)
    {
        for (var lineIndex = firstGroupEnd + 1; lineIndex < nextStart; lineIndex++)
        {
            if (lineIndex < 0 || lineIndex >= lines.Length)
            {
                return BetweenKind.OtherCodeOrImport;
            }

            var line = lines[lineIndex];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (SafeEditText.ContainsComment(line) ||
                SafeEditText.IsCommentOnlyLine(line) ||
                line.TrimStart().StartsWith("#", StringComparison.Ordinal))
            {
                return BetweenKind.CommentOrPreprocessor;
            }

            return BetweenKind.OtherCodeOrImport;
        }

        return BetweenKind.BlankOnly;
    }

    private static List<(string Name, string Alias)> DeduplicateSpecifiers(
        List<(string Name, string Alias)> specifiers,
        out string? conflictReason)
    {
        conflictReason = null;
        var result = new List<(string Name, string Alias)>();
        var localToName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var specifier in specifiers)
        {
            var local = string.IsNullOrEmpty(specifier.Alias) ? specifier.Name : specifier.Alias;
            if (localToName.TryGetValue(local, out var existingName))
            {
                if (!string.Equals(existingName, specifier.Name, StringComparison.Ordinal))
                {
                    conflictReason =
                        $"本地名称 '{local}' 同时绑定了不同导出 '{existingName}' 与 '{specifier.Name}'，无法安全整理。";
                    return [];
                }

                if (!result.Contains(specifier))
                {
                    result.Add(specifier);
                }

                continue;
            }

            localToName[local] = specifier.Name;
            result.Add(specifier);
        }

        return result;
    }

    private static bool IsIdentifierListValid(List<(string Name, string Alias)> specifiers)
    {
        foreach (var (name, alias) in specifiers)
        {
            if (!IsValidIdentifier(name) || !IsValidIdentifier(alias))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidIdentifier(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (!(char.IsLetter(value[0]) || value[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < value.Length; i++)
        {
            if (!(char.IsLetterOrDigit(value[i]) || value[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static string RenderImportLine(
        string indent,
        List<(string Name, string Alias)> specifiers,
        string moduleLiteral)
    {
        var rendered = specifiers
            .Select(spec => string.Equals(spec.Name, spec.Alias, StringComparison.Ordinal)
                ? spec.Name
                : $"{spec.Name} as {spec.Alias}");
        return $"{indent}import {{ {string.Join(", ", rendered)} }} from {moduleLiteral}";
    }

    private static int LineContentLength(string[] lines, int line)
    {
        return line >= 0 && line < lines.Length ? Math.Max(0, lines[line].Length - (lines[line].EndsWith('\r') ? 1 : 0)) : 0;
    }

    private static TextEdit CreateLineEdit(int startLine, int endLine, int endLineLength, string replacement)
    {
        return new TextEdit
        {
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(startLine, 0),
                new Position(endLine, endLineLength)),
            NewText = replacement
        };
    }
}
