using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 一次自动导入建议：要么插入新的 import 语句，要么复用已有模块别名改写引用。
/// </summary>
public sealed record AutoImportPlan(
    string Title,
    TextEdit Edit,
    bool AddsImport,
    string? ReusedAlias);

/// <summary>
/// 根据项目内模块导出为未解析名称规划自动导入编辑。
/// 插入位置保留头部注释、预处理器边界、现有换行风格与导入顺序。
/// </summary>
public static class AutoImportPlanner
{
    public static AutoImportPlan? PlanNewImport(
        DocumentParseResult document,
        IndexedFile currentFile,
        IndexedFile targetFile,
        string symbolName,
        string? moduleSpecifierOverride = null)
    {
        var moduleSpecifier = moduleSpecifierOverride ?? GetModuleSpecifier(currentFile, targetFile);
        if (moduleSpecifier == null)
        {
            return null;
        }

        var edit = CreateImportEdit(document, currentFile, moduleSpecifier, symbolName);
        return new AutoImportPlan(
            $"从 \"{moduleSpecifier}\" 导入 '{symbolName}'",
            edit,
            AddsImport: true,
            ReusedAlias: null);
    }

    public static AutoImportPlan? PlanExistingAlias(
        BindingResolver resolver,
        IndexedFile currentFile,
        IndexedFile targetFile,
        string symbolName,
        SourceLocation reference)
    {
        var alias = FindModuleAlias(resolver, currentFile, targetFile);
        if (alias == null)
        {
            return null;
        }

        var edit = new TextEdit
        {
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(reference.Line, reference.Column),
                new Position(reference.EndLine, reference.EndColumn)),
            NewText = $"{alias}.{symbolName}"
        };

        return new AutoImportPlan(
            $"通过模块别名 '{alias}' 访问 '{symbolName}'",
            edit,
            AddsImport: false,
            ReusedAlias: alias);
    }

    public static string? FindModuleAlias(
        BindingResolver resolver,
        IndexedFile currentFile,
        IndexedFile targetFile)
    {
        foreach (var import in currentFile.Imports)
        {
            if (string.IsNullOrEmpty(import.ModuleAlias))
            {
                continue;
            }

            var target = resolver.ResolveImport(currentFile, import);
            if (target.TargetFile != null &&
                string.Equals(target.TargetFile.Uri, targetFile.Uri, StringComparison.Ordinal))
            {
                return import.ModuleAlias;
            }
        }

        return null;
    }

    /// <summary>生成相对当前文件的模块说明符（含 ./ 前缀与 .old8 扩展名）</summary>
    public static string? GetModuleSpecifier(IndexedFile currentFile, IndexedFile targetFile)
    {
        if (string.IsNullOrEmpty(targetFile.FilePath))
        {
            return null;
        }

        string targetPath;
        try
        {
            targetPath = Path.GetFullPath(targetFile.FilePath);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }

        string relative;
        if (!string.IsNullOrEmpty(currentFile.FilePath))
        {
            try
            {
                var currentDirectory = Path.GetDirectoryName(Path.GetFullPath(currentFile.FilePath));
                if (string.IsNullOrEmpty(currentDirectory))
                {
                    return null;
                }

                relative = Path.GetRelativePath(currentDirectory, targetPath);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                return null;
            }
        }
        else
        {
            relative = Path.GetFileName(targetPath);
        }

        if (Path.DirectorySeparatorChar == '\\')
        {
            relative = relative.Replace('\\', '/');
        }
        if (!relative.StartsWith(".", StringComparison.Ordinal))
        {
            relative = "./" + relative;
        }

        return relative;
    }

    /// <summary>
    /// 计算新 import 的插入编辑。插入点位于头部注释/宏定义之后、顶层 import 块之后；
    /// 若头部遇到条件编译块，则插入到条件编译块之前，不破坏边界。
    /// </summary>
    public static TextEdit CreateImportEdit(
        DocumentParseResult document,
        IndexedFile currentFile,
        string moduleSpecifier,
        string symbolName)
    {
        var text = document.Text;
        var lineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var insertionLine = FindInsertionLine(lines, currentFile.Imports);
        var importLine = $"import {{ {symbolName} }} from \"{moduleSpecifier}\"";

        string newText;
        if (insertionLine >= lines.Length)
        {
            newText = text.Length > 0 && !text.EndsWith('\n')
                ? lineEnding + importLine + lineEnding
                : importLine + lineEnding;
        }
        else
        {
            newText = importLine + lineEnding;
        }

        return new TextEdit
        {
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(insertionLine, 0),
                new Position(insertionLine, 0)),
            NewText = newText
        };
    }

    internal static int FindInsertionLine(string[] lines, IReadOnlyList<ModuleImportInfo> imports)
    {
        var headerEnd = 0;
        var inBlockComment = false;

        while (headerEnd < lines.Length)
        {
            var trimmed = lines[headerEnd].Trim();
            if (trimmed.Length == 0)
            {
                headerEnd++;
                continue;
            }

            if (inBlockComment)
            {
                if (trimmed.Contains("*/", StringComparison.Ordinal))
                {
                    inBlockComment = false;
                }

                headerEnd++;
                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                headerEnd++;
                continue;
            }

            if (trimmed.StartsWith("/*", StringComparison.Ordinal))
            {
                inBlockComment = !trimmed.Contains("*/", StringComparison.Ordinal);
                headerEnd++;
                continue;
            }

            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                var directive = GetDirectiveName(trimmed);
                if (directive is "define" or "undef")
                {
                    headerEnd++;
                    continue;
                }

                // #if / #region 等边界保持原样，插入点停在其前面
            }

            break;
        }

        var contentLine = headerEnd;
        while (contentLine < lines.Length && lines[contentLine].Trim().Length == 0)
        {
            contentLine++;
        }

        var importSpans = BuildImportSpans(imports);
        if (importSpans.Count == 0)
        {
            return contentLine;
        }

        var current = contentLine;
        var lastImportEnd = -1;
        while (current < lines.Length)
        {
            (int Start, int End)? span = null;
            foreach (var item in importSpans)
            {
                if (current >= item.Start && current <= item.End)
                {
                    span = item;
                    break;
                }
            }

            if (span.HasValue)
            {
                lastImportEnd = Math.Max(lastImportEnd, span.Value.End);
                current = span.Value.End + 1;
                continue;
            }

            if (lines[current].Trim().Length == 0 && lastImportEnd >= 0)
            {
                current++;
                continue;
            }

            break;
        }

        return lastImportEnd >= 0 ? lastImportEnd + 1 : contentLine;
    }

    private static List<(int Start, int End)> BuildImportSpans(IReadOnlyList<ModuleImportInfo> imports)
    {
        var spans = new List<(int Start, int End)>(imports.Count);
        foreach (var import in imports)
        {
            var start = import.StatementLocation.Line;
            var end = Math.Max(start, import.EndLocation.Line);
            spans.Add((start, end));
        }

        spans.Sort((left, right) => left.Start.CompareTo(right.Start));
        return spans;
    }

    private static string GetDirectiveName(string trimmedLine)
    {
        var rest = trimmedLine[1..];
        var end = 0;
        while (end < rest.Length && char.IsLetter(rest[end]))
        {
            end++;
        }

        return rest[..end].ToLowerInvariant();
    }

    private static string[] SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return lines;
    }
}
