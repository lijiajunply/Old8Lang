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
    /// 生成 Assert 静态方法调用的IL代码
    /// </summary>
    internal static Type GenerateAssertMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        // Assert静态方法调用，如Assert.True(condition)
        var methodName = instance.Id.IdName;

        // 映射方法名：支持 "True" 和 "AssertTrue" 两种形式
        var actualMethodName = methodName switch
        {
            "True" => "AssertTrue",
            "False" => "AssertFalse",
            "Equal" => "AssertEqual",
            "NotEqual" => "AssertNotEqual",
            "Null" => "AssertNull",
            "NotNull" => "AssertNotNull",
            "Greater" => "AssertGreater",
            "GreaterOrEqual" => "AssertGreaterOrEqual",
            "Less" => "AssertLess",
            "LessOrEqual" => "AssertLessOrEqual",
            "Contains" => "AssertContains",
            "NotContains" => "AssertNotContains",
            "StartsWith" => "AssertStartsWith",
            "EndsWith" => "AssertEndsWith",
            "Matches" => "AssertMatches",
            "ContainsItem" => "AssertContainsItem",
            "NotContainsItem" => "AssertNotContainsItem",
            "Empty" => "AssertEmpty",
            "NotEmpty" => "AssertNotEmpty",
            "Length" => "AssertLength",
            "Throws" => "AssertThrows",
            "NotThrows" => "AssertNotThrows",
            "InstanceOf" => "AssertInstanceOf",
            "NotInstanceOf" => "AssertNotInstanceOf",
            _ => methodName // 如果已经是 AssertXxx 形式，直接使用
        };

        // 收集参数类型
        var paramTypes = instance.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToList();

        // 从 AssertHelper 类中查找匹配的方法
        var assertMethod = typeof(AssertHelper).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == actualMethodName)
            .FirstOrDefault(m =>
            {
                var parameters = m.GetParameters();
                // 跳过可选参数
                var requiredParamCount = parameters.Count(p => !p.IsOptional);
                if (paramTypes.Count < requiredParamCount || paramTypes.Count > parameters.Length)
                    return false;

                // 检查参数类型是否兼容
                for (int i = 0; i < paramTypes.Count; i++)
                {
                    var expectedType = parameters[i].ParameterType;
                    var actualType = paramTypes[i];

                    // 如果期望的是 object 类型,任何类型都可以
                    if (expectedType == typeof(object))
                        continue;

                    // 如果类型完全匹配或者可以赋值
                    if (expectedType.IsAssignableFrom(actualType))
                        continue;

                    // 如果实际类型是 object，且期望是值类型，允许（我们将尝试拆箱）
                    if (actualType == typeof(object) && expectedType.IsValueType)
                        continue;

                    // string 形参接受任意实参：运行期按语言的显示规则转换，
                    // 例如 Assert.Contains("Error:", 捕获到的异常)。
                    if (expectedType == typeof(string))
                        continue;

                    return false;
                }

                return true;
            });

        if (assertMethod is not null)
        {
            // 加载参数,根据方法签名决定是否装箱
            var parameters = assertMethod.GetParameters();
            for (int i = 0; i < instance.Ids.Count; i++)
            {
                instance.Ids[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var idType = instance.Ids[i].Accept(new TypeInferenceVisitor(local));
                var paramType = parameters[i].ParameterType;

                // 如果参数类型是 object,且值是值类型,需要装箱
                if (paramType == typeof(object) && idType is not null && idType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, idType);
                }

                // 静态类型为 object 的实参可能是运行期语言值（如 Thread.Join 的结果）：
                // 先取出底层原生值，Assert.Equal("x", joinResult) 才能按字符串/数值比较。
                if (paramType == typeof(object) &&
                    (idType == typeof(object) || idType == typeof(LangValueType)))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
                }

                // 如果参数类型是值类型,且栈上是 object,需要拆箱
                if (paramType.IsValueType && idType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, paramType);
                }

                // string 形参但实参不是 string：先装箱再按语言的显示规则转成字符串
                if (paramType == typeof(string) && idType != typeof(string))
                {
                    if (idType is { IsValueType: true })
                    {
                        ilGenerator.Emit(OpCodes.Box, idType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Runtime.VMValueFormatter).GetMethod(
                            nameof(Runtime.VMValueFormatter.ToDisplayString))!);
                }
            }

            // 未显式传入的可选参数必须补上默认值：
            // C# 的可选参数在 IL 层面仍是完整形参（如 AssertHelper.AssertEqual 的 message），
            // 只压入实际实参会让 call 的栈深度不足，生成无效 IL。
            for (var i = instance.Ids.Count; i < parameters.Length; i++)
            {
                var optionalParamType = parameters[i].ParameterType;
                if (optionalParamType.IsValueType)
                {
                    var defaultLocal = ilGenerator.DeclareLocal(optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloca, defaultLocal);
                    ilGenerator.Emit(OpCodes.Initobj, optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloc, defaultLocal);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldnull);
                }
            }

            ilGenerator.Emit(OpCodes.Call, assertMethod);

            // 处理 void 返回类型
            // void 方法不会在栈上留下任何值，直接返回 void 类型
            // IL 验证器会正确处理这种情况
            return assertMethod.ReturnType;
        }

        throw new InvalidOperationError(operation, $"Assert方法 '{methodName}' 未找到",
            $"无法在 AssertHelper 类中找到方法 '{actualMethodName}'，参数类型: {string.Join(", ", paramTypes.Select(t => t.Name))}");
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
    /// 编译 TestRunner 静态方法调用：把实参按序求值并包装成语言值列表，
    /// 再直接调用 <see cref="TestRunnerClassLangValue"/> 上对应的静态实现。
    /// </summary>
    /// <remarks>
    /// 解释器/VM 都按语言值分派；IL 里若把 <c>TestRunner</c> 当作 CLR 类型反射，
    /// 运行期会报 <c>System.RuntimeType.&lt;方法&gt; not found</c>。
    /// 命名实参在解释器里被忽略（按位置参数个数校验），这里保持一致，仅使用位置实参。
    /// </remarks>
    internal static Type GenerateTestRunnerStaticMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        var methodName = instance.Id.IdName;
        if (!TestRunnerMethodNames.Contains(methodName))
        {
            throw new InvalidOperationError(operation,
                $"TestRunner 静态方法 '{methodName}' 未在 IL 模式实现");
        }

        var invokeMethod = typeof(TestRunnerClassLangValue).GetMethod(
            nameof(TestRunnerClassLangValue.InvokeFromIl),
            [typeof(string), typeof(List<LangValueType>), typeof(SourcePosition)])!;

        var listType = typeof(List<LangValueType>);
        var listAddMethod = listType.GetMethod(nameof(List<LangValueType>.Add), [typeof(LangValueType)])!;
        var wrapMethod = typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap), [typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listType.GetConstructor(Type.EmptyTypes)!);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Call, wrapMethod);
            ilGenerator.Emit(OpCodes.Callvirt, listAddMethod);
        }

        ilGenerator.Emit(OpCodes.Ldstr, methodName);
        ilGenerator.Emit(OpCodes.Ldloc, listLocal);

        var positionLocal = ilGenerator.DeclareLocal(typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloca, positionLocal);
        ilGenerator.Emit(OpCodes.Initobj, typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloc, positionLocal);

        ilGenerator.Emit(OpCodes.Call, invokeMethod);
        return typeof(LangValueType);
    }

    private static readonly HashSet<string> TestRunnerMethodNames =
    [
        "Describe", "It", "Test", "RunAll", "RunSuite", "RunTest", "Clear",
        "GetSuiteCount", "GetTestCount", "PrintSummary", "PrintDetailed",
        "RunAllWithReport", "GetStatistics"
    ];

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
