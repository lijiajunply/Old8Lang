using Old8Lang.LangParser;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 共享的第三阶段类型检查命令行适配：解析 --type-check、复用 STATIC 语义分析结果并渲染诊断。
/// </summary>
public static class TypeCheckCli
{
    public const string ArgumentName = "--type-check";
    public const string TargetArgumentName = "--target";

    public sealed record ParsedOption(string[] RemainingArgs, string? OverrideValue, bool HasExplicitOverride, bool MissingValue, bool HasLegacyNoTypeCheck = false, string? TargetValue = null, bool MissingTargetValue = false, bool InvalidTargetValue = false, bool HasDuplicateTarget = false);

    public static ParsedOption Parse(string[] args, bool allowPositional = true)
    {
        var remaining = new List<string>();
        string? overrideValue = null;
        var hasOverride = false;
        var missingValue = false;
        var hasLegacyNoTypeCheck = false;
        string? targetValue = null;
        var missingTargetValue = false;
        var invalidTargetValue = false;
        var targetCount = 0;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                // -- 之后是脚本运行期实参，不再作为 CLI 选项解析。
                for (var j = i; j < args.Length; j++) remaining.Add(args[j]);
                break;
            }

            if (arg == "--no-type-check") hasLegacyNoTypeCheck = true;
            if (arg == TargetArgumentName)
            {
                targetCount++;
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    targetValue = args[++i];
                    if (!IsValidTarget(targetValue)) invalidTargetValue = true;
                }
                else
                {
                    missingTargetValue = true;
                }

                continue;
            }

            if (arg.StartsWith(TargetArgumentName + "=", StringComparison.Ordinal))
            {
                targetCount++;
                targetValue = arg[(TargetArgumentName.Length + 1)..];
                if (!IsValidTarget(targetValue)) invalidTargetValue = true;
                continue;
            }

            if (arg == ArgumentName)
            {
                hasOverride = true;
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    overrideValue = args[++i];
                }
                else
                {
                    missingValue = true;
                }

                continue;
            }

            if (arg.StartsWith(ArgumentName + "=", StringComparison.Ordinal))
            {
                hasOverride = true;
                overrideValue = arg[(ArgumentName.Length + 1)..];
                continue;
            }

            remaining.Add(arg);
        }

        return new ParsedOption([.. remaining], overrideValue, hasOverride, missingValue, hasLegacyNoTypeCheck, targetValue, missingTargetValue, invalidTargetValue, targetCount > 1);
    }

    public static bool IsValidTarget(string? mode) =>
        mode is "f" or "interpreter" or "il" or "c" or "compiler" or "vm" or "bytecode";

    public static SemanticTargetMode MapMode(string mode) => mode switch
    {
        "-il" or "-c" or "il" or "compiler" => SemanticTargetMode.Il,
        "-vm" or "vm" or "bytecode" => SemanticTargetMode.Vm,
        _ => SemanticTargetMode.Interpreter
    };

    public static StaticSemanticResult AnalyzeFile(
        string filePath,
        string source,
        SemanticTargetMode mode,
        string? cliOverride,
        bool typeInferenceEnabled = true,
        StaticSemanticAnalysisCache? cache = null,
        bool legacyNoTypeCheck = false,
        PreprocessorSymbols? preprocessorSymbols = null,
        bool explicitTargetRequested = false)
    {
        var uri = TypeCheckConfig.ToFileUri(filePath);
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: uri,
            filePath: filePath,
            mode: mode,
            cliTypeCheckOverride: cliOverride,
            typeInferenceEnabled: typeInferenceEnabled,
            cache: cache,
            legacyNoTypeCheck: legacyNoTypeCheck,
            preprocessorSymbols: preprocessorSymbols,
            explicitTargetRequested: explicitTargetRequested);
    }

    public static bool ShouldReportDiagnostics(StaticSemanticResult result, bool hasExplicitOverride)
    {
        if (hasExplicitOverride || result.TypeCheck.CliOverrideInvalid) return true;
        if (result.TypeCheck.Level != TypeCheckLevel.Dynamic) return true;
        if (result.TypeCheck.Source.Kind == TypeCheckSourceKind.CliOverride) return true;
        return result.Diagnostics.Any(d => d.Code == StaticDiagnosticCodes.Configuration);
    }

    public static bool ShouldBlockBeforeExecution(StaticSemanticResult result)
    {
        if (result.TypeCheck.CliOverrideInvalid) return true;
        return result.TypeCheck.Level == TypeCheckLevel.Strict && result.HasErrors;
    }

    public static void WriteDiagnostics(StaticSemanticResult result, TextWriter? output = null, string? fallbackPath = null)
    {
        var writer = output ?? ExecutionOutput.Out;
        var selection = result.TypeCheck;
        var sourceText = selection.Source.Location ?? selection.Source.Description;
        writer.WriteLine($"[type-check] level={selection.LevelName}; source={selection.Source.Kind}: {selection.Source.Description}"
                         + (string.IsNullOrWhiteSpace(sourceText) || sourceText == selection.Source.Description
                             ? string.Empty
                             : $" ({sourceText})"));

        if (result.AnalyzedModules.Count > 0)
            writer.WriteLine($"[type-check] analyzed-modules: {string.Join(", ", result.AnalyzedModules)}");
        if (result.ExternalModules.Count > 0)
            writer.WriteLine($"[type-check] external-modules (not executed/analyzed): {string.Join(", ", result.ExternalModules)}");

        foreach (var diagnostic in result.Diagnostics)
        {
            var path = UriToDisplayPath(diagnostic.Uri, fallbackPath, result.Uri);
            var line = Math.Max(1, diagnostic.Line);
            var column = Math.Max(0, diagnostic.Column);
            writer.WriteLine(
                $"[Old8Lang] {path}({line}:{column}): {diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}: {diagnostic.Message}");
        }
    }

    private static string UriToDisplayPath(string uri, string? fallbackPath, string resultUri)
    {
        _ = resultUri;
        if (uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new Uri(uri).LocalPath;
            }
            catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
                // 回退到原始 URI
            }
        }

        return !string.IsNullOrWhiteSpace(fallbackPath) ? fallbackPath : uri;
    }
}
