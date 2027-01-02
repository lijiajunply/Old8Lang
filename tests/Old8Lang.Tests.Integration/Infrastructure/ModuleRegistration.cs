using System.Runtime.CompilerServices;
using Old8Lang.Extern.Scripting;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Tests.Integration.ProjectSystem;

namespace Old8Lang.Tests.Integration.Infrastructure;

/// <summary>本测试程序集显式安装官方模块目录；Shared 不承担该职责。</summary>
internal static class ModuleRegistration
{
    [ModuleInitializer]
    internal static void RegisterOfficialModules()
    {
        // 控制台中断辅助进程只使用基础类库，不装配模块。
        if (!WindowsConsoleInterruptHelper.IsCurrentProcess) InstallOfficialModules();
    }

    // 不内联，避免辅助进程为编译初始化器而加载模块程序集。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InstallOfficialModules()
    {
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();
    }
}
