using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 安全删除（Safe Delete）与跨文件移动顶层声明（Move Symbol）规划器。
/// 明确区分静态可证明引用（Proven）与动态推测引用（DynamicUncertain）。
/// </summary>
public static partial class SafeDeleteAndMoveSymbolPlanner
{
    [GeneratedRegex(@"^\s*(?:public\s+|export\s+)?(?:async\s+)?(?<kind>func|class|record|enum)\s+(?<name>[A-Za-z_]\w*)\b", RegexOptions.Compiled)]
    private static partial Regex TopLevelDeclRegex();

    public static RefactorPlan PlanSafeDelete(
        string workspaceRoot,
        string sourceFilePath,
        string symbolName,
        IReadOnlyDictionary<string, string> workspaceFiles,
        bool isIndexComplete = true,
        string? indexIncompleteReason = null)
    {
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var normalizedSrc = Path.GetFullPath(sourceFilePath);
        if (!workspaceFiles.TryGetValue(normalizedSrc, out var srcText))
        {
            return new RefactorPlan(
                Guid.NewGuid().ToString("N")[..8],
                "safeDelete",
                $"安全删除 {symbolName}",
                isIndexComplete,
                indexIncompleteReason,
                [],
                [$"未找到源文件：{sourceFilePath}"]);
        }

        var (declStart, declEnd, declText) = FindTopLevelDeclarationBlock(srcText, symbolName);
        if (declStart < 0)
        {
            return new RefactorPlan(
                Guid.NewGuid().ToString("N")[..8],
                "safeDelete",
                $"安全删除 {symbolName}",
                isIndexComplete,
                indexIncompleteReason,
                [],
                [$"未在源文件中找到顶层声明 '{symbolName}'。"]);
        }

        var wordPattern = new Regex($@"\b{Regex.Escape(symbolName)}\b", RegexOptions.Compiled);
        List<RefactorFileChange> changes = [];
        var seq = 1;

        // 1. 源文件删除声明块
        var srcLines = srcText.Replace("\r\n", "\n").Split('\n');
        var declRange = new LspRange(new Position(declStart, 0), new Position(declEnd, srcLines[declEnd].Length));
        List<RefactorEditItem> srcEdits =
        [
            new RefactorEditItem(
                $"sd-{seq++}",
                declRange,
                declText,
                "",
                RefactorCertainty.Proven,
                DefaultSelected: true,
                Category: "declaration",
                Explanation: $"删除顶层声明 '{symbolName}'")
        ];

        changes.Add(new RefactorFileChange(
            DocumentUri.FromFileSystemPath(normalizedSrc).ToString(),
            Path.GetRelativePath(normalizedRoot, normalizedSrc).Replace('\\', '/'),
            null,
            srcEdits));

        // 2. 扫描跨文件引用：显式 import 标为 Proven，其余同名调用标为 DynamicUncertain
        foreach (var (file, text) in workspaceFiles)
        {
            var full = Path.GetFullPath(file);
            if (string.Equals(full, normalizedSrc, StringComparison.OrdinalIgnoreCase)) continue;

            List<RefactorEditItem> fileEdits = [];
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var hasExplicitImport = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!wordPattern.IsMatch(line)) continue;

                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("import ", StringComparison.Ordinal) || trimmed.StartsWith("from ", StringComparison.Ordinal))
                {
                    hasExplicitImport = true;
                    fileEdits.Add(new RefactorEditItem(
                        $"sd-{seq++}",
                        new LspRange(new Position(i, 0), new Position(i, line.Length)),
                        line,
                        "",
                        RefactorCertainty.Proven,
                        DefaultSelected: true,
                        Category: "import",
                        Explanation: $"移除对已删除符号 '{symbolName}' 的导入"));
                }
                else
                {
                    var certainty = hasExplicitImport ? RefactorCertainty.Proven : RefactorCertainty.DynamicUncertain;
                    fileEdits.Add(new RefactorEditItem(
                        $"sd-{seq++}",
                        new LspRange(new Position(i, 0), new Position(i, line.Length)),
                        line,
                        line,
                        certainty,
                        DefaultSelected: false,
                        Category: hasExplicitImport ? "call" : "speculative",
                        Explanation: hasExplicitImport
                            ? $"存在对 '{symbolName}' 的引用，删除前请确认调用点"
                            : $"疑似动态引用 '{symbolName}'（无显式 import），需人工复核"));
                }
            }

            if (fileEdits.Count > 0)
            {
                changes.Add(new RefactorFileChange(
                    DocumentUri.FromFileSystemPath(full).ToString(),
                    Path.GetRelativePath(normalizedRoot, full).Replace('\\', '/'),
                    null,
                    fileEdits));
            }
        }

        return new RefactorPlan(
            Guid.NewGuid().ToString("N")[..8],
            "safeDelete",
            $"安全删除 '{symbolName}'",
            isIndexComplete,
            indexIncompleteReason,
            changes,
            []);
    }

    public static RefactorPlan PlanMoveSymbol(
        string workspaceRoot,
        string sourceFilePath,
        string targetFilePath,
        string symbolName,
        IReadOnlyDictionary<string, string> workspaceFiles,
        bool isIndexComplete = true,
        string? indexIncompleteReason = null)
    {
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var normalizedSrc = Path.GetFullPath(sourceFilePath);
        var normalizedDst = Path.GetFullPath(targetFilePath);

        if (!workspaceFiles.TryGetValue(normalizedSrc, out var srcText))
        {
            return new RefactorPlan(Guid.NewGuid().ToString("N")[..8], "moveSymbol", $"移动 '{symbolName}'",
                isIndexComplete, indexIncompleteReason, [], [$"未找到源文件：{sourceFilePath}"]);
        }

        var (declStart, declEnd, declText) = FindTopLevelDeclarationBlock(srcText, symbolName);
        if (declStart < 0)
        {
            return new RefactorPlan(Guid.NewGuid().ToString("N")[..8], "moveSymbol", $"移动 '{symbolName}'",
                isIndexComplete, indexIncompleteReason, [], [$"未找到顶层声明 '{symbolName}'。"]);
        }

        var srcLines = srcText.Replace("\r\n", "\n").Split('\n');
        var dstExists = workspaceFiles.TryGetValue(normalizedDst, out var dstText);
        dstText ??= "";
        var dstLines = dstText.Replace("\r\n", "\n").Split('\n');
        var insertLine = Math.Max(0, dstLines.Length - 1);
        var insertCol = dstLines.Length > 0 ? dstLines[^1].Length : 0;

        List<RefactorFileChange> changes =
        [
            new RefactorFileChange(
                DocumentUri.FromFileSystemPath(normalizedSrc).ToString(),
                Path.GetRelativePath(normalizedRoot, normalizedSrc).Replace('\\', '/'),
                null,
                [
                    new RefactorEditItem(
                        "ms-remove",
                        new LspRange(new Position(declStart, 0), new Position(declEnd, srcLines[declEnd].Length)),
                        declText,
                        "",
                        RefactorCertainty.Proven,
                        DefaultSelected: true,
                        Category: "declaration",
                        Explanation: $"从源文件中移出 '{symbolName}'")
                ]),
            new RefactorFileChange(
                DocumentUri.FromFileSystemPath(normalizedDst).ToString(),
                Path.GetRelativePath(normalizedRoot, normalizedDst).Replace('\\', '/'),
                null,
                [
                    new RefactorEditItem(
                        "ms-append",
                        new LspRange(new Position(insertLine, insertCol), new Position(insertLine, insertCol)),
                        "",
                        (dstText.Length > 0 ? "\n\n" : "") + declText,
                        RefactorCertainty.Proven,
                        DefaultSelected: true,
                        Category: "declaration",
                        Explanation: $"将 '{symbolName}' 追加到目标文件")
                ],
                IsCreate: !dstExists)
        ];

        return new RefactorPlan(
            Guid.NewGuid().ToString("N")[..8],
            "moveSymbol",
            $"移动 '{symbolName}' 到 {Path.GetFileName(normalizedDst)}",
            isIndexComplete,
            indexIncompleteReason,
            changes,
            []);
    }

    private static (int StartLine, int EndLine, string BlockText) FindTopLevelDeclarationBlock(string text, string symbolName)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var m = TopLevelDeclRegex().Match(lines[i]);
            if (!m.Success || !string.Equals(m.Groups["name"].Value, symbolName, StringComparison.Ordinal))
            {
                continue;
            }

            var braceDepth = 0;
            var sawBrace = false;
            var end = i;
            for (var j = i; j < lines.Length; j++)
            {
                foreach (var ch in lines[j])
                {
                    if (ch == '{') { braceDepth++; sawBrace = true; }
                    else if (ch == '}') { braceDepth--; }
                }

                end = j;
                if (sawBrace && braceDepth <= 0) break;
            }

            return (i, end, string.Join("\n", lines[i..(end + 1)]));
        }

        return (-1, -1, "");
    }
}
