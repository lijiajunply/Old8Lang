using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Thread;

/// <summary>
/// Thread.IsAlive() - 检查线程是否正在运行
/// </summary>
public class ThreadIsAliveMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsAlive", "isAlive", "isalive"];
    public override Type TargetType => typeof(ThreadLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var thread = (ThreadLangValue)instance;
        return new BoolLangValue(thread.IsAlive());
    }

    /// <summary>
    /// IL 模式的辅助方法：线程是否仍在运行。
    /// </summary>
    public static bool IsAliveHelper(LangValueType instance)
    {
        if (instance is not ThreadLangValue thread)
        {
            throw new ArgumentException($"实例必须是线程，实际是 {instance.GetType().Name}");
        }

        return thread.IsAlive();
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is System.Threading.Thread thread)
        {
            return thread.IsAlive;
        }
        throw new ArgumentException("实例必须是 Thread 类型");
    }
}
