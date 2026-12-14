namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// 进程默认的 DSL 插件目录（兼容边界）。
/// </summary>
/// <remarks>
/// 与 <see cref="ModuleSystem.StandardLibrary.StandardLibraryRegistry"/> 同理：新的嵌入式宿主
/// 应通过 Hosting 组合根显式注册插件并传入冻结目录；此静态入口仅用于 CLI、语言服务器与
/// 尚未迁移的构造器。宿主创建的执行实例不读取此目录作为回退。
/// </remarks>
public static class DslPluginRegistry
{
    private static DslPluginDirectory _defaultDirectory = DslPluginDirectory.Empty;

    /// <summary>当前默认插件目录。</summary>
    public static DslPluginDirectory DefaultDirectory => Volatile.Read(ref _defaultDirectory);

    /// <summary>替换默认插件目录。仅应用组合根应调用此方法。</summary>
    /// <param name="directory">要安装的目录（应为冻结目录）。</param>
    public static void SetDefaultDirectory(DslPluginDirectory directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        Interlocked.Exchange(ref _defaultDirectory, directory);
    }
}
