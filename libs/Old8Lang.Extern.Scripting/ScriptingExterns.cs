using Old8Lang.AST.Statement;
using Old8Lang.ExternProviders;

namespace Old8Lang.Extern.Scripting;

/// <summary>
/// 脚本外部提供器（Python / JavaScript）的组合根注册入口。
/// </summary>
public static class ScriptingExterns
{
    /// <summary>
    /// 向指定注册表注册脚本提供者、虚拟机脚本调用器与 Python 运行时清理钩子。
    /// 重复调用幂等。
    /// </summary>
    /// <param name="registry">宿主外部提供者注册表。</param>
    public static void Register(IExternProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.RegisterProvider(ExternType.PythonScript, static () => new PythonProvider(ExternType.PythonScript));
        registry.RegisterProvider(ExternType.PythonModule, static () => new PythonProvider(ExternType.PythonModule));
        registry.RegisterProvider(ExternType.JavaScript, static () => new JavaScriptProvider());

        var invoker = new ScriptingExternInvoker();
        registry.RegisterScriptInvoker(ExternType.PythonScript, invoker);
        registry.RegisterScriptInvoker(ExternType.PythonModule, invoker);
        registry.RegisterScriptInvoker(ExternType.JavaScript, invoker);

        registry.RegisterShutdownHook(PythonProvider.Shutdown);
    }
}
