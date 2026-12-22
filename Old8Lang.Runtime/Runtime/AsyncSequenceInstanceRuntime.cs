using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 异步序列实例方法在原生值后端（IL/VM）的共享入口。
/// 解释器侧值适配由 <see cref="AsyncSequenceLanguageRuntime"/> 提供，
/// IL/VM 复用 <see cref="NativeAsyncSequenceRuntime"/> 并注入各自钩子。
/// </summary>
public static class AsyncSequenceInstanceRuntime
{
    private static Func<object?, IEnumerable<object?>?> VmSourceEnumerator()
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return source => vm.EnumerateSequenceSource(source);
    }

    private static Func<object?, CancellationToken, Task<object?>> VmAsyncInvoker(object? callable)
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return (item, token) => vm.InvokeFunctionObjectAsync(callable, [item], token);
    }

    public static NativeAsyncSequenceValue AsAsync(object? source) =>
        NativeAsyncSequenceRuntime.AsAsync(source);

    public static NativeAsyncSequenceValue AsAsyncVm(object? source) =>
        NativeAsyncSequenceRuntime.AsAsync(source, VmSourceEnumerator());

    public static NativeAsyncSequenceValue ParallelMap(object? source, object? callback,
        object? concurrency, object? capacity, object? ordered) =>
        NativeAsyncSequenceRuntime.ParallelMap(
            source,
            callback,
            NativeAsyncSequenceRuntime.ToIntArgument(concurrency, "concurrency"),
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"),
            NativeAsyncSequenceRuntime.ToBoolArgument(ordered, "ordered"));

    public static NativeAsyncSequenceValue ParallelMapVm(object? source, object? callback,
        object? concurrency, object? capacity, object? ordered) =>
        NativeAsyncSequenceRuntime.ParallelMap(
            source,
            callback,
            NativeAsyncSequenceRuntime.ToIntArgument(concurrency, "concurrency"),
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"),
            NativeAsyncSequenceRuntime.ToBoolArgument(ordered, "ordered"),
            VmSourceEnumerator(),
            VmAsyncInvoker(callback));

    public static NativeAsyncSequenceValue Buffer(object? source, object? capacity) =>
        NativeAsyncSequenceRuntime.Buffer(
            source,
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"));

    public static NativeAsyncSequenceValue BufferVm(object? source, object? capacity) =>
        NativeAsyncSequenceRuntime.Buffer(
            source,
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"),
            VmSourceEnumerator());

    public static NativeAsyncSequenceValue WithCancellation(object? source, object? token) =>
        NativeAsyncSequenceRuntime.WithCancellation(
            source,
            NativeAsyncSequenceRuntime.ToCancellationToken(token));

    public static NativeAsyncSequenceValue WithCancellationVm(object? source, object? token) =>
        NativeAsyncSequenceRuntime.WithCancellation(
            source,
            NativeAsyncSequenceRuntime.ToCancellationToken(token),
            VmSourceEnumerator());

    public static Task<object?> ToListAsync(object? source) =>
        NativeAsyncSequenceRuntime.ToListAsync(source);

    public static Task<object?> ToListAsyncVm(object? source) =>
        NativeAsyncSequenceRuntime.ToListAsync(source, VmSourceEnumerator());

    public static Task<object?> ForEachAsync(object? source, object? action) =>
        NativeAsyncSequenceRuntime.ForEachAsync(source, action);

    public static Task<object?> ForEachAsyncVm(object? source, object? action) =>
        NativeAsyncSequenceRuntime.ForEachAsync(
            source,
            action,
            VmSourceEnumerator(),
            VmAsyncInvoker(action));

    public static bool IsAsyncReceiver(object? receiver) =>
        receiver is NativeAsyncSequenceValue
            or AsyncSequenceLangValue
            or IAsyncSequenceProvider
            or IlAsyncGeneratorStream
            or IAsyncEnumerable<LangValueType>
            or IAsyncEnumerable<object?>;

    public static bool CanHandleAsAsync(object? receiver) =>
        receiver is NativeLazySequenceValue
            or NativeAsyncSequenceValue
            or AsyncSequenceLangValue
            or IlSyncGenerator
            or IlSingleShotSequence
            or IlAsyncGeneratorStream
            or IAsyncSequenceProvider
            or IAsyncEnumerable<LangValueType>
            or IAsyncEnumerable<object?>
            or IEnumerable<LangValueType>
            or Array
            or IList;

    public static bool IsAsyncMethodName(string methodName) =>
        AsyncSequenceCatalog.TryGet(methodName, out _);

    /// <summary>动态接收者（静态类型 object）的分派入口；方法名未知时按语言方法未找到报错。</summary>
    public static object InvokeDynamic(object? receiver, string methodName, object?[] arguments)
    {
        return (methodName, arguments.Length) switch
        {
            ("AsAsync", 0) => AsAsync(receiver),
            ("ParallelMap", 4) => ParallelMap(receiver, arguments[0], arguments[1], arguments[2], arguments[3]),
            ("Buffer", 1) => Buffer(receiver, arguments[0]),
            ("WithCancellation", 1) => WithCancellation(receiver, arguments[0]),
            ("ToListAsync", 0) => ToListAsync(receiver),
            ("ForEachAsync", 1) => ForEachAsync(receiver, arguments[0]),
            _ => throw new MethodNotFoundError(new SourcePosition(), methodName,
                receiver?.GetType().Name ?? "null")
        };
    }

    public static object?[] ReorderNamedArguments(string methodName, object?[] positional,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (!AsyncSequenceCatalog.TryGet(methodName, out var descriptor))
        {
            return positional;
        }

        var names = namedNames ?? [];
        var values = namedValues ?? [];
        if (names.Length != values.Length)
        {
            throw new ArgumentError(new SourcePosition(), "命名参数数量不一致");
        }

        var slots = new object?[descriptor.ParameterNames.Length];
        var filled = new bool[slots.Length];
        if (positional.Length > slots.Length)
        {
            throw new ArgumentError(new SourcePosition(),
                $"方法 '{methodName}' 最多接受 {descriptor.MaxParameterCount} 个参数，但提供了 {positional.Length} 个");
        }

        for (var i = 0; i < positional.Length; i++)
        {
            slots[i] = positional[i];
            filled[i] = true;
        }

        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i] ?? string.Empty;
            var index = Array.IndexOf(descriptor.ParameterNames, name);
            if (index < 0)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 没有名为 '{name}' 的参数");
            }

            if (filled[index])
            {
                throw new ArgumentError(new SourcePosition(),
                    $"参数 '{name}' 已经通过位置参数提供");
            }

            slots[index] = values[i];
            filled[index] = true;
        }

        for (var i = 0; i < descriptor.MinParameterCount; i++)
        {
            if (!filled[i])
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 的必需参数 '{descriptor.ParameterNames[i]}' 未提供");
            }
        }

        var ordered = new List<object?>();
        for (var i = 0; i < slots.Length; i++)
        {
            if (filled[i]) ordered.Add(slots[i]);
        }

        return [.. ordered];
    }

    /// <summary>IL 命名参数调用：先按源码顺序求值，再按形参名重排并分派。</summary>
    public static object InvokeNamedSourceOrder(object? receiver, string methodName, int positionalCount,
        object?[] sourceOrderValues, string[] namedNames)
    {
        var positional = sourceOrderValues[..positionalCount];
        var namedValues = sourceOrderValues[positionalCount..];
        var ordered = ReorderNamedArguments(methodName, positional, namedNames, namedValues);
        return InvokeDynamic(receiver, methodName, ordered);
    }

    public static object InvokeDynamicNamed(object? receiver, string methodName, object?[] positional,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (!AsyncSequenceCatalog.TryGet(methodName, out _))
        {
            return InvokeDynamic(receiver, methodName, positional);
        }

        return InvokeDynamic(receiver, methodName,
            ReorderNamedArguments(methodName, positional, namedNames, namedValues));
    }
}
