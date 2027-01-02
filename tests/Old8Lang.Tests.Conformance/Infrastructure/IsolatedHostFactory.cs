using Old8Lang.Hosting;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Conformance.Infrastructure;

public sealed partial record ConformanceCase
{
    /// <summary>显式的用例级测试模块；每次宿主创建均重新注册，不进入进程默认目录。</summary>
    public IReadOnlyList<StandardLibraryModuleDescriptor> HostModules { get; init; } = [];
}

/// <summary>创建带官方模块与可选用例级模块的隔离宿主，不修改进程默认目录。</summary>
public static class IsolatedHostFactory
{
    public static Old8Host CreateHost(HeadlessGuiDesktop? desktop = null,
        IReadOnlyList<StandardLibraryModuleDescriptor>? modules = null)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.UseExternProviders(Old8Lang.Extern.Scripting.ScriptingExterns.Register);
        builder.UseGuiDesktop(desktop ?? new HeadlessGuiDesktop());
        builder.RegisterDsl(Shared.Dsl.EchoDslPluginFactory.Instance);
        builder.RegisterDsl(Shared.Dsl.StatsDslPluginFactory.Instance);
        builder.RegisterDsl(Shared.Dsl.DiagnosticsDslPluginFactory.Instance);
        if (modules is not null)
        {
            foreach (var module in modules)
                builder.Register(module);
        }
        return builder.Build();
    }
}
