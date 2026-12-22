using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 文件/目录移动与重命名跨文件 import 相对路径自动重写规划器。
/// 同时重算被移动文件内部的相对 import 与工作区内所有引用方的相对 import，保留引号风格与别名。
/// </summary>
public static partial class MoveFilesRefactorPlanner
{
    [GeneratedRegex(@"(?:^\s*import\s+(?:\{[^}]*\}\s+from\s+)?|^\s*from\s+)(?<quote>[""'])(?<path>[^""']+)(?<endquote>[""'])", RegexOptions.Compiled)]
    private static partial Regex ImportPathRegex();

    public static RefactorPlan Plan(
        string workspaceRoot,
        IReadOnlyList<RefactorFileMoveEntry> moves,
        IReadOnlyDictionary<string, string> workspaceFiles,
        bool isIndexComplete = true,
        string? indexIncompleteReason = null)
    {
        List<string> blockers = [];
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var moveMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var move in moves)
        {
            var src = Path.GetFullPath(move.SourcePath);
            var dst = Path.GetFullPath(move.TargetPath);
            if (IsInReadOnlyPackages(src, normalizedRoot) || IsInReadOnlyPackages(dst, normalizedRoot))
            {
                blockers.Add($"禁止移动只读包目录中的文件：{move.SourcePath} -> {move.TargetPath}");
                continue;
            }

            if (workspaceFiles.ContainsKey(src))
            {
                moveMap[src] = dst;
            }
            else
            {
                // 目录移动：展开目录下全部已索引 .old8 文件
                var prefix = src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var file in workspaceFiles.Keys)
                {
                    if (file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var rel = file[prefix.Length..];
                        moveMap[file] = Path.Combine(dst, rel);
                    }
                }
            }
        }

        if (blockers.Count > 0)
        {
            return new RefactorPlan(
                Guid.NewGuid().ToString("N")[..8],
                "moveFiles",
                "移动文件并更新导入",
                isIndexComplete,
                indexIncompleteReason,
                [],
                blockers);
        }

        List<RefactorFileChange> changes = [];
        var editSeq = 1;

        foreach (var (filePath, text) in workspaceFiles)
        {
            var fullPath = Path.GetFullPath(filePath);
            var isMovedSelf = moveMap.TryGetValue(fullPath, out var newSelfPath);
            var effectiveCurrentDir = Path.GetDirectoryName(fullPath) ?? normalizedRoot;
            var effectiveFutureDir = Path.GetDirectoryName(isMovedSelf ? newSelfPath! : fullPath) ?? normalizedRoot;

            List<RefactorEditItem> edits = [];
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                var lineText = lines[lineIdx];
                var match = ImportPathRegex().Match(lineText);
                if (!match.Success) continue;

                var pathGroup = match.Groups["path"];
                var rawSpec = pathGroup.Value;
                if (!IsRelativeImport(rawSpec)) continue;

                var hasExt = rawSpec.EndsWith(".old8", StringComparison.OrdinalIgnoreCase);
                var resolvedOldTarget = Path.GetFullPath(Path.Combine(effectiveCurrentDir, hasExt ? rawSpec : rawSpec + ".old8"));
                var targetMoved = moveMap.TryGetValue(resolvedOldTarget, out var resolvedNewTarget);
                var effectiveTarget = targetMoved ? resolvedNewTarget! : resolvedOldTarget;

                if (!targetMoved && !isMovedSelf) continue;

                var recomputed = BuildRelativeImportPath(effectiveFutureDir, effectiveTarget, hasExt);
                if (string.Equals(recomputed, rawSpec, StringComparison.Ordinal)) continue;

                var range = new LspRange(
                    new Position(lineIdx, pathGroup.Index),
                    new Position(lineIdx, pathGroup.Index + pathGroup.Length));

                edits.Add(new RefactorEditItem(
                    $"mv-{editSeq++}",
                    range,
                    rawSpec,
                    recomputed,
                    RefactorCertainty.Proven,
                    DefaultSelected: true,
                    Category: "import",
                    Explanation: isMovedSelf
                        ? $"被移动文件内部相对导入重算：{rawSpec} -> {recomputed}"
                        : $"引用方导入路径更新：{rawSpec} -> {recomputed}"));
            }

            if (edits.Count > 0 || isMovedSelf)
            {
                var relPath = Path.GetRelativePath(normalizedRoot, fullPath).Replace('\\', '/');
                changes.Add(new RefactorFileChange(
                    DocumentUri.FromFileSystemPath(fullPath).ToString(),
                    relPath,
                    ExpectedVersion: null,
                    edits,
                    NewUri: isMovedSelf ? DocumentUri.FromFileSystemPath(newSelfPath!).ToString() : null));
            }
        }

        var title = moveMap.Count == 1
            ? $"移动 {Path.GetFileName(moveMap.Keys.First())} 并更新导入"
            : $"移动 {moveMap.Count} 个文件并更新导入";

        return new RefactorPlan(
            Guid.NewGuid().ToString("N")[..8],
            "moveFiles",
            title,
            isIndexComplete,
            indexIncompleteReason,
            changes,
            blockers);
    }

    private static bool IsRelativeImport(string spec)
        => spec.StartsWith("./", StringComparison.Ordinal)
           || spec.StartsWith("../", StringComparison.Ordinal)
           || spec.StartsWith(".\\", StringComparison.Ordinal)
           || spec.StartsWith("..\\", StringComparison.Ordinal);

    private static bool IsInReadOnlyPackages(string fullPath, string root)
    {
        var rel = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        return rel.StartsWith("packages/", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildRelativeImportPath(string fromDir, string targetFile, bool keepExtension)
    {
        var rel = Path.GetRelativePath(fromDir, targetFile).Replace('\\', '/');
        if (!keepExtension && rel.EndsWith(".old8", StringComparison.OrdinalIgnoreCase))
        {
            rel = rel[..^5];
        }

        if (!rel.StartsWith("./", StringComparison.Ordinal) && !rel.StartsWith("../", StringComparison.Ordinal))
        {
            rel = "./" + rel;
        }

        return rel;
    }
}
