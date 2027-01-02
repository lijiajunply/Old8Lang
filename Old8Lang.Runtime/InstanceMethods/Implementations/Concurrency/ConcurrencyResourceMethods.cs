using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Concurrency;

/// <summary>
/// 并发资源包装对象的方法注册与执行桥接：同一套对象方法在解释器、IL 与虚拟机共享。
/// </summary>
public sealed class ConcurrencyResourceInstanceMethod : BaseInstanceMethod
{
    private readonly string[] _names;
    private readonly string[]? _parameterNames;
    private readonly int _minParameterCount;
    private readonly int _maxParameterCount;
    private readonly Type _targetType;
    private readonly Type _returnType;

    public ConcurrencyResourceInstanceMethod(Type targetType, string[] names, int minParameterCount,
        int maxParameterCount, Type returnType, string[]? parameterNames = null)
    {
        _targetType = targetType;
        _names = names;
        _minParameterCount = minParameterCount;
        _maxParameterCount = maxParameterCount;
        _returnType = returnType;
        _parameterNames = parameterNames;
    }

    public override string[] Names => _names;
    public override Type TargetType => _targetType;
    public override string[]? ParameterNames => _parameterNames;
    public override int MinParameterCount => _minParameterCount;
    public override int MaxParameterCount => _maxParameterCount;
    public override Type? DeclaredReturnType => _returnType;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var resource = (ConcurrencyResourceLangValue)instance;
        var arguments = EvaluateParameters(parameters, manager);
        return resource.InvokeFromLang(PrimaryName, arguments, position);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters) => _returnType;

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var resource = (ConcurrencyResourceLangValue)instance!;
        var languageArguments = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            languageArguments.Add(argument is LangValueType languageValue
                ? languageValue
                : LangValueType.ObjToValue(argument));

        var result = resource.InvokeFromLang(PrimaryName, languageArguments, new SourcePosition());
        return result switch
        {
            VoidLangValue or NullLangValue => null,
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            BoolLangValue boolValue => boolValue.Value,
            StringLangValue stringValue => stringValue.Value,
            CharLangValue charValue => charValue.Value,
            _ => IlValueBridge.Unwrap(result)
        };
    }

    public static void RegisterAll(InstanceMethodRegistry registry)
    {
        var voidType = typeof(void);

        void Add(Type target, string[] names, int min, int max, Type returnType,
            string[]? parameterNames = null) =>
            registry.Register(new ConcurrencyResourceInstanceMethod(target, names, min, max, returnType,
                parameterNames));

        // Mutex
        Add(typeof(MutexLangValue), ["Lock", "Acquire"], 0, 0, voidType);
        Add(typeof(MutexLangValue), ["TryLock", "TryAcquire"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(MutexLangValue), ["Unlock", "Release"], 0, 0, voidType);
        Add(typeof(MutexLangValue), ["Dispose"], 0, 0, voidType);

        // Semaphore
        Add(typeof(SemaphoreLangValue), ["Acquire"], 0, 0, voidType);
        Add(typeof(SemaphoreLangValue), ["TryAcquire"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(SemaphoreLangValue), ["Release"], 0, 0, voidType);
        Add(typeof(SemaphoreLangValue), ["Dispose"], 0, 0, voidType);

        // AtomicInt
        Add(typeof(AtomicIntLangValue), ["Get", "GetValue"], 0, 0, typeof(int));
        Add(typeof(AtomicIntLangValue), ["Set", "SetValue"], 1, 1, voidType, ["newValue"]);
        Add(typeof(AtomicIntLangValue), ["Increment"], 0, 0, typeof(int));
        Add(typeof(AtomicIntLangValue), ["Decrement"], 0, 0, typeof(int));
        Add(typeof(AtomicIntLangValue), ["Add"], 1, 1, typeof(int), ["delta"]);
        Add(typeof(AtomicIntLangValue), ["CompareAndSet"], 2, 2, typeof(bool),
            ["expectedValue", "newValue"]);
        Add(typeof(AtomicIntLangValue), ["Dispose"], 0, 0, voidType);

        // Channel
        Add(typeof(ChannelLangValue), ["Send"], 1, 1, voidType, ["value"]);
        Add(typeof(ChannelLangValue), ["TrySend"], 2, 2, typeof(bool), ["value", "timeoutMs"]);
        Add(typeof(ChannelLangValue), ["Receive"], 0, 0, typeof(object));
        Add(typeof(ChannelLangValue), ["TryReceive"], 1, 1, typeof(object), ["timeoutMs"]);
        Add(typeof(ChannelLangValue), ["Close"], 0, 0, voidType);
        Add(typeof(ChannelLangValue), ["Dispose"], 0, 0, voidType);

        // ReadWriteLock
        Add(typeof(ReadWriteLockLangValue), ["AcquireRead", "ReadLock"], 0, 0, voidType);
        Add(typeof(ReadWriteLockLangValue), ["ReleaseRead", "ReadUnlock"], 0, 0, voidType);
        Add(typeof(ReadWriteLockLangValue), ["AcquireWrite", "WriteLock"], 0, 0, voidType);
        Add(typeof(ReadWriteLockLangValue), ["ReleaseWrite", "WriteUnlock"], 0, 0, voidType);
        Add(typeof(ReadWriteLockLangValue), ["TryAcquireRead", "TryReadLock"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(ReadWriteLockLangValue), ["TryAcquireWrite", "TryWriteLock"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(ReadWriteLockLangValue), ["Dispose"], 0, 0, voidType);

        // CountDownLatch
        Add(typeof(CountDownLatchLangValue), ["CountDown"], 0, 0, voidType);
        Add(typeof(CountDownLatchLangValue), ["Wait"], 0, 0, voidType);
        Add(typeof(CountDownLatchLangValue), ["WaitTimeout"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(CountDownLatchLangValue), ["GetCount"], 0, 0, typeof(int));
        Add(typeof(CountDownLatchLangValue), ["Dispose"], 0, 0, voidType);

        // CyclicBarrier
        Add(typeof(CyclicBarrierLangValue), ["Await"], 0, 0, voidType);
        Add(typeof(CyclicBarrierLangValue), ["AwaitTimeout"], 1, 1, typeof(bool), ["timeoutMs"]);
        Add(typeof(CyclicBarrierLangValue), ["GetParticipantCount"], 0, 0, typeof(int));
        Add(typeof(CyclicBarrierLangValue), ["GetWaitingCount"], 0, 0, typeof(int));
        Add(typeof(CyclicBarrierLangValue), ["Dispose"], 0, 0, voidType);
    }
}
