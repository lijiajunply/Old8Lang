using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.Ide.Core.Workspace;

/// <summary>
/// 项目创建结果（纯数据，不依赖 UI 框架）
/// </summary>
public sealed record ProjectCreationResult(
    string ProjectName,
    string ProjectDirectory,
    string? MainEntryPath,
    IReadOnlyList<string> CreatedFiles);

/// <summary>
/// 桌面 IDE 项目创建服务：直接复用 Old8Lang.ProjectSystem 共享模板目录与事务写入器
/// </summary>
public sealed class ProjectCreationService
{
    private readonly TemplateStore _store;
    private readonly Func<IReadOnlyList<TemplateEntry>> _builtInLoader;

    public ProjectCreationService(
        TemplateStore? store = null,
        Func<IReadOnlyList<TemplateEntry>>? builtInLoader = null)
    {
        _store = store ?? new TemplateStore();
        _builtInLoader = builtInLoader ?? (() => BuiltInTemplateRegistry.LoadBuiltInTemplates());
    }

    public TemplateCatalog LoadCatalog() => new(_builtInLoader(), _store);

    public static string ResolvePreviewTargetDirectory(string? parentDirectory, string? projectName)
    {
        var baseDir = string.IsNullOrWhiteSpace(parentDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : parentDirectory.Trim();

        var name = (projectName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            return baseDir;
        }

        try
        {
            return Path.GetFullPath(Path.Combine(baseDir, name));
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return Path.Combine(baseDir, name);
        }
    }

    /// <summary>
    /// 预校验项目名、输出目录与模板参数；成功返回 null，失败返回可展示给用户的错误说明
    /// </summary>
    public string? ValidateRequest(
        TemplateEntry? template,
        string? projectName,
        string? parentDirectory,
        IReadOnlyDictionary<string, string?> rawParameters)
    {
        if (template is null)
        {
            return "请选择一个项目模板。";
        }

        if (string.IsNullOrWhiteSpace(projectName))
        {
            return "请输入项目名称。";
        }

        if (string.IsNullOrWhiteSpace(parentDirectory))
        {
            return "请选择父目录路径。";
        }

        try
        {
            var plan = BuildPlan(template, projectName.Trim(), parentDirectory.Trim(), rawParameters);
            var target = Path.GetFullPath(plan.TargetDirectory);
            if (File.Exists(target))
            {
                return $"目标路径已存在且为文件: '{target}'。";
            }

            if (Directory.Exists(target))
            {
                if (TemplateValidator.IsSymlinkOrReparsePoint(target))
                {
                    return $"目标路径是符号链接，拒绝写入: '{target}'。";
                }

                if (Directory.EnumerateFileSystemEntries(target).Any())
                {
                    return $"目标目录 '{target}' 已存在且不为空，请更换项目名或父目录。";
                }
            }

            return null;
        }
        catch (TemplateException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return $"参数校验失败: {ex.Message}";
        }
    }

    /// <summary>
    /// 执行模板规划与事务写入，返回新建项目路径与主入口路径
    /// </summary>
    public ProjectCreationResult CreateProject(
        TemplateEntry template,
        string projectName,
        string parentDirectory,
        IReadOnlyDictionary<string, string?> rawParameters)
    {
        ArgumentNullException.ThrowIfNull(template);
        var plan = BuildPlan(template, projectName.Trim(), parentDirectory.Trim(), rawParameters);
        var writeResult = TemplateWriter.Write(plan);

        string? mainEntryFullPath = null;
        if (!string.IsNullOrWhiteSpace(plan.MainEntry))
        {
            var candidate = Path.Combine(
                writeResult.TargetDirectory,
                plan.MainEntry.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
            {
                mainEntryFullPath = candidate;
            }
        }

        return new ProjectCreationResult(
            ProjectName: plan.ProjectName,
            ProjectDirectory: writeResult.TargetDirectory,
            MainEntryPath: mainEntryFullPath,
            CreatedFiles: writeResult.CreatedFiles);
    }

    public TemplateInstallResult InstallLocalTemplatePackage(string sourceDirectory)
    {
        var catalog = LoadCatalog();
        return _store.InstallLocalDirectory(sourceDirectory, catalog.BuiltInShortNames);
    }

    private static TemplateGenerationPlan BuildPlan(
        TemplateEntry template,
        string projectName,
        string parentDirectory,
        IReadOnlyDictionary<string, string?> rawParameters)
    {
        TemplateValidator.ValidateProjectName(projectName);
        var targetDirectory = Path.GetFullPath(Path.Combine(parentDirectory, projectName));
        return TemplatePlanner.Plan(template, new TemplateGenerationOptions
        {
            ProjectName = projectName,
            OutputDirectory = targetDirectory,
            WorkingDirectory = parentDirectory,
            RawParameters = rawParameters
        });
    }
}
