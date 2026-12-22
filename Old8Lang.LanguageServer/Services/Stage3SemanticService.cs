using System.Collections.Concurrent;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 第三阶段语义检查的 LSP 适配：复用 TypeCheckConfig 配置优先级、StaticSemanticAnalysis 诊断与
/// 3.0 只读项目快照（项目键/配置修订/依赖导出/符号身份），不执行脚本、不修改文档。
/// </summary>
public static class Stage3SemanticService
{
    private static readonly ConcurrentDictionary<string, StaticSemanticResult> Results = new(StringComparer.Ordinal);

    public static string AnalyzeAndAttach(
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        WorkspaceConfigurationStore? configurationStore,
        TypeInferenceConfig? inferenceConfig,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = ReadOnlySemanticModelBuilder.Build(document, workspaceIndex, configurationStore, inferenceConfig);
        document.SemanticSnapshot = snapshot;
        if (document.Ast == null)
        {
            return string.Empty;
        }

        var roots = workspaceIndex?.Roots;
        var projectSnapshot = snapshot.Project;
        var configuration = configurationStore?.GetForUri(document.Uri, roots);
        var mode = projectSnapshot.Mode ?? MapMode(configuration?.Mode);
        var filePath = TryGetFilePath(document.Uri);
        var directives = TypeCheckConfig.ParseHeaderDirectives(document.Text);
        var selection = TypeCheckConfig.Resolve(
            cliOverride: null,
            directives,
            filePath,
            projectRoot: projectSnapshot.RootDirectory,
            uri: document.Uri);
        var inference = inferenceConfig ?? TypeInferenceConfig.Instance;
        var cacheKey = snapshot.Project.CacheKey + "|" + StaticSemanticAnalysis.ConfigKey(
            document.Uri, document.Text, selection, mode, inference.EnableTypeInference);

        if (Results.TryGetValue(cacheKey, out var cached))
        {
            document.SemanticResult = cached;
            document.SemanticCacheKey = cacheKey;
            AppendDiagnostics(document, cached);
            return cacheKey;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var moduleProvider = BuildWorkspaceModuleProvider(document, workspaceIndex, filePath);
        var result = StaticSemanticAnalysis.Analyze(new StaticSemanticOptions
        {
            Uri = document.Uri,
            SourceText = document.Text,
            Ast = document.Ast,
            FilePath = filePath,
            TypeCheck = selection,
            Mode = mode,
            TypeInferenceEnabled = inference.EnableTypeInference,
            InferParameterTypesFromCalls = inference.InferParameterTypesFromCalls,
            InferReturnTypesFromBody = inference.InferReturnTypesFromBody,
            FallbackToDynamic = inference.FallbackToDynamic,
            // 项目/IDE 选择的执行模式不等同于 CLI `check --target` 的显式目标请求；
            // Dynamic 级别保持旧脚本行为，Checked/Strict 仍按级别报告模式兼容提示。
            ExplicitTargetRequested = false,
            ModuleProvider = moduleProvider,
            HeaderDirectives = directives,
            Snapshot = snapshot
        });

        if (Results.Count > 512)
        {
            Results.Clear();
        }

        Results[cacheKey] = result;
        document.SemanticResult = result;
        document.SemanticCacheKey = cacheKey;
        AppendDiagnostics(document, result);
        return cacheKey;
    }

    public static void ClearCache() => Results.Clear();

    public static (bool Allowed, string? Reason) ValidateQuickFix(
        DocumentParseResult document,
        StaticQuickFix fix,
        IReadOnlyList<DiagnosticInfo> baselineDiagnostics,
        SemanticTargetMode? modeOverride = null,
        WorkspaceIndex? workspaceIndex = null)
    {
        var edited = ApplyEdits(document.Text, fix.Edits);
        if (edited is null)
        {
            return (false, "修复编辑范围无效，无法在临时快照上重新检查。");
        }

        var filePath = TryGetFilePath(document.Uri);
        var parsed = StaticSemanticFrontend.Parse(edited, document.Uri, filePath);
        if (parsed.Error is not null)
        {
            return (false, $"应用修复后会引入语法错误：{parsed.Error.Code} {parsed.Error.Message}");
        }

        var directives = TypeCheckConfig.ParseHeaderDirectives(edited);
        var selection = TypeCheckConfig.Resolve(
            cliOverride: null,
            directives,
            filePath,
            projectRoot: document.SemanticSnapshot?.Project.RootDirectory,
            uri: document.Uri);
        var mode = modeOverride ?? document.SemanticResult?.Mode ?? SemanticTargetMode.Interpreter;
        var snapshot = document.SemanticSnapshot;
        var inference = snapshot?.Project.TypeInference;
        var moduleProvider = BuildWorkspaceModuleProvider(document, workspaceIndex, filePath);
        var result = StaticSemanticAnalysis.Analyze(new StaticSemanticOptions
        {
            Uri = document.Uri,
            SourceText = edited,
            Ast = parsed.Ast!,
            FilePath = filePath,
            TypeCheck = selection,
            Mode = mode,
            TypeInferenceEnabled = inference?.Enabled ?? true,
            InferParameterTypesFromCalls = inference?.InferParameterTypesFromCalls ?? true,
            InferReturnTypesFromBody = inference?.InferReturnTypesFromBody ?? true,
            FallbackToDynamic = inference?.FallbackToDynamic ?? true,
            ExplicitTargetRequested = false,
            ModuleProvider = moduleProvider,
            HeaderDirectives = directives,
            Snapshot = snapshot
        });

        var existingDiagnostics = baselineDiagnostics
            .Where(d => !string.IsNullOrEmpty(d.Code))
            .Select(d => d.Code + "|" + d.Message)
            .ToHashSet(StringComparer.Ordinal);
        var newDiagnostic = result.Diagnostics.FirstOrDefault(d =>
            d.Code is not ("O8-SYN-001" or "O8-SYN-002") &&
            !existingDiagnostics.Contains(d.Code + "|" + d.Message));
        if (newDiagnostic is not null)
        {
            var severity = newDiagnostic.Severity.ToString().ToLowerInvariant();
            return (false, $"应用修复后会新增{severity}诊断 {newDiagnostic.Code}：{newDiagnostic.Message}");
        }

        return (true, null);
    }

    private static Func<string, string?, StaticResolvedModule?>? BuildWorkspaceModuleProvider(
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string? currentFilePath)
    {
        if (workspaceIndex is null)
        {
            return null;
        }

        return (importString, fromFilePath) =>
            ResolveWorkspaceModule(importString, fromFilePath ?? currentFilePath, document, workspaceIndex);
    }

    private static StaticResolvedModule? ResolveWorkspaceModule(
        string importString,
        string? fromFilePath,
        DocumentParseResult document,
        WorkspaceIndex workspaceIndex)
    {
        _ = document;
        var raw = importString.Trim().Trim('"', '\'');
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(fromFilePath))
        {
            return null;
        }

        string? baseDir;
        try
        {
            baseDir = Path.GetDirectoryName(Path.GetFullPath(fromFilePath));
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }

        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return null;
        }

        var fileName = raw.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) ? raw : raw + ".old8";
        var candidates = new List<string>();
        if (raw.StartsWith("./", StringComparison.Ordinal) || raw.StartsWith("../", StringComparison.Ordinal) ||
            raw.Contains('/') || raw.Contains('\\'))
        {
            candidates.Add(Path.Combine(baseDir, fileName));
        }
        else
        {
            candidates.Add(Path.Combine(baseDir, fileName));
            candidates.Add(Path.Combine(baseDir, raw, Path.GetFileName(fileName)));
        }

        var files = workspaceIndex.GetFiles();
        foreach (var candidate in candidates)
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(candidate);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                continue;
            }

            var candidateUri = TypeCheckConfig.ToFileUri(fullPath);
            var matched = files.FirstOrDefault(file =>
                (!string.IsNullOrWhiteSpace(file.FilePath) &&
                 string.Equals(Path.GetFullPath(file.FilePath), fullPath, StringComparison.Ordinal)) ||
                string.Equals(file.Uri, candidateUri, StringComparison.Ordinal));
            if (matched is null)
            {
                continue;
            }

            var ast = matched.Ast;
            if (ast is null)
            {
                var parsed = StaticSemanticFrontend.Parse(matched.Text, matched.Uri, matched.FilePath);
                ast = parsed.Ast;
            }

            if (ast is null)
            {
                return null;
            }

            var directives = TypeCheckConfig.ParseHeaderDirectives(matched.Text);
            var selection = TypeCheckConfig.Resolve(
                cliOverride: null,
                directives,
                matched.FilePath ?? fullPath,
                projectRoot: null,
                uri: matched.Uri);
            return new StaticResolvedModule(
                fullPath,
                matched.Uri,
                matched.FilePath ?? fullPath,
                matched.Text,
                ast,
                directives,
                selection);
        }

        return null;
    }

    private static string? ApplyEdits(string text, IReadOnlyList<StaticTextEdit> edits)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lineStarts.Add(i + 1);
        }

        var ordered = edits.OrderByDescending(e => e.StartLine)
            .ThenByDescending(e => e.StartColumn)
            .ToList();
        var result = text;
        foreach (var edit in ordered)
        {
            if (!TryOffset(lineStarts, text, edit.StartLine, edit.StartColumn, out var start) ||
                !TryOffset(lineStarts, text, edit.EndLine, edit.EndColumn, out var end) ||
                start > end)
            {
                return null;
            }

            result = result[..start] + edit.NewText + result[end..];
        }

        return result;
    }

    private static bool TryOffset(List<int> lineStarts, string text, int line, int column, out int offset)
    {
        offset = 0;
        if (line < 1 || line > lineStarts.Count || column < 0)
        {
            return false;
        }

        var lineStart = lineStarts[line - 1];
        var lineEnd = line < lineStarts.Count ? lineStarts[line] - 1 : text.Length;
        if (lineEnd > lineStart && lineEnd <= text.Length && lineEnd > 0 && text[lineEnd - 1] == '\r')
        {
            lineEnd--;
        }

        if (lineStart + column > lineEnd)
        {
            return false;
        }

        offset = lineStart + column;
        return true;
    }

    private static void AppendDiagnostics(DocumentParseResult document, StaticSemanticResult result)
    {
        foreach (var diagnostic in result.Diagnostics)
        {
            if (!string.Equals(diagnostic.Uri, document.Uri, StringComparison.Ordinal))
            {
                continue;
            }

            // 配置诊断只在当前文件有配置问题时提示，避免与语法/解析诊断重复。
            if (diagnostic.Code is "O8-SYN-001" or "O8-SYN-002")
            {
                continue;
            }

            var severity = diagnostic.Severity switch
            {
                StaticSemanticDiagnosticSeverity.Error => DiagnosticSeverity.Error,
                StaticSemanticDiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
                StaticSemanticDiagnosticSeverity.Information => DiagnosticSeverity.Information,
                _ => DiagnosticSeverity.Hint
            };

            document.Diagnostics.Add(new DiagnosticInfo
            {
                Severity = severity,
                Message = diagnostic.Message,
                Line = Math.Max(1, diagnostic.Line),
                Column = Math.Max(0, diagnostic.Column),
                EndLine = Math.Max(1, diagnostic.EndLine),
                EndColumn = diagnostic.EndColumn,
                Source = diagnostic.Source,
                Code = diagnostic.Code,
                QuickFix = diagnostic.Fix
            });
        }
    }

    private static SemanticTargetMode MapMode(string? mode)
    {
        return mode switch
        {
            "il" => SemanticTargetMode.Il,
            "vm" => SemanticTargetMode.Vm,
            _ => SemanticTargetMode.Interpreter
        };
    }

    private static string? TryGetFilePath(string uri)
    {
        if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(uri).GetFileSystemPath();
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return null;
        }
    }
}
