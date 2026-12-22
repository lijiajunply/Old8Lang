namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// IDE 文档类型：决定高亮、补全、诊断与 LSP 参与方式。
/// </summary>
public enum IdeDocumentKind
{
    Other,
    Old8Source,
    ProjectConfig,
    Json,
    EnvFile
}

/// <summary>
/// 环境文件的自动加载范围提示（仅用于界面说明，绝不据此注入进程环境）。
/// </summary>
public enum EnvFileScope
{
    NotEnv,
    GenericNotAutoLoaded,
    ProjectCommon,
    ProjectEnvironment
}

/// <summary>
/// 按文件名/扩展名分类文档。首版仅 <c>.old8</c>（忽略大小写）进入 Old8 LSP；
/// <c>o8package.json</c> 仅当前工作区清单按项目配置处理，其余 JSON 走本地提示。
/// </summary>
public static class DocumentClassifier
{
    public const string ProjectConfigFileName = "o8package.json";

    public static bool IsOld8Source(string filePath)
        => string.Equals(Path.GetExtension(filePath), ".old8", StringComparison.OrdinalIgnoreCase);

    public static IdeDocumentKind Classify(string filePath, string? workspaceRoot = null)
    {
        var name = Path.GetFileName(filePath);

        if (IsOld8Source(filePath))
        {
            return IdeDocumentKind.Old8Source;
        }

        if (IsProjectConfigName(name) && IsWorkspaceManifest(filePath, workspaceRoot))
        {
            return IdeDocumentKind.ProjectConfig;
        }

        if (string.Equals(Path.GetExtension(name), ".json", StringComparison.OrdinalIgnoreCase))
        {
            return IdeDocumentKind.Json;
        }

        if (IsEnvFileName(name))
        {
            return IdeDocumentKind.EnvFile;
        }

        return IdeDocumentKind.Other;
    }

    public static bool IsProjectConfigName(string fileName)
        => string.Equals(fileName, ProjectConfigFileName, StringComparison.OrdinalIgnoreCase);

    public static bool IsWorkspaceManifest(string filePath, string? workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
        {
            return false;
        }

        try
        {
            var rootFull = Path.GetFullPath(workspaceRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fileFull = Path.GetFullPath(filePath);
            var fileDir = Path.GetDirectoryName(fileFull)?
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(rootFull, fileDir, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }
    }

    public static bool IsEnvFileName(string fileName)
        => fileName.Equals(".env", StringComparison.OrdinalIgnoreCase)
           || fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".env", StringComparison.OrdinalIgnoreCase)
           || IsOld8EnvFileName(fileName);

    /// <summary>
    /// <c>.old8env</c> 系列文件采用 Old8 语义（值内 <c>#</c> 保留，不剥离行尾注释）。
    /// </summary>
    public static bool IsOld8EnvFileName(string fileName)
        => fileName.Equals(".old8env", StringComparison.OrdinalIgnoreCase)
           || fileName.StartsWith(".old8env.", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 判断环境文件是否处于 Old8 的自动加载范围：
    /// 仅项目根（或工作区根）的 <c>.old8env</c>（通用）与 <c>.old8env.{环境名}</c>（指定环境）会被 CLI 加载；
    /// <c>.env</c>/<c>.env.*</c>/<c>*.env</c> 一律不自动加载。
    /// </summary>
    public static EnvFileScope ClassifyEnvFile(string filePath, string? workspaceRoot)
    {
        var name = Path.GetFileName(filePath);
        if (!IsEnvFileName(name))
        {
            return EnvFileScope.NotEnv;
        }

        if (!name.StartsWith(".old8env", StringComparison.OrdinalIgnoreCase))
        {
            return EnvFileScope.GenericNotAutoLoaded;
        }

        if (string.IsNullOrWhiteSpace(workspaceRoot) || !IsInRootDirectory(filePath, workspaceRoot))
        {
            return EnvFileScope.GenericNotAutoLoaded;
        }

        if (name.Equals(".old8env", StringComparison.OrdinalIgnoreCase))
        {
            return EnvFileScope.ProjectCommon;
        }

        var suffix = name[".old8env.".Length..];
        return suffix.Length > 0 ? EnvFileScope.ProjectEnvironment : EnvFileScope.GenericNotAutoLoaded;
    }

    public static string? GetEnvScopeEnvironmentName(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (!name.StartsWith(".old8env.", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var suffix = name[".old8env.".Length..];
        return suffix.Length > 0 ? suffix : null;
    }

    private static bool IsInRootDirectory(string filePath, string workspaceRoot)
    {
        try
        {
            var rootFull = Path.GetFullPath(workspaceRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fileDir = Path.GetDirectoryName(Path.GetFullPath(filePath))?
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(rootFull, fileDir, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }
    }
}
