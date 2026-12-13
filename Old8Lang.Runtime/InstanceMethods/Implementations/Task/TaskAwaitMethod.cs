using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.Task;

/// <summary>
/// Task.Await() - 等待任务完成并返回结果（阻塞）
/// </summary>
public class TaskAwaitMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["Await", "await", "Wait", "wait"];
    public override Type TargetType => typeof(TaskLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var task = (TaskLangValue)instance;
        return task.Await();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var instanceType = instance.Accept(new TypeInferenceVisitor(local));
        if (instanceType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, instanceType);
        }

        var helperMethod = typeof(TaskAwaitMethod).GetMethod(
            nameof(AwaitAnyTaskHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
            [typeof(object)]);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static object? AwaitHelper(Task<object> task)
    {
        return AwaitAnyTaskHelper(task);
    }

    public static object? AwaitAnyTaskHelper(object? taskObj)
    {
        try
        {
            switch (taskObj)
            {
                case null:
                    throw new ArgumentNullException(nameof(taskObj), "无法对 null 调用 Await()");
                case TaskLangValue taskLangValue:
                {
                    var awaited = taskLangValue.Await();
                    // 无返回值的任务（如 Task.Delay）在语言层是 VoidLangValue；
                    // 解包成原生 null 会让后续 ToStr()/字符串拼接与解释器不一致。
                    return awaited is VoidLangValue ? VoidLangValue.Instance : IlValueBridge.Unwrap(awaited);
                }
                case Task<object> objectTask:
                    return objectTask.GetAwaiter().GetResult();
                case System.Threading.Tasks.Task nativeTask:
                {
                    nativeTask.GetAwaiter().GetResult();
                    var taskType = nativeTask.GetType();
                    if (taskType.IsGenericType)
                    {
                        var resultProp = taskType.GetProperty("Result");
                        if (resultProp != null)
                        {
                            // 排除 VoidTaskResult（非泛型 Task 的内部状态机结果类型）
                            if (resultProp.PropertyType.Name == "VoidTaskResult")
                            {
                                return VoidLangValue.Instance;
                            }
                            return resultProp.GetValue(nativeTask);
                        }
                    }

                    return VoidLangValue.Instance;
                }
                default:
                    throw new ArgumentException($"Await 方法的实例必须是 Task 类型，实际为 {taskObj.GetType().Name}");
            }
        }
        catch (AggregateException aggEx)
        {
            var innerException = aggEx.InnerException ?? aggEx;
            throw innerException;
        }
        catch (System.Reflection.TargetInvocationException tie) when (tie.InnerException != null)
        {
            throw tie.InnerException;
        }
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // 字节码模式求值栈上放的是 TaskLangValue（OpCode.CallAsync 与 Task.* 静态方法都产出它），
        // 不是底层的 Task<object>。两者都要支持，否则 t.Wait() / t.Await() 会报“实例必须是 Task<object> 类型”。
        if (instance is TaskLangValue taskLangValue)
        {
            return taskLangValue.Await();
        }

        if (instance is Task<object> task)
        {
            try
            {
                return task.Result;
            }
            catch (AggregateException aggEx)
            {
                var innerException = aggEx.InnerException ?? aggEx;
                throw innerException;
            }
        }

        throw new ArgumentException("实例必须是 TaskLangValue 或 Task<object> 类型");
    }
}
