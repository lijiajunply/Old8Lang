using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Concurrency;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>并发资源对象构造器入口的公共实现。</summary>
public abstract class ConcurrencyConstructorFunctionBase : BaseGlobalFunction
{
    protected abstract LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position);
    protected abstract object CreateFromHost(object?[] arguments, SourcePosition position);

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager,
        SourcePosition position) =>
        CreateFromLanguage(EvaluateParameters(parameters, manager), position);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        CreateFromHost(arguments, new SourcePosition());

    protected static int RequireInt(LangValueType value, string constructorName, int index, SourcePosition position) =>
        value is IntLangValue intValue
            ? intValue.Value
            : throw new TypeError(position, "int", value.TypeToString(),
                $"{constructorName} 的第 {index + 1} 个参数必须是整数");

    protected static int RequireHostInt(object? value, string constructorName, int index, SourcePosition position)
    {
        try
        {
            return ConcurrencyIlHelpers.RequireIntArgument(value);
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (Exception)
        {
            throw new TypeError(position, "int", value?.GetType().Name ?? "null",
                $"{constructorName} 的第 {index + 1} 个参数必须是整数");
        }
    }

    protected static void ExpectLanguageCount(List<LangValueType> arguments, int expected, string name,
        SourcePosition position)
    {
        if (arguments.Count != expected)
            throw new ArgumentError(position, $"{name} 期望 {expected} 个参数，但提供了 {arguments.Count} 个");
    }

    protected static T GuardCreate<T>(SourcePosition position, Func<T> factory)
    {
        try
        {
            return factory();
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationError(position, ex.Message);
        }
    }
}

public sealed class MutexConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["Mutex"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        ExpectLanguageCount(arguments, 0, "Mutex", position);
        return new MutexLangValue(ResourceManager.CreateMutex(), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length != 0)
            throw new ArgumentError(position, $"Mutex 期望 0 个参数，但提供了 {arguments.Length} 个");
        return new MutexLangValue(ResourceManager.CreateMutex(), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(MutexLangValue);
}

public sealed class SemaphoreConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["Semaphore"];
    public override string[] ParameterNames => ["initialCount", "maxCount"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        ExpectLanguageCount(arguments, 2, "Semaphore", position);
        var initial = RequireInt(arguments[0], "Semaphore", 0, position);
        var max = RequireInt(arguments[1], "Semaphore", 1, position);
        return new SemaphoreLangValue(GuardCreate(position, () => ResourceManager.CreateSemaphore(initial, max)), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length != 2)
            throw new ArgumentError(position, $"Semaphore 期望 2 个参数，但提供了 {arguments.Length} 个");
        var initial = RequireHostInt(arguments[0], "Semaphore", 0, position);
        var max = RequireHostInt(arguments[1], "Semaphore", 1, position);
        return new SemaphoreLangValue(GuardCreate(position, () => ResourceManager.CreateSemaphore(initial, max)), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(SemaphoreLangValue);
}

public sealed class AtomicIntConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["AtomicInt"];
    public override string[] ParameterNames => ["initialValue"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        if (arguments.Count > 1)
            throw new ArgumentError(position, $"AtomicInt 期望 0 或 1 个参数，但提供了 {arguments.Count} 个");
        var initial = arguments.Count == 1 ? RequireInt(arguments[0], "AtomicInt", 0, position) : 0;
        return new AtomicIntLangValue(ResourceManager.CreateAtomicInt(initial), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length > 1)
            throw new ArgumentError(position, $"AtomicInt 期望 0 或 1 个参数，但提供了 {arguments.Length} 个");
        var initial = arguments.Length == 1 ? RequireHostInt(arguments[0], "AtomicInt", 0, position) : 0;
        return new AtomicIntLangValue(ResourceManager.CreateAtomicInt(initial), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(AtomicIntLangValue);
}

public sealed class ChannelConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["Channel"];
    public override string[] ParameterNames => ["capacity"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        if (arguments.Count > 1)
            throw new ArgumentError(position, $"Channel 期望 0 或 1 个参数，但提供了 {arguments.Count} 个");
        if (arguments.Count == 0)
            return new ChannelLangValue(ResourceManager.CreateChannel(), position);
        var capacity = RequireInt(arguments[0], "Channel", 0, position);
        return new ChannelLangValue(GuardCreate(position, () => ResourceManager.CreateBoundedChannel(capacity)), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length > 1)
            throw new ArgumentError(position, $"Channel 期望 0 或 1 个参数，但提供了 {arguments.Length} 个");
        if (arguments.Length == 0)
            return new ChannelLangValue(ResourceManager.CreateChannel(), position);
        var capacity = RequireHostInt(arguments[0], "Channel", 0, position);
        return new ChannelLangValue(GuardCreate(position, () => ResourceManager.CreateBoundedChannel(capacity)), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(ChannelLangValue);
}

public sealed class ReadWriteLockConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["ReadWriteLock"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        ExpectLanguageCount(arguments, 0, "ReadWriteLock", position);
        return new ReadWriteLockLangValue(ResourceManager.CreateReadWriteLock(), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length != 0)
            throw new ArgumentError(position, $"ReadWriteLock 期望 0 个参数，但提供了 {arguments.Length} 个");
        return new ReadWriteLockLangValue(ResourceManager.CreateReadWriteLock(), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(ReadWriteLockLangValue);
}

public sealed class CountDownLatchConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["CountDownLatch"];
    public override string[] ParameterNames => ["count"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        ExpectLanguageCount(arguments, 1, "CountDownLatch", position);
        var count = RequireInt(arguments[0], "CountDownLatch", 0, position);
        return new CountDownLatchLangValue(GuardCreate(position, () => ResourceManager.CreateCountDownLatch(count)), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length != 1)
            throw new ArgumentError(position, $"CountDownLatch 期望 1 个参数，但提供了 {arguments.Length} 个");
        var count = RequireHostInt(arguments[0], "CountDownLatch", 0, position);
        return new CountDownLatchLangValue(GuardCreate(position, () => ResourceManager.CreateCountDownLatch(count)), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(CountDownLatchLangValue);
}

public sealed class CyclicBarrierConstructorFunction : ConcurrencyConstructorFunctionBase
{
    public override string[] Names => ["CyclicBarrier"];
    public override string[] ParameterNames => ["participantCount"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType CreateFromLanguage(List<LangValueType> arguments, SourcePosition position)
    {
        ExpectLanguageCount(arguments, 1, "CyclicBarrier", position);
        var participants = RequireInt(arguments[0], "CyclicBarrier", 0, position);
        return new CyclicBarrierLangValue(
            GuardCreate(position, () => ResourceManager.CreateCyclicBarrier(participants)), position);
    }

    protected override object CreateFromHost(object?[] arguments, SourcePosition position)
    {
        if (arguments.Length != 1)
            throw new ArgumentError(position, $"CyclicBarrier 期望 1 个参数，但提供了 {arguments.Length} 个");
        var participants = RequireHostInt(arguments[0], "CyclicBarrier", 0, position);
        return new CyclicBarrierLangValue(
            GuardCreate(position, () => ResourceManager.CreateCyclicBarrier(participants)), position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(CyclicBarrierLangValue);
}
