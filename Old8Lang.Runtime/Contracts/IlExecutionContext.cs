using Old8Lang.Interpreter;

namespace Old8Lang.Runtime.Contracts;

/// <summary>Roslyn 编译模块执行时传入的实例级上下文。</summary>
public sealed class IlExecutionContext
{
    public IlExecutionContext(ILangInterpreter interpreter, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(interpreter);
        Interpreter = interpreter;
        Manager = interpreter.Manager;
        SourcePath = sourcePath ?? string.Empty;
    }

    /// <summary>当前宿主解释器。</summary>
    public ILangInterpreter Interpreter { get; }

    /// <summary>当前变量管理器（顶层全局回写目标）。</summary>
    public VariateManager Manager { get; }

    /// <summary>入口源码路径（用于诊断）。</summary>
    public string SourcePath { get; }

    /// <summary>当前执行上下文的标准输出。</summary>
    public TextWriter Out => ExecutionOutput.Out;

    /// <summary>当前执行上下文的标准错误输出。</summary>
    public TextWriter Error => ExecutionOutput.Error;
}
