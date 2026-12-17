using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.Task;

/// <summary>
/// Task.WithTimeout(timeout) - 给任务等待加超时（毫秒整数或 TimeSpan 时长）。
/// </summary>
public class TaskWithTimeoutMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["WithTimeout", "withTimeout"];
    public override Type TargetType => typeof(TaskLangValue);
    public override string[]? ParameterNames => ["timeout"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var task = (TaskLangValue)instance;
        var timeout = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return TaskAdvancedRuntime.WithTimeout(task, timeout, position);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);

        var helper = typeof(TaskWithTimeoutMethod).GetMethod(nameof(WithTimeoutHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        ilGenerator.Emit(OpCodes.Call, helper!);
    }

    public static Task<object?> WithTimeoutHelper(LangValueType instance, LangValueType timeout)
    {
        if (instance is not TaskLangValue task)
            throw new ArgumentException($"WithTimeout 方法的实例必须是 Task，实际是 {instance.GetType().Name}");

        var result = TaskAdvancedRuntime.WithTimeout(task, timeout, new SourcePosition());
        return WaitForNativeAsync(result);
    }

    private static async Task<object?> WaitForNativeAsync(TaskLangValue task)
    {
        var value = await task.Task;
        return IlValueBridge.Unwrap(value);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(Task<object>);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is not TaskLangValue task)
            throw new ArgumentException("WithTimeout 方法的实例必须是 TaskLangValue 类型");

        var timeout = arguments[0] as LangValueType ?? LangValueType.ObjToValue(arguments[0]);
        return TaskAdvancedRuntime.WithTimeout(task, timeout, new SourcePosition());
    }
}
