using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Concurrency;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// 并发资源对象风格入口的公共基类：内部持有既有 <see cref="ResourceManager"/> 资源 ID，
/// 方法直接委托同一底层实现，<see cref="Dispose"/> 供 using 自动释放。
/// </summary>
public abstract class ConcurrencyResourceLangValue : LangValueType, IDisposable
{
    public int ResourceId { get; }

    /// <summary>底层资源 ID；与 C 风格全局并发函数互通。</summary>
    public int Id => ResourceId;

    protected ConcurrencyResourceLangValue(int resourceId, SourcePosition position = default)
        : base(position)
    {
        ResourceId = resourceId;
    }

    public abstract string ResourceKind { get; }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        throw new NotSupportedException("并发资源对象不是 AST 节点，不支持 Visitor 访问");

    public override object GetValue() => ResourceId;

    public override string TypeToString() => ResourceKind;

    public override string ToString() => $"{ResourceKind}({ResourceId})";

    public void Dispose() => DisposeResource();

    protected abstract void DisposeResource();

    protected abstract LangValueType GetPropertyCore(string propertyName, SourcePosition position);

    protected abstract LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition position);

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
            return GetPropertyCore(id.IdName, id.Position);

        if (dotExpression is Instance instance)
        {
            if (instance.NamedArgs is { Count: > 0 })
            {
                throw new ArgumentError(instance.Position,
                    $"{ResourceKind}.{instance.Id.IdName} 不支持命名参数");
            }

            var arguments = instance.Ids
                .Select(argument => argument.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                .ToList();
            return InvokeFromLang(instance.Id.IdName, arguments, instance.Position);
        }

        return base.Dot(dotExpression, manager);
    }

    public LangValueType InvokeFromLang(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition position)
    {
        try
        {
            return InvokeMethodCore(methodName, arguments, position);
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationError(position, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationError(position, ex.Message);
        }
    }

    public LangValueType GetPropertyFromLang(string propertyName, SourcePosition position) =>
        GetPropertyCore(propertyName, position);

    protected LangValueType GetIdProperty() => new IntLangValue(ResourceId, Position);

    protected static void ExpectArguments(string methodName, IReadOnlyList<LangValueType> arguments, int expected,
        SourcePosition position)
    {
        if (arguments.Count != expected)
        {
            throw new ArgumentError(position,
                $"{methodName} 期望 {expected} 个参数，但提供了 {arguments.Count} 个");
        }
    }

    protected static int RequireInt(LangValueType value, string methodName, int argumentIndex,
        SourcePosition position)
    {
        if (value is IntLangValue intValue)
            return intValue.Value;
        throw new TypeError(position, "int", value.TypeToString(),
            $"{methodName} 的第 {argumentIndex + 1} 个参数必须是整数");
    }

    protected static IntLangValue ToInt(int value, SourcePosition position) => new(value, position);
    protected static BoolLangValue ToBool(bool value, SourcePosition position) => new(value, position);
    protected static VoidLangValue ToVoid(SourcePosition position) => new(position);

    /// <summary>把语言值转换为底层并发资源使用的原生值（与全局 ChannelSend 口径一致）。</summary>
    protected static object? ToNativeValue(LangValueType value) => value.GetValue();

    /// <summary>解析通道等资源表达式：接受整数 ID、Int 语言值或并发资源包装对象。</summary>
    public static bool TryGetResourceId(LangValueType value, out int resourceId)
    {
        switch (value)
        {
            case IntLangValue intValue:
                resourceId = intValue.Value;
                return true;
            case ConcurrencyResourceLangValue resource:
                resourceId = resource.ResourceId;
                return true;
            default:
                resourceId = 0;
                return false;
        }
    }

    /// <summary>解释器侧解析通道等资源表达式为资源 ID。</summary>
    public static int ResolveResourceId(LangValueType value, SourcePosition position)
    {
        if (TryGetResourceId(value, out var resourceId))
            return resourceId;
        throw new InvalidOperationError(position,
            $"Channel 参数必须是 Channel 或整数通道 ID，实际为 {value.TypeToString()}");
    }

    /// <summary>VM/IL 宿主侧解析资源 ID，供 select 编译产物与通道操作复用。</summary>
    public static int ResolveResourceId(object? value, SourcePosition position)
    {
        switch (value)
        {
            case int intValue:
                return intValue;
            case long longValue:
                return (int)longValue;
            case IntLangValue intLanguageValue:
                return intLanguageValue.Value;
            case ConcurrencyResourceLangValue resource:
                return resource.ResourceId;
            default:
                throw new InvalidOperationError(position,
                    $"Channel 表达式必须得到 Channel 或整数通道 ID，实际为 {value?.GetType().Name ?? "null"}");
        }
    }
}

public sealed class MutexLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "Mutex";
    protected override void DisposeResource() => ResourceManager.DisposeMutex(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) =>
        propertyName == "Id" ? GetIdProperty() : throw new AttributeError(pos, propertyName, ResourceKind);

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "Lock":
            case "Acquire":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.LockMutex(ResourceId);
                return ToVoid(pos);
            case "TryLock":
            case "TryAcquire":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.TryLockMutex(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "Unlock":
            case "Release":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.UnlockMutex(ResourceId);
                return ToVoid(pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeMutex(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class SemaphoreLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "Semaphore";
    protected override void DisposeResource() => ResourceManager.DisposeSemaphore(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) =>
        propertyName == "Id" ? GetIdProperty() : throw new AttributeError(pos, propertyName, ResourceKind);

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "Acquire":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.AcquireSemaphore(ResourceId);
                return ToVoid(pos);
            case "TryAcquire":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.TryAcquireSemaphore(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "Release":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.ReleaseSemaphore(ResourceId);
                return ToVoid(pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeSemaphore(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class AtomicIntLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "AtomicInt";
    protected override void DisposeResource() => ResourceManager.DisposeAtomicInt(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) => propertyName switch
    {
        "Id" => GetIdProperty(),
        "Value" => ToInt(ResourceManager.GetAtomicInt(ResourceId), pos),
        _ => throw new AttributeError(pos, propertyName, ResourceKind)
    };

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "Get":
            case "GetValue":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.GetAtomicInt(ResourceId), pos);
            case "Set":
            case "SetValue":
                ExpectArguments(methodName, arguments, 1, pos);
                ResourceManager.SetAtomicInt(ResourceId, RequireInt(arguments[0], methodName, 0, pos));
                return ToVoid(pos);
            case "Increment":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.IncrementAtomicInt(ResourceId), pos);
            case "Decrement":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.DecrementAtomicInt(ResourceId), pos);
            case "Add":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToInt(ResourceManager.AddAtomicInt(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "CompareAndSet":
                ExpectArguments(methodName, arguments, 2, pos);
                return ToBool(ResourceManager.CompareAndSetAtomicInt(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos),
                    RequireInt(arguments[1], methodName, 1, pos)), pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeAtomicInt(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class ChannelLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "Channel";
    protected override void DisposeResource() => ResourceManager.DisposeChannel(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) =>
        propertyName == "Id" ? GetIdProperty() : throw new AttributeError(pos, propertyName, ResourceKind);

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "Send":
                ExpectArguments(methodName, arguments, 1, pos);
                ResourceManager.SendChannel(ResourceId, ToNativeValue(arguments[0])!);
                return ToVoid(pos);
            case "TrySend":
                ExpectArguments(methodName, arguments, 2, pos);
                return ToBool(ResourceManager.TrySendChannel(ResourceId, ToNativeValue(arguments[0])!,
                    RequireInt(arguments[1], methodName, 1, pos)), pos);
            case "Receive":
                ExpectArguments(methodName, arguments, 0, pos);
                return LangValueType.ObjToValue(ResourceManager.ReceiveChannel(ResourceId), pos);
            case "TryReceive":
                ExpectArguments(methodName, arguments, 1, pos);
                var result = ResourceManager.TryReceiveChannel(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos));
                return result.Success
                    ? LangValueType.ObjToValue(result.Value, pos)
                    : new NullLangValue(pos);
            case "Close":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.CloseChannel(ResourceId);
                return ToVoid(pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeChannel(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class ReadWriteLockLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "ReadWriteLock";
    protected override void DisposeResource() => ResourceManager.DisposeReadWriteLock(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) =>
        propertyName == "Id" ? GetIdProperty() : throw new AttributeError(pos, propertyName, ResourceKind);

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "AcquireRead":
            case "ReadLock":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.AcquireReadLock(ResourceId);
                return ToVoid(pos);
            case "ReleaseRead":
            case "ReadUnlock":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.ReleaseReadLock(ResourceId);
                return ToVoid(pos);
            case "AcquireWrite":
            case "WriteLock":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.AcquireWriteLock(ResourceId);
                return ToVoid(pos);
            case "ReleaseWrite":
            case "WriteUnlock":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.ReleaseWriteLock(ResourceId);
                return ToVoid(pos);
            case "TryAcquireRead":
            case "TryReadLock":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.TryAcquireReadLock(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "TryAcquireWrite":
            case "TryWriteLock":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.TryAcquireWriteLock(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeReadWriteLock(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class CountDownLatchLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "CountDownLatch";
    protected override void DisposeResource() => ResourceManager.DisposeCountDownLatch(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) => propertyName switch
    {
        "Id" => GetIdProperty(),
        "Count" => ToInt(ResourceManager.GetCountDownLatchCount(ResourceId), pos),
        _ => throw new AttributeError(pos, propertyName, ResourceKind)
    };

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "CountDown":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.CountDown(ResourceId);
                return ToVoid(pos);
            case "Wait":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.WaitCountDownLatch(ResourceId);
                return ToVoid(pos);
            case "WaitTimeout":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.WaitCountDownLatchTimeout(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "GetCount":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.GetCountDownLatchCount(ResourceId), pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeCountDownLatch(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}

public sealed class CyclicBarrierLangValue(int resourceId, SourcePosition position = default)
    : ConcurrencyResourceLangValue(resourceId, position)
{
    public override string ResourceKind => "CyclicBarrier";
    protected override void DisposeResource() => ResourceManager.DisposeCyclicBarrier(ResourceId);

    protected override LangValueType GetPropertyCore(string propertyName, SourcePosition pos) => propertyName switch
    {
        "Id" => GetIdProperty(),
        "ParticipantCount" => ToInt(ResourceManager.GetCyclicBarrierParticipantCount(ResourceId), pos),
        "WaitingCount" => ToInt(ResourceManager.GetCyclicBarrierWaitingCount(ResourceId), pos),
        _ => throw new AttributeError(pos, propertyName, ResourceKind)
    };

    protected override LangValueType InvokeMethodCore(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition pos)
    {
        switch (methodName)
        {
            case "Await":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.AwaitCyclicBarrier(ResourceId);
                return ToVoid(pos);
            case "AwaitTimeout":
                ExpectArguments(methodName, arguments, 1, pos);
                return ToBool(ResourceManager.AwaitCyclicBarrierTimeout(ResourceId,
                    RequireInt(arguments[0], methodName, 0, pos)), pos);
            case "GetParticipantCount":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.GetCyclicBarrierParticipantCount(ResourceId), pos);
            case "GetWaitingCount":
                ExpectArguments(methodName, arguments, 0, pos);
                return ToInt(ResourceManager.GetCyclicBarrierWaitingCount(ResourceId), pos);
            case "Dispose":
                ExpectArguments(methodName, arguments, 0, pos);
                ResourceManager.DisposeCyclicBarrier(ResourceId);
                return ToVoid(pos);
            default:
                throw new AttributeError(pos, methodName, ResourceKind);
        }
    }
}
