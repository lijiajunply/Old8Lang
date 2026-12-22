using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Concurrency;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Runtime;

/// <summary>解释器侧异步序列操作共用的值与来源适配，全局函数和实例方法都从这里走。</summary>
public static class AsyncSequenceLanguageRuntime
{
    public static LangValueType RequireAsyncFunction(LangValueType value, SourcePosition position, string name) =>
        value switch
        {
            AsyncFuncLangValue or FuncLangValue => value,
            _ => throw new TypeError(position,
                $"类型不匹配: {name} 的回调必须是函数，但得到 {value.GetType().Name}")
        };

    public static int RequirePositiveCount(LangValueType value, SourcePosition position, string name)
    {
        var count = LazySequenceLanguageRuntime.RequireCount(value, position, name);
        if (count <= 0)
        {
            throw new ArgumentError(position, $"{name} 必须大于 0");
        }

        return count;
    }

    public static bool RequireBool(LangValueType value, SourcePosition position, string name) =>
        value is BoolLangValue boolValue
            ? boolValue.Value
            : throw new TypeError(position,
                $"类型不匹配: {name} 必须是布尔值，但得到 {value.GetType().Name}");

    public static CancellationToken ToCancellationToken(LangValueType value, SourcePosition position) =>
        value switch
        {
            CancellationTokenLangValue tokenValue => tokenValue.Token,
            CancellationTokenSourceLangValue sourceValue => sourceValue.Token.Token,
            IntLangValue ctsId => ResourceManager.GetCancellationToken(ctsId.Value),
            _ => throw new TypeError(position,
                $"类型不匹配: WithCancellation 的 token 必须是取消令牌，但得到 {value.GetType().Name}")
        };

    public static Func<object?, IEnumerable<object?>?> InterpreterSourceEnumerator(VariateManager manager) =>
        source => source is LangValueType langValue
            ? LazySequenceLanguageRuntime.EnumerateSource(langValue, manager)
            : null;

    public static async IAsyncEnumerable<object?> EnumerateSourceAsync(
        LangValueType source,
        VariateManager manager,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (source is AsyncGeneratorLangValue or AsyncStreamLangValue)
        {
            var key = source is AsyncStreamLangValue stream ? (object)stream._generator : source;
            var guarded = LazySequenceRuntime.GuardSingleShotAsync(
                key,
                () => new InterpreterAsyncGeneratorEnumerable(source, manager),
                source.Position);
            await foreach (var item in guarded.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }

            yield break;
        }

        await foreach (var item in AsyncSequenceRuntime.EnumerateSourceAsync(
                           source, InterpreterSourceEnumerator(manager), cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return item;
        }
    }

    public static Func<object?, CancellationToken, Task<object?>> InterpreterCallback(
        LangValueType callback,
        VariateManager manager,
        SourcePosition position,
        string name)
    {
        return async (item, token) =>
        {
            var argument = item as LangValueType ?? LangValueType.ObjToValue(item, position);
            switch (callback)
            {
                case AsyncFuncLangValue asyncFunc:
                    return await asyncFunc.RunAsync(manager, [argument], token)
                        .Task.ConfigureAwait(false);
                case FuncLangValue function:
                {
                    var result = function.Run(manager, [argument]);
                    if (result is TaskLangValue taskLangValue)
                    {
                        return await taskLangValue.Task.ConfigureAwait(false);
                    }

                    throw new TypeError(position,
                        $"类型不匹配: {name} 的回调必须返回任务，但得到 {result.GetType().Name}");
                }
                default:
                    throw new TypeError(position,
                        $"类型不匹配: {name} 的回调必须是函数，但得到 {callback.GetType().Name}");
            }
        };
    }

    public static async Task<LangValueType> ToListLangTask(Task<List<object?>> task, SourcePosition position)
    {
        var items = await task.ConfigureAwait(false);
        return new ListLangValue(
            items.Select(item => item as LangValueType ?? LangValueType.ObjToValue(item, position)).ToList(),
            null,
            position);
    }

    public static async Task<LangValueType> ToVoidLangTask(Task<object?> task)
    {
        await task.ConfigureAwait(false);
        return VoidLangValue.Instance;
    }

    private sealed class InterpreterAsyncGeneratorEnumerable(
        LangValueType source,
        VariateManager manager) : IAsyncEnumerable<object?>
    {
        public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Enumerator(source, manager, cancellationToken);
    }

    private sealed class Enumerator : IAsyncEnumerator<object?>
    {
        private readonly Func<TaskLangValue> _run;
        private readonly Func<AsyncGeneratorLangValue.AsyncGeneratorState> _state;
        private readonly Func<LangValueType?> _next;
        private readonly Action _close;
        private readonly CancellationToken _token;
        private readonly CancellationTokenRegistration _registration;
        private bool _done;

        public Enumerator(LangValueType source, VariateManager manager, CancellationToken token)
        {
            _token = token;
            switch (source)
            {
                case AsyncStreamLangValue stream:
                    _run = () => stream.RunAsync(manager);
                    _state = () => stream.State;
                    _next = () => stream.NextValue;
                    _close = stream.Close;
                    _registration = token.Register(stream.Cancel);
                    break;
                case AsyncGeneratorLangValue generator:
                    _run = () => generator.RunAsync(manager);
                    _state = () => generator.State;
                    _next = () => generator.NextValue;
                    _close = generator.Close;
                    _registration = token.Register(generator.Cancel);
                    break;
                default:
                    throw new InvalidOperationException("异步来源适配器只接受异步生成器或异步流");
            }
        }

        public object? Current { get; private set; }

        public async ValueTask<bool> MoveNextAsync()
        {
            if (_done)
            {
                return false;
            }

            try
            {
                while (true)
                {
                    if (_token.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(_token);
                    }

                    await _run().Task.ConfigureAwait(false);
                    if (_state() == AsyncGeneratorLangValue.AsyncGeneratorState.Completed)
                    {
                        _done = true;
                        return false;
                    }

                    var value = _next();
                    if (value is null)
                    {
                        continue;
                    }

                    Current = value;
                    return true;
                }
            }
            catch (OperationCanceledException) when (_token.IsCancellationRequested)
            {
                _done = true;
                _registration.Dispose();
                try
                {
                    _close();
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 原取消优先于清理异常
                }

                throw new OperationCanceledException(_token);
            }
            catch
            {
                _done = true;
                _registration.Dispose();
                try
                {
                    _close();
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 原异常优先于清理异常
                }

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            _registration.Dispose();
            if (_done)
            {
                return ValueTask.CompletedTask;
            }

            _done = true;
            try
            {
                _close();
                return ValueTask.CompletedTask;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                return ValueTask.FromException(ex);
            }
        }
    }
}
