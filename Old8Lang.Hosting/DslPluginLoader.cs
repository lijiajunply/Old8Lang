using System.Reflection;
using System.Runtime.Loader;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.Hosting;

/// <summary>
/// 从已还原的包目录加载显式配置的 DSL 插件。
/// </summary>
/// <remarks>
/// 只读取本地已安装包，不触发安装或网络访问。包版本由项目配置的 References 提供，
/// 入口程序集与入口类型必须显式声明；任何一步不符合预期都直接失败，不做静默跳过。
/// </remarks>
public static class DslPluginLoader
{
    /// <summary>
    /// 解析包目录并加载插件工厂。
    /// </summary>
    /// <param name="packagesRoots">候选包根目录（项目本地与全局包目录）。</param>
    /// <param name="packageId">包标识。</param>
    /// <param name="versionRange">References 中的版本或版本范围。</param>
    /// <param name="entryAssembly">入口程序集文件名（如 <c>Example.Dsl.dll</c>）。</param>
    /// <param name="entryType">实现 <see cref="IDslPluginFactory"/> 的完整类型名。</param>
    /// <returns>已实例化的插件工厂。</returns>
    public static IDslPluginFactory Load(
        IEnumerable<string> packagesRoots,
        string packageId,
        string versionRange,
        string entryAssembly,
        string entryType)
    {
        ArgumentNullException.ThrowIfNull(packagesRoots);
        if (string.IsNullOrWhiteSpace(packageId))
        {
            throw new InvalidOperationException("DSL 插件配置缺少 packageId。");
        }

        if (string.IsNullOrWhiteSpace(versionRange))
        {
            throw new InvalidOperationException(
                $"DSL 插件包 '{packageId}' 未在项目 References 中声明版本。");
        }

        if (string.IsNullOrWhiteSpace(entryAssembly))
        {
            throw new InvalidOperationException(
                $"DSL 插件包 '{packageId}' 的配置缺少 entryAssembly。");
        }

        if (string.IsNullOrWhiteSpace(entryType))
        {
            throw new InvalidOperationException(
                $"DSL 插件包 '{packageId}' 的配置缺少 entryType。");
        }

        var packageDirectory = ResolvePackageDirectory(packagesRoots, packageId, versionRange);
        var assemblyPath = Path.Combine(packageDirectory, entryAssembly);
        if (!File.Exists(assemblyPath))
        {
            throw new InvalidOperationException(
                $"DSL 插件包 '{packageId}' 中未找到入口程序集 '{entryAssembly}'（目录：{packageDirectory}）。");
        }

        var assembly = LoadSharedAssembly(assemblyPath);
        var type = assembly.GetType(entryType, throwOnError: false);
        if (type is null)
        {
            throw new InvalidOperationException(
                $"DSL 插件入口类型 '{entryType}' 未在程序集 '{assemblyPath}' 中找到。");
        }

        if (type.IsAbstract || !typeof(IDslPluginFactory).IsAssignableFrom(type))
        {
            throw new InvalidOperationException(
                $"DSL 插件入口类型 '{entryType}' 未实现 {nameof(IDslPluginFactory)}。");
        }

        if (Activator.CreateInstance(type) is not IDslPluginFactory factory)
        {
            throw new InvalidOperationException(
                $"DSL 插件入口类型 '{entryType}' 无法实例化，需提供公共无参构造函数。");
        }

        var descriptor = factory.Descriptor
                         ?? throw new InvalidOperationException(
                             $"DSL 插件入口类型 '{entryType}' 返回了空描述。");
        if (descriptor.ContractMajorVersion != DslPluginDescriptor.CurrentContractMajorVersion)
        {
            throw new InvalidOperationException(
                $"DSL 插件 '{descriptor.PluginId}' 的契约主版本为 {descriptor.ContractMajorVersion}，" +
                $"当前宿主只支持 {DslPluginDescriptor.CurrentContractMajorVersion}。");
        }

        return factory;
    }

    /// <summary>
    /// 在候选包根目录中选出满足版本范围的已安装包目录。
    /// </summary>
    public static string ResolvePackageDirectory(
        IEnumerable<string> packagesRoots,
        string packageId,
        string versionRange)
    {
        ArgumentNullException.ThrowIfNull(packagesRoots);

        var requirement = ParseRequirement(versionRange);
        var candidates = new List<(Version Version, string Directory)>();
        var allRoots = packagesRoots.ToList();
        var searchedRoots = allRoots.Where(root => !string.IsNullOrWhiteSpace(root)).Distinct().ToList();

        foreach (var root in searchedRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var directory in Directory.EnumerateDirectories(root, $"{packageId}@*"))
            {
                var name = Path.GetFileName(directory);
                var versionText = name[(packageId.Length + 1)..];
                if (Version.TryParse(versionText, out var version) &&
                    requirement.Satisfies(version))
                {
                    candidates.Add((version, directory));
                }
            }
        }

        if (candidates.Count == 0)
        {
            var roots = searchedRoots.Count == 0
                ? string.Join("、", allRoots)
                : string.Join("、", searchedRoots);
            throw new InvalidOperationException(
                $"未找到满足版本 '{versionRange}' 的已安装 DSL 插件包 '{packageId}'（搜索目录：{roots}）。" +
                "请先运行包还原/安装。");
        }

        return candidates
            .OrderByDescending(candidate => candidate.Version)
            .First()
            .Directory;
    }

    /// <summary>
    /// 宿主契约程序集；插件包里出现同名文件时不得从包目录加载，必须与宿主共享身份。
    /// </summary>
    private static readonly string[] HostContractAssemblyNames =
    [
        "Old8Lang.Runtime",
        "Old8Lang.Core",
        "Old8Lang.Syntax",
        "Old8Lang.Modules.Abstractions"
    ];

    private static readonly object DependencyProbeLock = new();
    private static readonly HashSet<string> DependencyProbeDirectories =
        new(StringComparer.OrdinalIgnoreCase);

    private static Assembly LoadSharedAssembly(string assemblyPath)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        var hostRuntime = typeof(IDslPluginFactory).Assembly;

        EnsureDependencyProbe(Path.GetDirectoryName(fullPath)!);

        var alreadyLoaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
            string.Equals(assembly.Location, fullPath, StringComparison.OrdinalIgnoreCase));
        var assembly = alreadyLoaded ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);

        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            if (!string.Equals(reference.Name, hostRuntime.GetName().Name, StringComparison.Ordinal))
            {
                continue;
            }

            var bound = AssemblyLoadContext.Default.LoadFromAssemblyName(reference);
            if (!ReferenceEquals(bound, hostRuntime))
            {
                throw new InvalidOperationException(
                    $"DSL 插件 '{fullPath}' 引用的 {reference.Name} 版本 {reference.Version} " +
                    $"未绑定到宿主程序集版本 {hostRuntime.GetName().Version}；" +
                    "契约程序集必须与宿主共享同一身份。");
            }
        }

        return assembly;
    }

    /// <summary>
    /// 为插件包目录注册依赖探针：默认加载上下文解析失败时，从该包目录加载随包附带的依赖。
    /// </summary>
    /// <remarks>
    /// 包目录只补充普通依赖；契约程序集由宿主提供，即使包里带了同名文件也不加载，
    /// 避免出现两套接口身份。已加载的程序集由默认上下文优先解析，探针不会覆盖。
    /// </remarks>
    private static void EnsureDependencyProbe(string packageDirectory)
    {
        lock (DependencyProbeLock)
        {
            if (!DependencyProbeDirectories.Add(packageDirectory))
            {
                return;
            }
        }

        AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
        {
            var simpleName = assemblyName.Name;
            if (string.IsNullOrEmpty(simpleName) ||
                HostContractAssemblyNames.Contains(simpleName, StringComparer.Ordinal))
            {
                return null;
            }

            var candidate = Path.Combine(packageDirectory, simpleName + ".dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };
    }

    private abstract class VersionRequirement
    {
        public abstract bool Satisfies(Version version);

        protected static Version Strip(Version version) =>
            new(version.Major, version.Minor, Math.Max(version.Build, 0));

        protected static int Compare(Version left, Version right) => Strip(left).CompareTo(Strip(right));
    }

    private sealed class ExactRequirement(Version expected) : VersionRequirement
    {
        public override bool Satisfies(Version version) => Compare(version, expected) == 0;
    }

    private sealed class CaretRequirement(Version minimum) : VersionRequirement
    {
        public override bool Satisfies(Version version)
        {
            if (Compare(version, minimum) < 0)
            {
                return false;
            }

            return minimum.Major > 0
                ? version.Major == minimum.Major
                : minimum.Minor > 0
                    ? version.Major == 0 && version.Minor == minimum.Minor
                    : version.Major == 0 && version.Minor == 0 && version.Build == minimum.Build;
        }
    }

    private sealed class TildeRequirement(Version minimum) : VersionRequirement
    {
        public override bool Satisfies(Version version) =>
            Compare(version, minimum) >= 0 &&
            version.Major == minimum.Major &&
            version.Minor == minimum.Minor;
    }

    private static VersionRequirement ParseRequirement(string versionRange)
    {
        var text = versionRange.Trim();
        if (text.StartsWith('^'))
        {
            return new CaretRequirement(ParseVersion(text[1..], versionRange));
        }

        if (text.StartsWith('~'))
        {
            return new TildeRequirement(ParseVersion(text[1..], versionRange));
        }

        if (text.Contains(' ') || text.Contains('>') || text.Contains('<') || text.Contains('*'))
        {
            throw new InvalidOperationException(
                $"DSL 插件版本范围 '{versionRange}' 暂不受支持；请使用精确版本、^ 或 ~ 范围。");
        }

        return new ExactRequirement(ParseVersion(text, versionRange));
    }

    private static Version ParseVersion(string text, string originalRange)
    {
        if (Version.TryParse(text.Trim(), out var version))
        {
            return version;
        }

        throw new InvalidOperationException(
            $"无法解析 DSL 插件版本范围 '{originalRange}'。");
    }
}
