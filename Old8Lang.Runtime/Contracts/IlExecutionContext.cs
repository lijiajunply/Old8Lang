using Old8Lang.Interpreter;

namespace Old8Lang.Runtime.Contracts;

/// <summary>Roslyn 编译模块执行时传入的实例级上下文。</summary>
public sealed class IlExecutionContext
{
    /// <summary>
    /// 兼容入口：从解释器取得运行上下文与全局存储。
    /// </summary>
    public IlExecutionContext(ILangInterpreter interpreter, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(interpreter);
        Interpreter = interpreter;
        Context = interpreter.Manager;
        Globals = interpreter.Manager;
        SourcePath = sourcePath ?? string.Empty;
    }

    /// <summary>
    /// 上下文驱动入口：执行只依赖运行上下文与全局存储契约。
    /// </summary>
    public IlExecutionContext(IRuntimeContext context, IModuleGlobalStore globals, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(globals);
        Context = context;
        Globals = globals;
        SourcePath = sourcePath ?? string.Empty;
    }

    /// <summary>兼容路径下的宿主解释器（上下文驱动入口为 null）。</summary>
    public ILangInterpreter? Interpreter { get; }

    /// <summary>当前运行上下文。</summary>
    public IRuntimeContext Context { get; }

    /// <summary>当前全局存储（顶层全局回写目标）。</summary>
    public IModuleGlobalStore Globals { get; }

    /// <summary>入口源码路径（用于诊断）。</summary>
    public string SourcePath { get; }

    /// <summary>当前执行上下文的标准输出。</summary>
    public TextWriter Out => Context.Out;

    /// <summary>当前执行上下文的标准错误输出。</summary>
    public TextWriter Error => Context.Error;
}
