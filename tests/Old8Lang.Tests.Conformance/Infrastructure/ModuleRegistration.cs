using System.Runtime.CompilerServices;
using Old8Lang.Extern.Scripting;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>本测试程序集显式安装官方模块目录；Shared 不承担该职责。</summary>
internal static class ModuleRegistration
{
    [ModuleInitializer]
    internal static void RegisterOfficialModules()
    {
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();
    }
}
