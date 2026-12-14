using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Services;

/// <summary>
/// 模板包管理服务（组合内置模板、本地快照存储与来源判断）
/// </summary>
public sealed class TemplatePackageService
{
    public TemplateStore Store { get; }
    private readonly Func<IReadOnlyList<TemplateEntry>> _builtInLoader;

    public TemplatePackageService(
        TemplateStore? store = null,
        Func<IReadOnlyList<TemplateEntry>>? builtInLoader = null)
    {
        Store = store ?? new TemplateStore();
        _builtInLoader = builtInLoader ?? (() => BuiltInTemplateRegistry.LoadBuiltInTemplates());
    }

    public TemplateCatalog CreateCatalog()
    {
        var builtIns = _builtInLoader();
        return new TemplateCatalog(builtIns, Store);
    }

    /// <summary>
    /// 判断输入参数是本地目录路径还是远程包标识
    /// </summary>
    public static bool IsLocalPathSpecifier(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        if (spec.StartsWith("./", StringComparison.Ordinal) ||
            spec.StartsWith("../", StringComparison.Ordinal) ||
            spec.StartsWith(".\\", StringComparison.Ordinal) ||
            spec.StartsWith("..\\", StringComparison.Ordinal) ||
            spec == "." ||
            spec == ".." ||
            spec.StartsWith("~/", StringComparison.Ordinal) ||
            spec == "~" ||
            Path.IsPathRooted(spec) ||
            spec.Contains('/') ||
            spec.Contains('\\'))
        {
            return true;
        }

        return false;
    }

    public TemplateInstallResult Install(string specifier, string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(specifier))
        {
            throw new TemplateException("请指定要安装的本地模板目录路径，例如: old8lang new install ./my-templates");
        }

        if (IsLocalPathSpecifier(specifier))
        {
            var resolvedPath = ResolveLocalPath(specifier, workingDirectory);
            var catalog = CreateCatalog();
            return Store.InstallLocalDirectory(resolvedPath, catalog.BuiltInShortNames);
        }

        // 解析远程包名[@版本]（当前版本远程模板仓库协议尚未升级，明确告知用户并拒绝）
        throw new TemplateException(
            $"当前 CLI 版本仅支持从本地目录安装模板包（如 'old8lang new install ./my-templates'）。" +
            $"远程模板包 '{specifier}' 需要包仓库支持模板类型隔离与下载前签名校验后启用。");
    }

    public InstalledTemplatePackageRecord Uninstall(string packageId) => Store.Uninstall(packageId);

    public IReadOnlyList<(string PackageId, bool Success, string Message)> Update(string? packageId = null)
    {
        var (registry, warning) = Store.TryLoadRegistry();
        if (!string.IsNullOrEmpty(warning))
        {
            throw new TemplateException(warning);
        }

        var targets = string.IsNullOrWhiteSpace(packageId)
            ? registry.Packages.ToList()
            : registry.Packages
                .Where(p => p.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (!string.IsNullOrWhiteSpace(packageId) && targets.Count == 0)
        {
            throw new TemplateException($"未找到已安装的模板包 '{packageId}'。");
        }

        if (targets.Count == 0)
        {
            return [];
        }

        var results = new List<(string PackageId, bool Success, string Message)>();
        foreach (var pkg in targets)
        {
            if (string.Equals(pkg.SourceType, "local", StringComparison.OrdinalIgnoreCase))
            {
                results.Add((pkg.PackageId, false,
                    $"本地源模板包 '{pkg.PackageId}@{pkg.Version}' 不支持自动 update，请使用 'old8lang new install \"{pkg.Source}\"' 重新安装。"));
            }
            else
            {
                results.Add((pkg.PackageId, false,
                    $"远程模板包 '{pkg.PackageId}@{pkg.Version}' 暂不支持远程更新（当前版本仅支持本地目录安装）。"));
            }
        }

        return results;
    }

    private static string ResolveLocalPath(string specifier, string workingDirectory)
    {
        var expanded = specifier;
        if (expanded.StartsWith("~/", StringComparison.Ordinal) || expanded == "~")
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = expanded == "~" ? home : Path.Combine(home, expanded[2..]);
        }

        return Path.GetFullPath(Path.IsPathRooted(expanded)
            ? expanded
            : Path.Combine(workingDirectory, expanded));
    }
}
