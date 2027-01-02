using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Execution;

/// <summary>await using 的共享协议校验、异常归一与主体+清理双故障聚合。</summary>
public static class AwaitUsingRuntime
{
    public static object? ValidateObject(object? value, SourcePosition position)
    {
        if (value is null or NullLangValue)
            throw new TypeError(position, "可释放资源", "null", "await using 资源不能为 null");

        switch (value)
        {
            case AnyLangValue any:
            {
                var methods = any.Metadata.MethodTable.LookupMethod("DisposeAsync");
                var disposeMethods = methods?
                    .Where(method => !method.IsStatic && method.ParameterCount == 0)
                    .ToList();
                if (disposeMethods is null || disposeMethods.Count == 0)
                    throw new TypeError(position, "零参 DisposeAsync() 方法", any.Metadata.ClassName,
                        "await using 资源必须提供 DisposableAsync 协议（零参且返回可等待任务）");
                if (!disposeMethods.Any(method =>
                        method.IsAsync
                            ? method.AsyncImplementation is { IsAsyncGenerator: false }
                            : IsAwaitableReturnAnnotation(method.Implementation?.Id?.AssumptionType)))
                {
                    throw new TypeError(position, "可等待任务", any.Metadata.ClassName,
                        "await using 资源的 DisposeAsync() 必须返回可等待任务");
                }
                return value;
            }
            case IlClassInstance il:
                if (!il.HasInstanceMethodWithParameterCount("DisposeAsync", 0))
                    throw new TypeError(position, "零参 DisposeAsync() 方法", il.ClassName,
                        "await using 资源必须提供 DisposableAsync 协议（零参且返回可等待任务）");
                if (!IsAwaitableReturnAnnotation(il.GetInstanceMethodReturnAnnotation("DisposeAsync", 0)))
                    throw new TypeError(position, "可等待任务", il.ClassName,
                        "await using 资源的 DisposeAsync() 必须返回可等待任务");
                return value;
            case BytecodeObjectInstance vm:
            {
                var metadata = vm.Metadata;
                var disposeMethods = metadata?.Methods.Where(method =>
                    !method.IsStatic &&
                    string.Equals(method.Name, "DisposeAsync", StringComparison.Ordinal) &&
                    method.Function.Parameters.Count == 1).ToList();
                if (disposeMethods is not { Count: > 0 })
                    throw new TypeError(position, "零参 DisposeAsync() 方法", vm.ClassName,
                        "await using 资源必须提供零参 DisposeAsync() 方法");
                if (!disposeMethods.Any(method =>
                        (method.Function.IsAsync && !method.Function.IsGenerator) ||
                        IsAwaitableReturnAnnotation(method.Function.ReturnType)))
                    throw new TypeError(position, "可等待任务", vm.ClassName,
                        "await using 资源的 DisposeAsync() 必须返回可等待任务");
                return value;
            }
            case LangValueType langValue when langValue is not AnyLangValue:
                throw new TypeError(position, "DisposableAsync 资源", langValue.TypeToString(),
                    "await using 资源必须提供零参 DisposeAsync() 方法，不回退到同步释放");
        }

        var type = value.GetType();
        var disposeAsync = type.GetMethods(System.Reflection.BindingFlags.Instance |
                                         System.Reflection.BindingFlags.Public |
                                         System.Reflection.BindingFlags.NonPublic)
            .FirstOrDefault(method => !method.IsStatic && method.Name == "DisposeAsync" &&
                                      method.GetParameters().Length == 0);
        if (disposeAsync is null)
            throw new TypeError(position, "零参 DisposeAsync() 方法", type.Name,
                "await using 资源必须提供零参 DisposeAsync() 方法，不回退到同步释放");
        if (!IsAwaitableClrReturnType(disposeAsync.ReturnType))
            throw new TypeError(position, "可等待任务", type.Name,
                "await using 资源的 DisposeAsync() 必须返回可等待任务");
        return value;
    }

    public static object? ValidateObject(LangValueType value, SourcePosition position) =>
        ValidateObject((object?)value, position);

    /// <summary>
    /// 注解可静态判定为可等待任务；空注解、any/object 等动态边界放行，由 await 运行期检查实际结果。
    /// </summary>
    public static bool IsAwaitableReturnAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return true;
        var normalized = Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(annotation).Trim();
        if (normalized.Length == 0 ||
            normalized.Equals("any", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("object", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("dynamic", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var lower = normalized.ToLowerInvariant();
        if (lower is "void" or "null") return false;
        var core = normalized.EndsWith('?') ? normalized[..^1].Trim() : normalized;
        var genericStart = core.IndexOf('<');
        var baseName = (genericStart >= 0 ? core[..genericStart] : core).Trim();
        return baseName is "Task" or "ValueTask" or "Task<>" or "ValueTask<>" ||
               baseName.Equals("System.Threading.Tasks.Task", StringComparison.OrdinalIgnoreCase) ||
               baseName.Equals("System.Threading.Tasks.ValueTask", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>宿主 CLR 方法的 DisposeAsync 返回类型必须可等待（object 仅作动态边界）。</summary>
    private static bool IsAwaitableClrReturnType(Type returnType)
    {
        if (returnType == typeof(object)) return true;
        if (typeof(Task).IsAssignableFrom(returnType)) return true;
        if (returnType == typeof(ValueTask)) return true;
        return returnType.IsGenericType &&
               returnType.GetGenericTypeDefinition() == typeof(ValueTask<>);
    }

    public static object? CombineAndThrow(object? bodyError, object? cleanupError, SourcePosition position)
    {
        var bodyException = ToException(bodyError, position);
        var cleanupException = ToException(cleanupError, position);
        StructuredConcurrencyRuntime.ThrowAggregateFailures(bodyException, [cleanupException], position);
        throw bodyException;
    }

    public static object? Rethrow(object? errorValue, SourcePosition position)
    {
        var exception = ToException(errorValue, position);
        ExceptionDispatchInfo.Capture(exception).Throw();
        throw exception;
    }

    private static Exception ToException(object? value, SourcePosition position)
    {
        var exception = ThrownExceptionRuntime.ToException(value ?? NullLangValue.Instance, position, "await using 记录了空异常");
        if (exception is OperationCanceledException cancelled)
        {
            return new OperationCancelledError(position,
                string.IsNullOrWhiteSpace(cancelled.Message) ? "异步操作" : cancelled.Message);
        }

        return exception;
    }
}
