using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.Thread;

/// <summary>
/// Thread.WithTimeout(timeoutMs) - 为线程添加超时限制
/// </summary>
public class ThreadWithTimeoutMethod : BaseInstanceMethod
{
    public override string[] Names => ["WithTimeout", "withTimeout"];
    public override Type TargetType => typeof(ThreadLangValue);
    public override string[] ParameterNames => ["timeoutMs"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var thread = (ThreadLangValue)instance;
        var timeoutParam = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (timeoutParam is not IntLangValue timeout)
        {
            throw new TypeError(position, "int", timeoutParam.TypeToString());
        }

        return thread.WithTimeout(timeout.Value);
    }

    /// <summary>
    /// IL 模式的辅助方法：给线程加超时。
    /// </summary>
    public static ThreadLangValue WithTimeoutHelper(LangValueType instance, LangValueType timeoutMs)
    {
        if (instance is not ThreadLangValue thread)
        {
            throw new ArgumentException($"实例必须是线程，实际是 {instance.GetType().Name}");
        }

        return thread.WithTimeout((int)IlValueBridge.ToInt64(timeoutMs));
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(ThreadLangValue);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // VM 线程模型已在 2026-10-10 补齐：VM 的线程是 VMThreadLangValue，与本方法的 TargetType 不同构。
        throw new NotSupportedException(
            "Thread.WithTimeout 在 VM 模式下不可用：VM 的线程是 VMThreadLangValue（线程 id + ResourceManager），没有超时原语");
    }
}
