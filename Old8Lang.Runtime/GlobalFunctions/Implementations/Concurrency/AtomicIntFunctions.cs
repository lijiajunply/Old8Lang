using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// AtomicIntCreate 函数 - 创建原子整数
/// </summary>
public sealed class AtomicIntCreateFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["AtomicIntCreate"];
    public override string[] ParameterNames => ["initialValue"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateAtomicInt));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.CreateAtomicInt(arguments[0]);
}

/// <summary>
/// AtomicIntGet 函数 - 获取原子整数的值
/// </summary>
public sealed class AtomicIntGetFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["AtomicIntGet"];
    public override string[] ParameterNames => ["atomicId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetAtomicInt));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.GetAtomicInt(arguments[0]);
}

/// <summary>
/// AtomicIntSet 函数 - 设置原子整数的值
/// </summary>
public sealed class AtomicIntSetFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["AtomicIntSet"];
    public override string[] ParameterNames => ["atomicId", "newValue"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.SetAtomicInt));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.SetAtomicInt(arguments[0], arguments[1]);
}

/// <summary>
/// AtomicIntIncrement 函数 - 原子自增
/// </summary>
public sealed class AtomicIntIncrementFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["AtomicIntIncrement"];
    public override string[] ParameterNames => ["atomicId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.IncrementAtomicInt));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.IncrementAtomicInt(arguments[0]);
}

/// <summary>
/// AtomicIntDecrement 函数 - 原子自减
/// </summary>
public sealed class AtomicIntDecrementFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["AtomicIntDecrement"];
    public override string[] ParameterNames => ["atomicId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DecrementAtomicInt));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.DecrementAtomicInt(arguments[0]);
}

/// <summary>
/// AtomicIntAdd 函数 - 原子加法
/// </summary>
public sealed class AtomicIntAddFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["AtomicIntAdd"];
    public override string[] ParameterNames => ["atomicId", "delta"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AddAtomicInt));

    protected override int Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.AddAtomicInt(arguments[0], arguments[1]);
}

/// <summary>
/// AtomicIntCompareAndSet 函数 - 原子比较并设置（CAS）
/// </summary>
public sealed class AtomicIntCompareAndSetFunction : IntResourceGlobalFunction<bool>
{
    public override string[] Names => ["AtomicIntCompareAndSet"];
    public override string[] ParameterNames => ["atomicId", "expectedValue", "newValue"];
    public override int MinParameterCount => 3;
    public override int MaxParameterCount => 3;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CompareAndSetAtomicInt));

    protected override bool Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.CompareAndSetAtomicInt(arguments[0], arguments[1], arguments[2]);
}

/// <summary>
/// AtomicIntDispose 函数 - 销毁原子整数
/// </summary>
public sealed class AtomicIntDisposeFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["AtomicIntDispose"];
    public override string[] ParameterNames => ["atomicId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeAtomicInt));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.DisposeAtomicInt(arguments[0]);
}