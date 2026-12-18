using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

/// <summary>
/// 为非编辑器入口（CLI check / -s / 内嵌分析）构造与 3.0 只读语义模型相同形状的快照。
/// 声明站点在静态分析过程中以共享身份格式登记为 occurrence，供 BindingIdentity/ResolveSnapshotIdentity 复用。
/// </summary>
internal static class StaticReadOnlySnapshotBuilder
{
    public static SemanticAnalysisSnapshot CreateForSource(
        string uri,
        string? filePath,
        string? projectRoot,
        SemanticTargetMode mode,
        TypeCheckSelection selection,
        bool inferenceEnabled,
        bool inferParameterTypesFromCalls,
        bool inferReturnTypesFromBody,
        bool fallbackToDynamic,
        bool parsed,
        IReadOnlyList<FileHeaderDirectiveInfo>? directives = null)
    {
        var root = !string.IsNullOrWhiteSpace(projectRoot)
            ? projectRoot
            : !string.IsNullOrWhiteSpace(filePath)
                ? Path.GetDirectoryName(Path.GetFullPath(filePath))
                : null;
        var projectKey = string.IsNullOrWhiteSpace(root) ? uri : Path.GetFullPath(root);
        var inference = new SemanticTypeInferenceSnapshot(
            inferenceEnabled,
            inferParameterTypesFromCalls,
            inferReturnTypesFromBody,
            fallbackToDynamic,
            0.5);
        var modeSource = selection.Source.Kind switch
        {
            TypeCheckSourceKind.CliOverride => "explicit",
            TypeCheckSourceKind.FileHeader => "file-header",
            TypeCheckSourceKind.ProjectConfig => "manifest",
            _ => "default"
        };
        var dependencyVersion = string.Join('|', directives?.Select(d => d.ToString()) ?? []);
        var cacheKey = string.Join('|',
            "semantic-model-v1",
            projectKey,
            uri,
            "0",
            "-",
            "0",
            "1",
            modeSource,
            mode.ToString(),
            dependencyVersion,
            inference.Enabled ? "1" : "0",
            inference.InferParameterTypesFromCalls ? "1" : "0",
            inference.InferReturnTypesFromBody ? "1" : "0",
            inference.FallbackToDynamic ? "1" : "0",
            inference.MinimumConfidence.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        var project = new SemanticProjectSnapshot(
            projectKey,
            root,
            null,
            string.IsNullOrWhiteSpace(root) ? null : Path.GetFileName(root),
            true,
            null,
            uri,
            0,
            null,
            0,
            mode,
            modeSource,
            dependencyVersion,
            inference,
            cacheKey);
        var readiness = parsed ? SemanticModelReadiness.Ready : SemanticModelReadiness.Blocked;
        var reasons = parsed
            ? new List<SemanticIssue>()
            : new List<SemanticIssue> { new(SemanticUnknownReason.ParseFailed, "源码解析失败，无法建立只读语义模型。") };
        return new SemanticAnalysisSnapshot(
            project,
            readiness,
            reasons,
            new List<SemanticOccurrence>(),
            new List<SemanticModeLimitation>(),
            new List<SemanticIssue>());
    }
}
