using System.Text.Json;
using Old8Lang.Runtime.Dsl;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Hosting;

/// <summary>
///     持久化 IL 产物的宿主启动入口。
/// </summary>
/// <remarks>
///     产物中嵌入编译时的插件包依赖描述；新进程据此从已还原包目录装配插件与导出模块，
///     再安装运行期上下文。缺少包时不回退到静态全局表，直接给出配置错误并退出。
/// </remarks>
public static class DslArtifactBootstrap
{
    /// <summary>
    ///     初始化产物进程的宿主上下文。由生成的 IL <c>Main</c> 在业务代码前调用。
    /// </summary>
    /// <param name="sourceDirectory">编译时源文件所在目录（包解析基准）。</param>
    /// <param name="dependenciesJson">嵌入的 <see cref="DslPluginDependency" /> 列表 JSON。</param>
    public static void Initialize(string sourceDirectory, string dependenciesJson)
    {
        try
        {
            var dependencies = string.IsNullOrWhiteSpace(dependenciesJson)
                ? []
                : JsonSerializer.Deserialize<List<DslPluginDependency>>(dependenciesJson) ?? [];
            var root = string.IsNullOrWhiteSpace(sourceDirectory)
                ? Environment.CurrentDirectory
                : sourceDirectory;

            var builder = new Old8HostBuilder();
            DslPluginInstaller.Register(builder, dependencies, DslPluginInstaller.DefaultPackageRoots(root));

            var host = builder.Build();
            host.InstallAsDefault();

            var interpreter = host.CreateInterpreter();
            RuntimeGlobalWriter.InstallContext(interpreter.Manager);
        }
        catch (Exception exception) when (exception is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            Console.Error.WriteLine($"错误: DSL 插件配置无效: {exception.Message}");
            Environment.Exit(1);
        }
    }
}
