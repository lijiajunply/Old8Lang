using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的 Task 静态类/Task.Factory 调用桥：复用共享语言 Task 值对象语义。
/// </summary>
public static class IlTaskIntrinsics
{
    public static object? InvokeStatic(
        string methodName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        var ordered = Reorder("Task." + methodName, positional, named, position);
        if (methodName is "Run" or "StartNew" && ordered.Count >= 1)
        {
            return RunWithArguments(ordered, position);
        }

        var args = ordered.Select(static value => IlValueBridge.Wrap(value)).ToList();
        LangValueType result = methodName switch
        {
            "Delay" => TaskClassLangValue.Delay(args, position),
            "WhenAll" => TaskClassLangValue.WhenAll(args, position),
            "WhenAny" => TaskClassLangValue.WhenAny(args, position),
            "WaitAll" => TaskClassLangValue.WaitAll(args, position),
            "WaitAny" => TaskClassLangValue.WaitAny(args, position),
            "Completed" => TaskClassLangValue.Completed(args, position),
            "FromResult" => TaskClassLangValue.FromResult(args, position),
            "FromException" => TaskClassLangValue.FromException(args, position),
            "Run" => TaskClassLangValue.Run(args, position),
            "StartNew" => TaskClassLangValue.StartNew(args, position),
            "Retry" => TaskAdvancedRuntime.RetryFromLangCallables(args, position),
            _ => throw new MethodNotFoundError(position, methodName, "Task")
        };
        if (result is TaskLangValue taskValue &&
            methodName is "Delay" or "WhenAll" or "WhenAny" or "Run" or "StartNew" or "Completed"
                or "FromResult" or "FromException")
        {
            taskValue.UseUnderlyingStatus = true;
        }
        if (result is TaskLangValue whenAllValue && methodName == "WhenAll")
        {
            whenAllValue.WhenAllResultAsArray = true;
        }
        return result;
    }

    private static TaskLangValue RunWithArguments(List<object?> ordered, SourcePosition position)
    {
        var function = ordered[0];
        var arguments = ordered.Count > 1 ? ordered.GetRange(1, ordered.Count - 1).ToArray() : [];
        var task = Task.Run(async () =>
        {
            using var taskScope = Old8Lang.Error.Enhanced.LangErrorRuntime.BeginTaskScope();
            var result = IlDynamicIntrinsics.InvokeCallable(function, arguments,
                global::System.Array.Empty<KeyValuePair<string, object?>>(), position);
            var awaited = result is Task or TaskLangValue or Task<object?> or Task<Old8Lang.AST.Expression.LangValueType>
                ? await IlAsyncIntrinsics.AwaitAsync(result).ConfigureAwait(false)
                : result;
            return IlValueBridge.Wrap(awaited);
        });
        return new TaskLangValue(task, CancellationToken.None, position) { UseUnderlyingStatus = true };
    }

    public static object? InvokeTaskFactory(
        object? receiver,
        string methodName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        _ = receiver;
        if (methodName != "StartNew")
        {
            throw new MethodNotFoundError(position, methodName, "TaskFactoryClass");
        }

        var ordered = Reorder("Task.Factory.StartNew", positional, named, position);
        var args = ordered.Select(static value => IlValueBridge.Wrap(value)).ToList();
        return TaskFactoryClassLangValue.StartNew(args, position);
    }

    private static List<object?> Reorder(
        string qualifiedName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        if (named.Length == 0) return [.. positional];
        var namedPairs = named
            .Select(static pair => (pair.Key, (object?)pair.Value))
            .ToList();
        if (!StaticClassNamedArguments.TryReorder(qualifiedName, positional, namedPairs,
                null, out var ordered, out var error))
        {
            throw new ArgumentError(position, error);
        }

        return ordered;
    }
}
