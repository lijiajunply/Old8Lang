using Old8Lang.Runtime.Dsl;

namespace Old8Lang.Hosting;

/// <summary>
/// 按持久化依赖描述装配 DSL 插件，供 CLI 与持久化产物启动路径共用。
/// </summary>
public static class DslPluginInstaller
{
    /// <summary>
    /// 依次加载并注册插件工厂；实现 <see cref="IDslPluginModuleProvider"/> 的工厂会同时导出模块。
    /// </summary>
    /// <param name="builder">目标宿主构建器。</param>
    /// <param name="dependencies">插件包依赖。</param>
    /// <param name="packageRoots">已还原包的候选根目录。</param>
    public static void Register(
        Old8HostBuilder builder,
        IEnumerable<DslPluginDependency> dependencies,
        IEnumerable<string> packageRoots)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentNullException.ThrowIfNull(packageRoots);
        var roots = packageRoots.ToArray();

        foreach (var dependency in dependencies)
        {
            builder.RegisterDsl(DslPluginLoader.Load(
                roots,
                dependency.PackageId,
                dependency.Version,
                dependency.EntryAssembly,
                dependency.EntryType));
        }
    }

    /// <summary>项目本地包目录与全局包目录。</summary>
    public static string[] DefaultPackageRoots(string projectRoot) =>
    [
        Path.Combine(projectRoot, "packages"),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".old8lang",
            "packages")
    ];
}
