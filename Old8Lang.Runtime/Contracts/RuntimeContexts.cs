using System.Runtime.CompilerServices;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 运行上下文的构造与兼容桥接。
/// 解释器路径的上下文就是 <see cref="VariateManager"/> 本身；无解释器路径使用轻量宿主上下文。
/// </summary>
public static class RuntimeContexts
{
    private static readonly ConditionalWeakTable<IRuntimeContext, VariateManager> BridgeManagers = new();

    /// <summary>
    /// 创建或取得与指定标准库目录关联的运行上下文。
    /// </summary>
    public static IRuntimeContext From(StandardLibraryCatalog standardLibraries, ILangInterpreter? interpreter = null)
    {
        ArgumentNullException.ThrowIfNull(standardLibraries);
        return interpreter is not null ? interpreter.Manager : new HostRuntimeContext(standardLibraries);
    }

    /// <summary>
    /// 取得一个与任何会话隔离的空目录上下文。
    /// </summary>
    public static IRuntimeContext CreateIsolated() => new HostRuntimeContext(StandardLibraryCatalog.Empty);

    /// <summary>
    /// 创建与解释器作用域隔离、但保留解释器关联的运行上下文（编译期标准库探测等）。
    /// </summary>
    public static IRuntimeContext CreateDetached(StandardLibraryCatalog standardLibraries, ILangInterpreter? interpreter = null)
    {
        ArgumentNullException.ThrowIfNull(standardLibraries);
        return new HostRuntimeContext(standardLibraries)
        {
            Interpreter = interpreter,
            SourcePath = interpreter?.Manager?.Path ?? string.Empty,
            DslPlugins = interpreter?.Manager?.DslPlugins ?? Old8Lang.Runtime.Dsl.DslPluginDirectory.Empty
        };
    }

    /// <summary>
    /// 将运行上下文桥接为仍需解释器作用域的内部实现可用的变量管理器。
    /// 解释器上下文直接返回自身；其它上下文返回按上下文缓存、共享标准库目录的轻量桥接管理器。
    /// </summary>
    internal static VariateManager ToLegacyManager(this IRuntimeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context is VariateManager manager)
        {
            return manager;
        }

        return BridgeManagers.GetValue(context, static ctx => new VariateManager
        {
            StandardLibraries = ctx.StandardLibraries,
            Interpreter = ctx.Interpreter,
            DslPlugins = ctx.DslPlugins,
            Path = ctx.SourcePath
        });
    }

    private sealed class HostRuntimeContext(StandardLibraryCatalog standardLibraries) : IRuntimeContext
    {
        public StandardLibraryCatalog StandardLibraries { get; } = standardLibraries;

        public ILangInterpreter? Interpreter { get; init; }

        public TypeAnnotationManager? TypeSystem => field ??= new TypeAnnotationManager(this);

        public string SourcePath { get; init; } = string.Empty;

        public Old8Lang.Runtime.Dsl.DslPluginDirectory DslPlugins { get; init; } =
            Old8Lang.Runtime.Dsl.DslPluginDirectory.Empty;

        public TextWriter Out => ExecutionOutput.Out;

        public TextWriter Error => ExecutionOutput.Error;

        public CancellationToken CancellationToken => CancellationToken.None;
    }
}
