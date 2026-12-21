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

namespace Old8Lang.AST.Expression.OperationHelpers;

static partial class DotOperatorILHelper
{
    /// <summary>
    /// 生成 Task.FromException 的IL代码
    /// </summary>
    internal static Type GenerateTaskFromException(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 先按解释器语义转成 Exception（允许传字符串），再调用 FromException<object>
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(object));

            ilGenerator.Emit(OpCodes.Call, typeof(TaskHelper).GetMethod(nameof(TaskHelper.ToException))!);

            var fromExceptionMethod = typeof(Task)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m is { Name: "FromException", IsGenericMethodDefinition: true });
            fromExceptionMethod = fromExceptionMethod.MakeGenericMethod(typeof(object));
            ilGenerator.Emit(OpCodes.Call, fromExceptionMethod);
        }
        else
        {
            for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 <c>Task.FromResult&lt;object&gt;(null)</c> 作为已完成任务。
    /// </summary>
    private static void EmitCompletedTaskFromNull(ILGenerator ilGenerator)
    {
        var fromResultMethod = typeof(Task)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m is { Name: "FromResult", IsGenericMethodDefinition: true });
        fromResultMethod = fromResultMethod.MakeGenericMethod(typeof(object));
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Call, fromResultMethod);
    }

    /// <summary>
    /// 发射 <c>Task.Factory.StartNew</c> 可选第二实参的求值与类型校验：
    /// 值求出后交给 <see cref="EnsureTaskSchedulerArgument"/> 判定，非 TaskScheduler 抛 TYPE_ERROR。
    /// </summary>
    private static void EmitTaskSchedulerArgumentCheck(LangExpression expression, ILGenerator ilGenerator,
        LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = expression.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(EnsureTaskSchedulerArgument))!);
    }

    /// <summary>
    /// 生成 Task.Run 的IL代码
    /// </summary>
    internal static Type GenerateTaskRun(Instance instance, ILGenerator ilGenerator, LocalManager local)
        => EmitTaskStartFunction(instance, ilGenerator, local);

    /// <summary>
    /// 生成 Task.Retry(factory, attempts, delay, shouldRetry, token) 的 IL 代码。
    /// </summary>
    internal static Type GenerateTaskRetry(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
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
            var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType) ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Call, wrapMethod);
            ilGenerator.Emit(OpCodes.Callvirt, listAddMethod);
        }

        ilGenerator.Emit(OpCodes.Ldloc, listLocal);
        var positionLocal = ilGenerator.DeclareLocal(typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloca, positionLocal);
        ilGenerator.Emit(OpCodes.Initobj, typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloc, positionLocal);
        ilGenerator.Emit(OpCodes.Call, typeof(DotOperatorILHelper).GetMethod(nameof(RetryIlHelper))!);
        return typeof(Task<object?>);
    }

    public static async Task<object?> RetryIlHelper(List<LangValueType> args, SourcePosition position)
    {
        var retryTask = TaskAdvancedRuntime.RetryFromLangCallables(args, position);
        var value = await retryTask.AwaitAsync();
        return IlValueBridge.Unwrap(value);
    }

    /// <summary>
    /// 生成 Task.StartNew 的IL代码
    /// </summary>
    internal static Type GenerateTaskStartNew(Instance instance, ILGenerator ilGenerator, LocalManager local)
        => EmitTaskStartFunction(instance, ilGenerator, local);

    /// <summary>
    /// Task.Run / Task.StartNew：在线程池上调用语言函数值，等待其返回的 Task 并取回结果。
    /// </summary>
    private static Type EmitTaskStartFunction(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 0)
        {
            EmitCompletedTaskFromNull(ilGenerator);
            return typeof(Task<object>);
        }

        // 第一个实参是函数值，其余实参收集成 object[] 交给运行期调用。
        instance.Ids[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count - 1);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        for (var i = 1; i < instance.Ids.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i - 1);
            instance.Ids[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = instance.Ids[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType) ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.RunAsync))!);
        return typeof(Task<object>);
    }

    /// <summary>
    /// 运行时辅助方法：Task.WhenAll
    /// </summary>
    public static Task<object[]> RuntimeWhenAll(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
            throw new InvalidOperationError(new SourcePosition(),
                $"Task.WhenAll 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");

        var slots = TaskWhenAllCollector.MaterializeSlots(enumerable, "Task.WhenAll");
        return TaskWhenAllCollector.Collect<object[]>(slots, values => values!, new SourcePosition());
    }

    /// <summary>
    /// 运行时辅助方法：Task.WhenAny
    /// </summary>
    /// <remarks>
    /// 与解释器/虚拟机保持一致：<c>await Task.WhenAny(...)</c> 与 <c>.Result</c> 都得到首个完成任务的
    /// **结果值**，而不是内层 Task。集合允许混合有结果的 <c>Task&lt;object&gt;</c>（FromResult、异步函数）
    /// 与无结果的 <c>Task</c>（Delay），后者保留 <see cref="VoidLangValue"/>（解包成原生 null 会让后续
    /// <c>ToStr()</c> 得到 "null"，与解释器/虚拟机的空串不一致）；首个任务失败时重新抛出其异常。
    /// </remarks>
    public static Task<object?> RuntimeWhenAny(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"Task.WhenAny 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");
        }

        var pending = new List<Task>();
        foreach (var item in enumerable)
        {
            switch (item)
            {
                case Task clrTask:
                    pending.Add(clrTask);
                    break;
                case TaskLangValue langTask:
                    pending.Add(langTask.Task);
                    break;
                default:
                    throw new InvalidOperationError(new SourcePosition(),
                        $"Task.WhenAny 集合元素必须是 Task，实际类型: {item?.GetType().Name ?? "null"}");
            }
        }

        // 空集合与非法参数同步报语言错误，避免交给宿主 Task.WhenAny 抛出 ArgumentException。
        var composed = TaskLangValue.ComposeWhenAny(pending, new SourcePosition());
        return RuntimeWhenAnyCore(composed);
    }

    private static async Task<object?> RuntimeWhenAnyCore(Task<LangValueType> composed)
    {
        var result = await composed.ConfigureAwait(false);
        return result is VoidLangValue ? VoidLangValue.Instance : IlValueBridge.UnwrapDynamic(result);
    }

    private static Task[] ExtractRuntimeTasks(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
        {
            throw new InvalidOperationError(new SourcePosition(), $"Task.WaitAll/WaitAny 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");
        }

        var taskList = new List<Task>();
        foreach (var item in enumerable)
        {
            switch (item)
            {
                case Task clrTask:
                    taskList.Add(clrTask);
                    break;
                case TaskLangValue langTask:
                    taskList.Add(langTask.Task);
                    break;
                default:
                    throw new InvalidOperationError(new SourcePosition(), $"Task.WaitAll/WaitAny 集合元素必须是 Task，实际类型: {item?.GetType().Name ?? "null"}");
            }
        }

        return taskList.ToArray();
    }

    /// <summary>
    /// 运行时辅助方法：Task.WaitAll
    /// </summary>
    public static void RuntimeWaitAll(object tasks)
    {
        var taskArray = ExtractRuntimeTasks(tasks);
        if (taskArray.Length == 0) return;

        try
        {
            Task.WaitAll(taskArray);
        }
        catch (AggregateException ex)
        {
            // 内层异常是宿主 Exception，语言层 try/catch 只认 Old8Exception；
            // 统一折叠成语言级运行时错误，与解释器/VM 保持同一错误码。
            throw TaskFaultError.FromAggregate("Task.WaitAll", ex, new SourcePosition());
        }
    }

    /// <summary>
    /// 运行时辅助方法：Task.WaitAny
    /// </summary>
    public static int RuntimeWaitAny(object tasks)
    {
        var taskArray = ExtractRuntimeTasks(tasks);
        if (taskArray.Length == 0) return -1;
        return Task.WaitAny(taskArray);
    }

    /// <summary>
    /// 生成 Task.Completed 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskCompleted(Instance instance, ILGenerator ilGenerator)
    {
        if (instance.Ids.Count != 0)
        {
            throw new ArgumentError(instance.Position, $"Completed 期望 0 个参数,但提供了 {instance.Ids.Count} 个");
        }

        var completedTaskGetter = typeof(Task).GetProperty(nameof(Task.CompletedTask))!.GetGetMethod()!;
        ilGenerator.Emit(OpCodes.Call, completedTaskGetter);
        return typeof(Task);
    }

    /// <summary>
    /// 生成 Task.WaitAll 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskWaitAll(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count != 1)
        {
            throw new ArgumentError(instance.Position, $"WaitAll 期望 1 个参数(任务数组),但提供了 {instance.Ids.Count} 个");
        }

        var listExpr = instance.Ids[0];
        listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var listType = listExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (listType.IsValueType) ilGenerator.Emit(OpCodes.Box, listType);

        var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWaitAll))!;
        ilGenerator.Emit(OpCodes.Call, runtimeMethod);
        // CLR 的 void 调用不在栈上留下值；语言层 void 统一用 VoidLangValue 承载，
        // 让赋值能存槽、语句丢弃能出栈，同时保持同步等待与异常传播不变。
        CompilerVisitor.EmitVoidValueInstance(ilGenerator);
        return typeof(VoidLangValue);
    }

    /// <summary>
    /// 生成 Task.WaitAny 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskWaitAny(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count != 1)
        {
            throw new ArgumentError(instance.Position, $"WaitAny 期望 1 个参数(任务数组),但提供了 {instance.Ids.Count} 个");
        }

        var listExpr = instance.Ids[0];
        listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var listType = listExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (listType.IsValueType) ilGenerator.Emit(OpCodes.Box, listType);

        var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWaitAny))!;
        ilGenerator.Emit(OpCodes.Call, runtimeMethod);
        return typeof(int);
    }

    /// <summary>
    /// 生成 Task.WhenAll 的IL代码
    /// </summary>
    internal static Type GenerateTaskWhenAll(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 1)
        {
            // 加载列表/数组参数
            var listExpr = instance.Ids[0];
            listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 获取列表/数组类型
            var listType = listExpr.Accept(new TypeInferenceVisitor(local));

            if (listType != null && (listType == typeof(object) || typeof(IEnumerable).IsAssignableFrom(listType)))
            {
                // 调用 RuntimeWhenAll（运行期按实际对象转成 IEnumerable）
                var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWhenAll))!;
                ilGenerator.Emit(OpCodes.Call, runtimeMethod);
                return typeof(Task<object[]>);
            }

            // 其他类型，简化处理：先弹掉已求值的实参，再返回已完成任务
            ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 Task.WhenAny 的IL代码
    /// </summary>
    internal static Type GenerateTaskWhenAny(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 1)
        {
            // 加载列表/数组参数
            var listExpr = instance.Ids[0];
            listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 获取列表/数组类型
            var listType = listExpr.Accept(new TypeInferenceVisitor(local));

            if (listType != null && (listType == typeof(object) || typeof(IEnumerable).IsAssignableFrom(listType)))
            {
                // 调用 RuntimeWhenAny（运行期按实际对象转成 IEnumerable）；
                // 返回 Task<object>，await 后得到首个完成任务的取值（与解释器/虚拟机一致）。
                var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWhenAny))!;
                ilGenerator.Emit(OpCodes.Call, runtimeMethod);
                return typeof(Task<object>);
            }

            // 其他类型，简化处理：先弹掉已求值的实参，再返回已完成任务
            ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成普通实例方法调用的IL代码
    /// </summary>
    /// <summary>
    /// 调用实参展开的点方法调用：接收者先求值一次，原始实参逐项求值后由运行期绑定器
    /// 按目标方法的形参完成展开、命名重排、默认值和类型转换，再通过反射调用。
    /// 返回 null 表示没有可绑定的方法，交回原路径处理。
    /// </summary>
    private static Type? TryEmitSpreadInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        if (left is null || left is SuperExpression)
            return null;

        var methodName = instance.Id.IdName;
        var isStaticCall = left is LangId classId &&
                           !IsShadowedByLocalBinding(local, classId.IdName) &&
                           (local.ClassVar.ContainsKey(classId.IdName) ||
                            local.GenericClasses.ContainsKey(classId.IdName));

        var candidates = CollectSpreadMethodCandidates(methodName, leftType, local, isStaticCall);
        if (candidates.Count == 0)
            return null;

        var position = instance.Position;

        LocalBuilder? receiverLocal = null;
        if (!isStaticCall)
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, leftType);
            receiverLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, receiverLocal);
        }

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(Old8Lang.Execution.CallSpreadRuntime)
            .GetMethod(nameof(Old8Lang.Execution.CallSpreadRuntime.AddArgument))!;
        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                CompilerVisitor.EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                CompilerVisitor.EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = instance.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);
        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < namedArgs.Count; i++)
        {
            var named = namedArgs[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, named.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            CompilerVisitor.EmitBoxedArgument(named.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        if (receiverLocal is not null)
            ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        else
            ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.InvokeMethod))!);

        var returnTypes = candidates.Select(candidate => candidate.ReturnType).Distinct().ToArray();
        var returnType = returnTypes.Length == 1 ? returnTypes[0] : typeof(object);
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            CompilerVisitor.EmitVoidValueInstance(ilGenerator);
            return typeof(VoidLangValue);
        }
        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
            return returnType;
        }
        if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
        return returnType;
    }

} 
