using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Runtime;

/// <summary>
/// 原生值后端的惰性序列值（IL 与虚拟机共用）。
/// 这两种后端的栈值是原生 CLR 对象而非语言值包装，因此按 <see cref="IEnumerable{T}"/>
/// （元素为 <see cref="object"/>）枚举，而不是走语言值序列。
/// </summary>
public sealed class NativeLazySequenceValue(Func<IEnumerable<object?>> enumerate) : IEnumerable<object?>
{
    private readonly Func<IEnumerable<object?>> _enumerate = enumerate;

    /// <summary>获取一次新的枚举；序列本身不缓存元素。</summary>
    public IEnumerable<object?> Enumerate() => _enumerate();

    public IEnumerator<object?> GetEnumerator() => _enumerate().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => "Sequence(...)";
}

/// <summary>
/// 原生值后端惰性推导式的共享驱动。
/// 来源、筛选与投影都是后端编译出的可调用值，统一经 <c>invoker</c> 调用，
/// 元素与循环变量保持后端原生表示。
/// </summary>
public static class NativeLazySequenceRuntime
{
    /// <summary>AsLazy：已是惰性序列时保持同一实例，否则包装为惰性枚举；不预读、不缓存。</summary>
    public static NativeLazySequenceValue AsLazy(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (source is NativeLazySequenceValue lazy) return lazy;
        return new NativeLazySequenceValue(() => EnumerateSource(source, sourceEnumerator));
    }
    /// <summary>
    /// 创建惰性推导式：外层来源已求值，其余回调在消费时执行。
    /// </summary>
    /// <param name="outerSource">已求值的外层来源</param>
    /// <param name="sourceProviders">每层来源提供者，第 0 层占位为 null</param>
    /// <param name="conditions">每层筛选条件，可为 null 占位</param>
    /// <param name="projection">投影回调</param>
    /// <param name="invoker">后端调用可调用值的钩子；为空时按原生委托调用</param>
    /// <param name="sourceEnumerator">后端额外的来源枚举钩子；返回 null 时走默认规则</param>
    public static NativeLazySequenceValue CreateComprehension(
        object? outerSource,
        object?[] sourceProviders,
        object?[] conditions,
        object? projection,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (sourceProviders.Length != conditions.Length || sourceProviders.Length == 0)
        {
            throw new ArgumentException("惰性推导式的回调数量不一致");
        }

        var levelCount = sourceProviders.Length;
        var invoke = invoker ?? DynamicDelegateInvoker.Invoke;
        return new NativeLazySequenceValue(() => EnumerateLevel(
            outerSource, sourceProviders, conditions, projection, invoke, sourceEnumerator,
            0, new object?[levelCount]));
    }

    private static IEnumerable<object?> EnumerateLevel(
        object? outerSource,
        object?[] sourceProviders,
        object?[] conditions,
        object? projection,
        Func<object?, object?[], object?> invoke,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        int index,
        object?[] active)
    {
        var source = index == 0 ? outerSource : Invoke(invoke, sourceProviders[index], active, index);

        foreach (var item in EnumerateSource(source, sourceEnumerator))
        {
            active[index] = item;

            var condition = conditions[index];
            if (condition is not null &&
                !LazySequenceCallbacks.ToConditionBool(Invoke(invoke, condition, active, index + 1)))
            {
                continue;
            }

            if (index + 1 < sourceProviders.Length)
            {
                foreach (var value in EnumerateLevel(
                             outerSource, sourceProviders, conditions, projection, invoke, sourceEnumerator,
                             index + 1, active))
                {
                    yield return value;
                }
            }
            else
            {
                yield return Invoke(invoke, projection, active, active.Length);
            }
        }
    }

    private static object? Invoke(
        Func<object?, object?[], object?> invoke,
        object? callable,
        object?[] active,
        int count)
    {
        var arguments = new object?[count];
        Array.Copy(active, arguments, count);
        return invoke(callable, arguments);
    }

    /// <summary>枚举来源；单次来源在后端钩子或默认规则中按一次消费处理。</summary>
    public static IEnumerable<object?> EnumerateSource(
        object? source,
        Func<object?, IEnumerable<object?>?>? backendSpecific = null)
    {
        if (source is NativeLazySequenceValue lazy) return lazy.Enumerate();

        var custom = backendSpecific?.Invoke(source);
        if (custom is not null) return custom;

        if (source is IlSyncGenerator generator)
        {
            return LazySequenceRuntime.GuardSingleShot(
                generator, () => (IEnumerable<object?>)generator);
        }

        if (source is IEnumerable enumerable) return enumerable.Cast<object?>();

        if (source is ILangList langList) return langList.GetItems().Cast<object?>();

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: 惰性序列的可迭代对象必须是列表、数组、范围、字符串或可枚举来源，但得到 {source?.GetType().Name ?? "null"}");
    }

    /// <summary>Where：惰性筛选，每次枚举重新执行来源与谓词。</summary>
    public static NativeLazySequenceValue Where(
        object? source,
        object? predicate,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(predicate, "Where");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Filter(
            () => EnumerateSource(source, sourceEnumerator),
            item => LazySequenceCallbacks.ToBool(invoke(predicate, [item]), "Where")));
    }

    /// <summary>Select：惰性投影。</summary>
    public static NativeLazySequenceValue Select(
        object? source,
        object? selector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(selector, "Select");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Project(
            () => EnumerateSource(source, sourceEnumerator),
            item => invoke(selector, [item])));
    }

    /// <summary>SelectMany：顺序展开，内层来源同样按惰性规则枚举。</summary>
    public static NativeLazySequenceValue SelectMany(
        object? source,
        object? selector,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        LazySequenceCallbacks.EnsureCallable(selector, "SelectMany");
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return new NativeLazySequenceValue(() => LazySequenceOperations.Flatten(
            () => EnumerateSource(source, sourceEnumerator),
            item => EnumerateSource(invoke(selector, [item]), sourceEnumerator)));
    }

    /// <summary>Take：最多取前 count 项；count 为 0 时不获取上游遍历器。</summary>
    public static NativeLazySequenceValue Take(
        object? source,
        int count,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (count < 0)
        {
            throw new ArgumentError(new SourcePosition(), "Take 的 count 不能为负数");
        }

        return new NativeLazySequenceValue(() => LazySequenceOperations.Take(
            () => EnumerateSource(source, sourceEnumerator), count));
    }

    /// <summary>Skip：跳过前 count 项。</summary>
    public static NativeLazySequenceValue Skip(
        object? source,
        int count,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (count < 0)
        {
            throw new ArgumentError(new SourcePosition(), "Skip 的 count 不能为负数");
        }

        return new NativeLazySequenceValue(() => LazySequenceOperations.Skip(
            () => EnumerateSource(source, sourceEnumerator), count));
    }

    /// <summary>ToList：立即消费为原生列表。</summary>
    public static List<object?> ToList(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null) =>
        LazySequenceOperations.ToList(() => EnumerateSource(source, sourceEnumerator));

    /// <summary>Any：谓词为空时只判断是否有元素，命中即结束。</summary>
    public static bool Any(
        object? source,
        object? predicate,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (predicate is null)
        {
            return LazySequenceOperations.Any(() => EnumerateSource(source, sourceEnumerator), null);
        }

        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return LazySequenceOperations.Any(
            () => EnumerateSource(source, sourceEnumerator),
            item => LazySequenceCallbacks.ToBool(invoke(predicate, [item]), "Any"));
    }

    /// <summary>Fold：按输入顺序累积，空序列报错。</summary>
    public static object? Fold(
        object? source,
        object? accumulator,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        SourcePosition position = default)
    {
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        return LazySequenceOperations.Fold(
            () => EnumerateSource(source, sourceEnumerator),
            (current, item) => invoke(accumulator, [current, item]),
            position);
    }

    /// <summary>ForEach：立即按顺序消费并调用动作，返回 void。</summary>
    public static void ForEach(
        object? source,
        object? action,
        Func<object?, object?[], object?>? invoker = null,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        var invoke = invoker ?? LazySequenceCallbacks.Invoke;
        LazySequenceOperations.ForEach(
            () => EnumerateSource(source, sourceEnumerator),
            item => invoke(action, [item]));
    }
}

/// <summary>
/// 原生值后端（IL/VM）的回调调用与布尔归一化。
/// IL 的函数引用是委托；某些桥接路径会携带 <see cref="FuncLangValue"/>；
/// 虚拟机通过自己的调用钩子，不经过这里。
/// </summary>
public static class LazySequenceCallbacks
{
    /// <summary>
    /// 构建期校验：惰性序列的回调必须是后端可调用的函数值。
    /// IL/VM 的合法表示（委托、解释器函数值、字节码函数/闭包）都在此放行，
    /// 字面量等非法值在创建序列时报错，而不是等首次消费才暴露。
    /// </summary>
    public static void EnsureCallable(object? callable, string operation)
    {
        if (callable is Delegate or FuncLangValue or AsyncFuncLangValue
            or ClosureValue or FunctionMetadata)
        {
            return;
        }

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: {operation} 的回调必须是函数，但得到 {callable?.GetType().Name ?? "null"}");
    }

    public static object? Invoke(object? callable, object?[] arguments)
    {
        if (callable is Delegate)
        {
            return DynamicDelegateInvoker.Invoke(callable, arguments);
        }

        if (callable is FuncLangValue function)
        {
            var langArguments = new List<LangExpression>(arguments.Length);
            foreach (var argument in arguments)
            {
                langArguments.Add(argument as LangExpression ?? LangValueType.ObjToValue(argument));
            }

            return function.Run(
                new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty },
                langArguments);
        }

        throw new TypeError(new SourcePosition(),
            $"类型不匹配: 期望可调用函数，但得到 {callable?.GetType().Name ?? "null"}");
    }

    public static bool ToBool(object? value, string operation)
    {
        return value switch
        {
            bool boolValue => boolValue,
            BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: {operation} 的回调必须返回布尔值，但得到 {value?.GetType().Name ?? "null"}")
        };
    }

    /// <summary>惰性推导式筛选条件的布尔归一化，报错口径与解释器一致。</summary>
    public static bool ToConditionBool(object? value)
    {
        return value switch
        {
            bool boolValue => boolValue,
            BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: 期望布尔表达式，但得到 {value?.GetType().Name ?? "null"}")
        };
    }
}

