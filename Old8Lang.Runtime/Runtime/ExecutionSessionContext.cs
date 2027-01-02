using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 把当前原生调用上下文解析成稳定的“执行会话”键，供标准库按会话隔离状态（如 Log 配置、测试装饰器登记）。
/// 同一轮脚本执行（解释器、IL、虚拟机）得到同一个键；不同执行会话（不同解释器 / 虚拟机实例）互不共享。
/// </summary>
public static class ExecutionSessionContext
{
    private static readonly object FallbackKey = new();

    public static object ResolveKey()
    {
        // VM 路径优先使用 VirtualMachine 自身的稳定会话标识：
        // 顶层执行、原生回调与 TestRunner 的 @test 钩子可能处于不同的原生调用上下文，
        // 但都绑定到同一个 VM 实例，必须共享 Log 等会话状态。
        if (VMContext.CurrentVM?.SessionKey is { } vmSessionKey)
            return vmSessionKey;

        var context = NativeCallContext.Current;
        if (context is not null and not InterpreterNativeCallContext)
            return context;

        var manager = VariateManager.CurrentNativeCallManager ?? RuntimeGlobalWriter.CurrentManager;
        if (manager is not null)
        {
            if (manager.Interpreter is { } interpreter)
                return interpreter;
            // 克隆变量管理器共享全局帧字典；用全局帧对象作为同一解释器会话的稳定标识。
            if (manager.Scopes.Count > 0)
                return manager.Scopes[0];
            return manager;
        }

        if (context is not null)
            return context;

        return VMContext.CurrentVM as object ?? FallbackKey;
    }
}
