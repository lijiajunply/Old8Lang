using System.Reflection;
using Old8Lang.Concurrency;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// CreateCancellationTokenSource 函数 - 创建取消令牌源
/// </summary>
public sealed class CreateCancellationTokenSourceFunction : IntResourceGlobalFunction<int>
{
    public override string[] Names => ["CreateCancellationTokenSource"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateCancellationTokenSource));

    protected override int Invoke(ReadOnlySpan<int> arguments) => ResourceManager.CreateCancellationTokenSource();
}

/// <summary>
/// Cancel 函数 - 取消令牌源
/// </summary>
public sealed class CancelFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["Cancel"];
    public override string[] ParameterNames => ["ctsId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.Cancel));

    protected override void Invoke(ReadOnlySpan<int> arguments) => ResourceManager.Cancel(arguments[0]);
}

/// <summary>
/// CancelAfter 函数 - 延迟取消令牌源
/// </summary>
public sealed class CancelAfterFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["CancelAfter"];
    public override string[] ParameterNames => ["ctsId", "delayMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CancelAfter));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.CancelAfter(arguments[0], arguments[1]);
}

/// <summary>
/// DisposeCancellationTokenSource 函数 - 销毁取消令牌源
/// </summary>
public sealed class DisposeCancellationTokenSourceFunction : IntVoidResourceGlobalFunction
{
    public override string[] Names => ["DisposeCancellationTokenSource"];
    public override string[] ParameterNames => ["ctsId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override MethodInfo ResourceMethod =>
        GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeCancellationTokenSource));

    protected override void Invoke(ReadOnlySpan<int> arguments) =>
        ResourceManager.DisposeCancellationTokenSource(arguments[0]);
}