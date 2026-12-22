using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 产物中「编译期无法直接解析」的函数调用。
/// </summary>
/// <remarks>
/// 典型场景：相互递归里后定义的函数、命名实参 / <c>params</c> 变参调用、
/// 以及真正未定义的函数。这里把原始调用（位置实参 + 命名实参）重建为
/// 解释器 <see cref="Instance"/> 节点执行：语义与解释器一致
/// （包含命名参数重排、params 收集、未定义函数报 NAME_ERROR），
/// 不再像以前那样发 <c>ldnull</c> 让调用静默返回 null。
/// </remarks>
public static class IlRuntimeFunctions
{
    private static LangExpression WrapArgument(object? argument)
        => argument is Delegate function
            ? IlValueBridge.WrapFunction(function)
            : IlValueBridge.Wrap(argument);

    /// <summary>按名字调用解释器里的同步函数（参数为位置实参）。</summary>
    public static object? InvokeByName(string name, object?[] arguments)
    {
        var manager = RuntimeGlobalWriter.CurrentManager ?? new VariateManager();

        var candidate = manager.ImportInfos
            .OfType<FuncLangValue>()
            .FirstOrDefault(func => func.Id?.IdName == name && func.Ids?.Count == arguments.Length);

        if (candidate is null)
        {
            throw new NameError(new SourcePosition(), name);
        }

        var parameters = arguments
            .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
            .ToList();

        var result = candidate.Run(manager, parameters);
        return IlValueBridge.Unwrap(result);
    }

    /// <summary>按名字调用解释器里的异步函数（供带装饰器的 IL async func 转发使用）。</summary>
    public static async Task<object?> InvokeAsyncByName(string name, object?[] arguments)
    {
        var manager = RuntimeGlobalWriter.CurrentManager ?? new VariateManager();

        var asyncCandidate = manager.ImportInfos
            .OfType<AsyncFuncLangValue>()
            .FirstOrDefault(func => func.Id?.IdName == name && func.Ids?.Count == arguments.Length);

        var parameters = arguments
            .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
            .ToList();

        LangValueType langResult;
        if (asyncCandidate is not null)
        {
            var taskLangValue = asyncCandidate.RunAsync(manager, parameters);
            langResult = await taskLangValue.Task.ConfigureAwait(false);
        }
        else
        {
            var syncCandidate = manager.ImportInfos
                .OfType<FuncLangValue>()
                .FirstOrDefault(func => func.Id?.IdName == name && func.Ids?.Count == arguments.Length);
            if (syncCandidate is null)
            {
                throw new NameError(new SourcePosition(), name);
            }

            var syncResult = syncCandidate.Run(manager, parameters);
            langResult = syncResult is TaskLangValue tlv
                ? await tlv.Task.ConfigureAwait(false)
                : syncResult;
        }

        return IlValueBridge.Unwrap(langResult);
    }

    /// <summary>将运行期动态对象规范化为 <see cref="Task{TResult}"/> 以支持动态 await。</summary>
    public static Task<object?> ToAwaitableTask(object? value)
    {
        if (value is Task<object?> objectTask)
        {
            return objectTask;
        }

        if (value is TaskLangValue taskLangValue)
        {
            return AwaitTaskLangValue(taskLangValue);
        }

        if (value is Task task)
        {
            return AwaitGeneralTask(task);
        }

        throw new TypeError(
            new SourcePosition(),
            "Task",
            value?.GetType().Name ?? "null",
            "await 只能用于 Task 类型");
    }

    private static async Task<object?> AwaitTaskLangValue(TaskLangValue taskLangValue)
    {
        try
        {
            var result = await taskLangValue.Task.ConfigureAwait(false);
            return IlValueBridge.Unwrap(result);
        }
        catch (OperationCanceledException) when (
            taskLangValue.IsWhenAllComposition ||
            TaskWhenAllCollector.IsWhenAllComposition(taskLangValue.Task))
        {
            throw TaskLangValue.CreateWhenAllCancelledError();
        }
    }

    private static async Task<object?> AwaitGeneralTask(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (TaskWhenAllCollector.IsWhenAllComposition(task))
        {
            throw TaskLangValue.CreateWhenAllCancelledError();
        }

        var taskType = task.GetType();
        if (taskType.IsGenericType)
        {
            var resultProp = taskType.GetProperty("Result");
            if (resultProp != null && resultProp.PropertyType.Name != "VoidTaskResult")
            {
                return IlValueBridge.UnwrapDynamic(resultProp.GetValue(task));
            }
        }

        return null;
    }

    /// <summary>按解释器语义执行一次函数调用。</summary>
    public static object? InvokeInstance(
        string name,
        object?[] positionalArguments,
        string[] namedArgumentNames,
        object?[] namedArgumentValues)
    {
        var manager = RuntimeGlobalWriter.CurrentManager ?? new VariateManager();

        var positional = positionalArguments
            .Select(WrapArgument)
            .ToList();

        var named = new List<NamedArgument>();
        for (var index = 0; index < namedArgumentNames.Length; index++)
        {
            named.Add(new NamedArgument(
                namedArgumentNames[index],
                WrapArgument(namedArgumentValues[index])));
        }

        var instance = new Instance(new LangId(name), positional, named);
        var result = instance.Accept(RuntimeVisitors.CreateInterpreter(manager));
        return IlValueBridge.Unwrap(result);
    }
}
