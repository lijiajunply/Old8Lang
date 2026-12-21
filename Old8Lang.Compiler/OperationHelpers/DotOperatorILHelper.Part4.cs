using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using System.Collections;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.OperationHelpers;

static partial class DotOperatorILHelper
{
    internal static bool ParametersMatch(ParameterInfo[] parameters, Type[] argumentTypes)
    {
        if (parameters.Length != argumentTypes.Length)
        {
            return false;
        }

        return parameters.Zip(argumentTypes).All(pair =>
            pair.First.ParameterType == pair.Second ||
            pair.First.ParameterType.IsAssignableFrom(pair.Second) ||
            pair.Second == typeof(object));
    }

    /// <summary>
    /// 按类定义时登记的默认值表达式解析可省略尾部实参或带命名实参的类方法调用。
    /// 返回按形参顺序排好的完整实参列表；找不到可用重载时返回 null。
    /// </summary>
    private static (MethodInfo Method, LangExpression[] Arguments, List<Type> ArgumentTypes)?
        ResolveCallWithDefaults(Type targetType, Instance instance, LocalManager local, bool isStatic)
    {
        // CreateType 之前无法可靠枚举方法；类体内调用仍走预登记方法表。
        if (targetType is TypeBuilder)
        {
            return null;
        }

        var positional = instance.Ids;
        var named = instance.NamedArgs;
        var providedCount = positional.Count + named.Count;
        var flags = BindingFlags.Public | (isStatic ? BindingFlags.Static | BindingFlags.FlattenHierarchy : BindingFlags.Instance);

        foreach (var candidate in targetType.GetMethods(flags))
        {
            if (candidate.Name != instance.Id.IdName)
            {
                continue;
            }

            var parameters = candidate.GetParameters();
            if (parameters.Length < providedCount)
            {
                continue;
            }

            if (!local.TryGetClassMethodDefaults(targetType, instance.Id.IdName, parameters.Length,
                    out var defaults))
            {
                continue;
            }

            var slots = new LangExpression?[parameters.Length];
            for (var i = 0; i < positional.Count; i++)
            {
                slots[i] = positional[i];
            }

            var orderValid = true;
            foreach (var namedArg in named)
            {
                var index = Array.FindIndex(parameters, parameter => parameter.Name == namedArg.Name);
                if (index < 0 || slots[index] is not null)
                {
                    orderValid = false;
                    break;
                }

                slots[index] = namedArg.Value;
            }

            if (!orderValid)
            {
                continue;
            }

            var complete = true;
            for (var i = 0; i < parameters.Length; i++)
            {
                slots[i] ??= defaults[i];
                if (slots[i] is null)
                {
                    complete = false;
                    break;
                }
            }

            if (!complete)
            {
                continue;
            }

            var arguments = slots.Select(slot => slot!).ToArray();
            var argumentTypes = new List<Type>(arguments.Length);
            for (var i = 0; i < arguments.Length; i++)
            {
                var argumentType = arguments[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

                // 显式提供的实参必须能落到对应形参；尾部默认值在调用点求值，不做静态过滤。
                if (i < positional.Count &&
                    parameters[i].ParameterType != typeof(object) &&
                    argumentType != typeof(object) &&
                    !parameters[i].ParameterType.IsAssignableFrom(argumentType))
                {
                    complete = false;
                    break;
                }

                argumentTypes.Add(argumentType);
            }

            if (!complete)
            {
                continue;
            }

            return (candidate, arguments, argumentTypes);
        }

        return null;
    }


    /// <summary>
    /// 生成 Task 静态方法调用的IL代码
    /// </summary>
    /// <remarks>
    /// 实参由各分支自己求值：不同静态方法的形参个数与类型不同，
    /// 在分派前统一压栈会让「不需要实参的分支」留下未消费的栈值
    /// （<c>Task.Run</c>/<c>Task.StartNew</c> 会多压一个值，
    /// <c>WhenAll</c>/<c>WhenAny</c> 则会把同一个实参压两遍），生成无效 IL。
    /// </remarks>
    internal static Type GenerateTaskStaticMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // Task静态方法调用，如Task.Delay(100)
        var methodName = instance.Id.IdName;

        return methodName switch
        {
            "Delay" => GenerateTaskDelay(instance, ilGenerator, local),
            "FromResult" => GenerateTaskFromResult(instance, ilGenerator, local),
            "FromException" => GenerateTaskFromException(instance, ilGenerator, local),
            "Run" => GenerateTaskRun(instance, ilGenerator, local),
            "StartNew" => GenerateTaskStartNew(instance, ilGenerator, local),
            "Retry" => GenerateTaskRetry(instance, ilGenerator, local),
            "WhenAll" => GenerateTaskWhenAll(instance, ilGenerator, local),
            "WhenAny" => GenerateTaskWhenAny(instance, ilGenerator, local),
            "WaitAll" => GenerateTaskWaitAll(instance, ilGenerator, local),
            "WaitAny" => GenerateTaskWaitAny(instance, ilGenerator, local),
            "Completed" => GenerateTaskCompleted(instance, ilGenerator),
            // 未知的 Task 静态方法不能「什么都不发射却声明返回 Task<object>」：
            // 那样调用方会按有一个返回值来用栈，生成无效 IL。
            _ => throw new InvalidOperationError(instance,
                $"Task 静态方法 '{methodName}' 未在 IL 模式实现",
                "可用方法：Delay、FromResult、FromException、Run、StartNew、WhenAll、WhenAny、WaitAll、WaitAny、Completed")
        };
    }

    /// <summary>
    /// 按顺序求值实参，返回每个实参的静态类型。
    /// </summary>
    private static List<Type> EmitTaskArguments(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = new List<Type>();
        foreach (var instanceId in instance.Ids)
        {
            instanceId.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            paramTypes.Add(instanceId.Accept(new TypeInferenceVisitor(local)) ?? typeof(object));
        }

        return paramTypes;
    }



    /// <summary>
    /// 把栈顶实参转换成形参期望的类型；无法静态确定时保持原样。
    /// </summary>
    private static void EmitTaskArgumentConversion(ILGenerator ilGenerator, Type actualType, Type expectedType)
    {
        if (actualType == expectedType) return;

        if (expectedType == typeof(object))
        {
            if (actualType.IsValueType) ilGenerator.Emit(OpCodes.Box, actualType);
            return;
        }

        if (expectedType == typeof(CancellationToken) &&
            (actualType == typeof(CancellationTokenLangValue) || actualType == typeof(object)))
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Runtime.IlSupport.IlCompletionSourceHelper)
                    .GetMethod(nameof(Old8Lang.Runtime.IlSupport.IlCompletionSourceHelper.ToCancellationToken))!);
            return;
        }

        if (actualType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, expectedType);
            return;
        }

        if (expectedType == typeof(int) &&
            actualType is { IsValueType: true } &&
            actualType != typeof(bool) && actualType != typeof(char))
        {
            ilGenerator.Emit(OpCodes.Conv_I4);
            return;
        }

        if (expectedType == typeof(double) && actualType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Conv_R8);
        }
    }

    /// <summary>
    /// 生成 Task.Delay 的IL代码
    /// </summary>
    internal static Type GenerateTaskDelay(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 调用 Task.Delay(int)
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(Task).GetMethod("Delay", [typeof(int)])!);
            return typeof(Task);
        }

        if (paramTypes.Count == 2)
        {
            // 调用 Task.Delay(int, CancellationToken)
            EmitTaskArgumentConversion(ilGenerator, paramTypes[1], typeof(CancellationToken));
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(Task).GetMethod("Delay",
                [typeof(int), typeof(CancellationToken)])!);
            return typeof(Task);
        }

        // 参数个数不匹配：实参已经求值，先平衡栈再退化成已完成的 Task。
        for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
        EmitCompletedTaskFromNull(ilGenerator);
        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 Task.FromResult 的IL代码
    /// </summary>
    internal static Type GenerateTaskFromResult(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 统一实例化为 Task.FromResult<object>(object)：
            // 形参是 object，值类型实参必须先装箱。漏掉 box 会让栈上的 int
            // 直接当 object 传入，生成无效 IL。
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(object));

            var fromResultMethod = typeof(Task)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m is { Name: "FromResult", IsGenericMethodDefinition: true });
            fromResultMethod = fromResultMethod.MakeGenericMethod(typeof(object));
            ilGenerator.Emit(OpCodes.Call, fromResultMethod);
        }
        else
        {
            for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

} 
