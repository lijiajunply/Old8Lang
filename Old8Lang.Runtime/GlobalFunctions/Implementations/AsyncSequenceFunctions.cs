using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Concurrency;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// 异步数据流全局函数的公共基类。
/// 解释器侧回调按当前作用域执行，IL/VM 侧共用 <see cref="NativeAsyncSequenceRuntime"/>，
/// 每个后端只注入自己的来源枚举与回调调用钩子。
/// </summary>
public abstract class AsyncSequenceFunctionBase : LazySequenceFunctionBase
{
    protected static LangValueType RequireAsyncFunction(
        LangValueType value,
        SourcePosition position,
        string name) =>
        value switch
        {
            AsyncFuncLangValue or FuncLangValue => value,
            _ => throw new TypeError(position,
                $"类型不匹配: {name} 的回调必须是函数，但得到 {value.GetType().Name}")
        };

    protected static int RequirePositiveCount(LangValueType value, SourcePosition position, string name)
    {
        var count = RequireCount(value, position, name);
        if (count <= 0)
        {
            throw new ArgumentError(position, $"{name} 必须大于 0");
        }

        return count;
    }

    protected static bool RequireBoolValue(LangValueType value, SourcePosition position, string name) =>
        value is BoolLangValue boolValue
            ? boolValue.Value
            : throw new TypeError(position,
                $"类型不匹配: {name} 必须是布尔值，但得到 {value.GetType().Name}");

    protected static Func<object?, IEnumerable<object?>?> InterpreterSourceEnumerator(VariateManager manager) =>
        source => source is LangValueType langValue ? EnumerateSource(langValue, manager) : null;

    protected static Func<object?, CancellationToken, Task<object?>> InterpreterCallback(
        LangValueType callback,
        VariateManager manager,
        SourcePosition position,
        string name)
    {
        return (item, token) =>
        {
            var argument = item as LangValueType ?? LangValueType.ObjToValue(item, position);
            switch (callback)
            {
                case AsyncFuncLangValue asyncFunc:
                    return AwaitTaskLangValue(
                        asyncFunc.RunAsync(manager, new List<LangExpression> { argument }, token));
                case FuncLangValue function:
                {
                    var result = function.Run(manager, new List<LangExpression> { argument });
                    return result is TaskLangValue taskLangValue
                        ? AwaitTaskLangValue(taskLangValue)
                        : throw new TypeError(position,
                            $"类型不匹配: {name} 的回调必须返回任务，但得到 {result.GetType().Name}");
                }
                default:
                    throw new TypeError(position,
                        $"类型不匹配: {name} 的回调必须是函数，但得到 {callback.GetType().Name}");
            }
        };
    }

    private static async Task<object?> AwaitTaskLangValue(TaskLangValue task) =>
        await task.Task.ConfigureAwait(false);

    protected static Func<object?, CancellationToken, Task<object?>> VmAsyncInvoker(object? callable)
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return (item, token) => vm.InvokeFunctionObjectAsync(callable, [item], token);
    }

    protected static CancellationToken ToCancellationToken(LangValueType value, SourcePosition position) =>
        value switch
        {
            CancellationTokenLangValue tokenValue => tokenValue.Token,
            CancellationTokenSourceLangValue sourceValue => sourceValue.Token.Token,
            IntLangValue ctsId => ResourceManager.GetCancellationToken(ctsId.Value),
            _ => throw new TypeError(position,
                $"类型不匹配: WithCancellation 的 token 必须是取消令牌，但得到 {value.GetType().Name}")
        };

    protected static Task<LangValueType> ToListLangTask(
        Task<List<object?>> task,
        SourcePosition position)
    {
        return AwaitList(task);

        async Task<LangValueType> AwaitList(Task<List<object?>> pending)
        {
            var items = await pending.ConfigureAwait(false);
            // 管道元素已是语言值时不能再经 ObjToValue，否则会被包成 NativeAnyLangValue。
            return new ListLangValue(
                items.Select(item => item as LangValueType ?? LangValueType.ObjToValue(item, position)).ToList(),
                null,
                position);
        }
    }

    protected static async Task<LangValueType> ToVoidLangTask(Task<object?> task)
    {
        await task.ConfigureAwait(false);
        return VoidLangValue.Instance;
    }
}

/// <summary>
/// ParallelMap(source, callback, concurrency, capacity, ordered)：并发异步投影。
/// </summary>
public sealed class ParallelMapFunction : AsyncSequenceFunctionBase
{
    public override string[] Names => ["ParallelMap"];
    public override string[]? ParameterNames =>
        ["source", "callback", "concurrency", "capacity", "ordered"];
    public override int MinParameterCount => 5;
    public override int MaxParameterCount => 5;
    public override string? Documentation => "并发异步投影序列，返回有界异步序列";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var callback = RequireAsyncFunction(values[1], position, "ParallelMap");
        var concurrency = RequirePositiveCount(values[2], position, "concurrency");
        var capacity = RequirePositiveCount(values[3], position, "capacity");
        var ordered = RequireBoolValue(values[4], position, "ordered");
        var sourceEnumerator = InterpreterSourceEnumerator(manager);
        var invoke = InterpreterCallback(callback, manager, position, "ParallelMap");

        return new AsyncSequenceLangValue(
            token => AsyncSequenceRuntime.ParallelMap(
                innerToken => AsyncSequenceRuntime.EnumerateSourceAsync(values[0], sourceEnumerator, innerToken),
                invoke,
                concurrency,
                capacity,
                ordered)(token),
            position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(ParallelMapFunction).GetMethod(nameof(Build))!);
    }

    public static NativeAsyncSequenceValue Build(
        object? source,
        object? callback,
        object? concurrency,
        object? capacity,
        object? ordered) =>
        NativeAsyncSequenceRuntime.ParallelMap(
            source,
            callback,
            NativeAsyncSequenceRuntime.ToIntArgument(concurrency, "concurrency"),
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"),
            NativeAsyncSequenceRuntime.ToBoolArgument(ordered, "ordered"));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeAsyncSequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeAsyncSequenceRuntime.ParallelMap(
            arguments[0],
            arguments[1],
            NativeAsyncSequenceRuntime.ToIntArgument(arguments[2], "concurrency"),
            NativeAsyncSequenceRuntime.ToIntArgument(arguments[3], "capacity"),
            NativeAsyncSequenceRuntime.ToBoolArgument(arguments[4], "ordered"),
            VmSourceEnumerator(),
            VmAsyncInvoker(arguments[1]));
}

/// <summary>
/// Buffer(source, capacity)：有界缓冲阶段。
/// </summary>
public sealed class BufferFunction : AsyncSequenceFunctionBase
{
    public override string[] Names => ["Buffer"];
    public override string[]? ParameterNames => ["source", "capacity"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;
    public override string? Documentation => "建立有界缓冲阶段，容量满时停止读取上游";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var capacity = RequirePositiveCount(values[1], position, "capacity");
        var sourceEnumerator = InterpreterSourceEnumerator(manager);

        return new AsyncSequenceLangValue(
            token => AsyncSequenceRuntime.Buffer(
                innerToken => AsyncSequenceRuntime.EnumerateSourceAsync(values[0], sourceEnumerator, innerToken),
                capacity)(token),
            position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(BufferFunction).GetMethod(nameof(Build))!);
    }

    public static NativeAsyncSequenceValue Build(object? source, object? capacity) =>
        NativeAsyncSequenceRuntime.Buffer(
            source,
            NativeAsyncSequenceRuntime.ToIntArgument(capacity, "capacity"));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeAsyncSequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeAsyncSequenceRuntime.Buffer(
            arguments[0],
            NativeAsyncSequenceRuntime.ToIntArgument(arguments[1], "capacity"),
            VmSourceEnumerator());
}

/// <summary>
/// WithCancellation(source, token)：链接外部取消令牌。
/// </summary>
public sealed class WithCancellationFunction : AsyncSequenceFunctionBase
{
    public override string[] Names => ["WithCancellation"];
    public override string[]? ParameterNames => ["source", "token"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;
    public override string? Documentation => "把外部取消令牌链接到异步序列";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var token = ToCancellationToken(values[1], position);
        var sourceEnumerator = InterpreterSourceEnumerator(manager);

        return new AsyncSequenceLangValue(
            innerToken => AsyncSequenceRuntime.WithCancellation(
                sourceToken => AsyncSequenceRuntime.EnumerateSourceAsync(
                    values[0], sourceEnumerator, sourceToken),
                token)(innerToken),
            position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(WithCancellationFunction).GetMethod(nameof(Build))!);
    }

    public static NativeAsyncSequenceValue Build(object? source, object? token) =>
        NativeAsyncSequenceRuntime.WithCancellation(
            source,
            NativeAsyncSequenceRuntime.ToCancellationToken(token));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeAsyncSequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeAsyncSequenceRuntime.WithCancellation(
            arguments[0],
            NativeAsyncSequenceRuntime.ToCancellationToken(arguments[1]),
            VmSourceEnumerator());
}

/// <summary>
/// ToListAsync(source)：立即异步消费为列表。
/// </summary>
public sealed class ToListAsyncFunction : AsyncSequenceFunctionBase
{
    public override string[] Names => ["ToListAsync"];
    public override string[]? ParameterNames => ["source"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;
    public override string? Documentation => "异步消费序列并返回列表任务";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var sourceEnumerator = InterpreterSourceEnumerator(manager);
        var task = AsyncSequenceRuntime.ToListAsync(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(values[0], sourceEnumerator, token));
        return new TaskLangValue(ToListLangTask(task, position), default, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(ToListAsyncFunction).GetMethod(nameof(Build))!);
    }

    public static Task<object?> Build(object? source) =>
        NativeAsyncSequenceRuntime.ToListAsync(source);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(Task<object?>);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeAsyncSequenceRuntime.ToListAsync(arguments[0], VmSourceEnumerator());
}

/// <summary>
/// ForEachAsync(source, action)：按顺序等待异步动作。
/// </summary>
public sealed class ForEachAsyncFunction : AsyncSequenceFunctionBase
{
    public override string[] Names => ["ForEachAsync"];
    public override string[]? ParameterNames => ["source", "action"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;
    public override string? Documentation => "按顺序对每个元素等待异步动作";

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var action = RequireAsyncFunction(values[1], position, "ForEachAsync");
        var sourceEnumerator = InterpreterSourceEnumerator(manager);
        var task = AsyncSequenceRuntime.ForEachAsync(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(values[0], sourceEnumerator, token),
            InterpreterCallback(action, manager, position, "ForEachAsync"));
        return new TaskLangValue(ToVoidLangTask(task), default, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(ForEachAsyncFunction).GetMethod(nameof(Build))!);
    }

    public static Task<object?> Build(object? source, object? action) =>
        NativeAsyncSequenceRuntime.ForEachAsync(source, action);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(Task<object?>);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeAsyncSequenceRuntime.ForEachAsync(
            arguments[0],
            arguments[1],
            VmSourceEnumerator(),
            VmAsyncInvoker(arguments[1]));
}
