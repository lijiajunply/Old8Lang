using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Concurrency;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// CyclicBarrierCreate 函数 - 创建循环栅栏
/// </summary>
public sealed class CyclicBarrierCreateFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierCreate"];
    public override string[] ParameterNames => ["participantCount"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int participantCount = ((IntLangValue)results[0]).Value;
        int id = ResourceManager.CreateCyclicBarrier(participantCount);
        return new IntLangValue(id);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 participantCount 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.CreateCyclicBarrier(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateCyclicBarrier));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        int participantCount = Convert.ToInt32(arguments[0]);
        return ResourceManager.CreateCyclicBarrier(participantCount);
    }
}

/// <summary>
/// CyclicBarrierAwait 函数 - 等待所有参与者到达栅栏
/// </summary>
public sealed class CyclicBarrierAwaitFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierAwait"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int barrierId = ((IntLangValue)results[0]).Value;
        ResourceManager.AwaitCyclicBarrier(barrierId);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 barrierId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.AwaitCyclicBarrier(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AwaitCyclicBarrier));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        int barrierId = Convert.ToInt32(arguments[0]);
        ResourceManager.AwaitCyclicBarrier(barrierId);
        return null;
    }
}

/// <summary>
/// CyclicBarrierAwaitTimeout 函数 - 等待所有参与者到达栅栏（带超时）
/// </summary>
public sealed class CyclicBarrierAwaitTimeoutFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierAwaitTimeout"];
    public override string[] ParameterNames => ["barrierId", "timeoutMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int barrierId = ((IntLangValue)results[0]).Value;
        int timeoutMs = ((IntLangValue)results[1]).Value;
        bool success = ResourceManager.AwaitCyclicBarrierTimeout(barrierId, timeoutMs);
        return new BoolLangValue(success);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 barrierId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 加载 timeoutMs 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[1], ilGenerator, local);

        // 调用 ResourceManager.AwaitCyclicBarrierTimeout(int, int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.AwaitCyclicBarrierTimeout));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        int barrierId = Convert.ToInt32(arguments[0]);
        int timeoutMs = Convert.ToInt32(arguments[1]);
        return ResourceManager.AwaitCyclicBarrierTimeout(barrierId, timeoutMs);
    }
}

/// <summary>
/// CyclicBarrierGetParticipantCount 函数 - 获取循环栅栏的参与者数量
/// </summary>
public sealed class CyclicBarrierGetParticipantCountFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierGetParticipantCount"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int barrierId = ((IntLangValue)results[0]).Value;
        int count = ResourceManager.GetCyclicBarrierParticipantCount(barrierId);
        return new IntLangValue(count);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 barrierId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.GetCyclicBarrierParticipantCount(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetCyclicBarrierParticipantCount));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        int barrierId = Convert.ToInt32(arguments[0]);
        return ResourceManager.GetCyclicBarrierParticipantCount(barrierId);
    }
}

/// <summary>
/// CyclicBarrierGetWaitingCount 函数 - 获取当前等待的参与者数量
/// </summary>
public sealed class CyclicBarrierGetWaitingCountFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierGetWaitingCount"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int barrierId = ((IntLangValue)results[0]).Value;
        int count = ResourceManager.GetCyclicBarrierWaitingCount(barrierId);
        return new IntLangValue(count);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 barrierId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.GetCyclicBarrierWaitingCount(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.GetCyclicBarrierWaitingCount));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        int barrierId = Convert.ToInt32(arguments[0]);
        return ResourceManager.GetCyclicBarrierWaitingCount(barrierId);
    }
}

/// <summary>
/// CyclicBarrierDispose 函数 - 销毁循环栅栏
/// </summary>
public sealed class CyclicBarrierDisposeFunction : BaseGlobalFunction
{
    public override string[] Names => ["CyclicBarrierDispose"];
    public override string[] ParameterNames => ["barrierId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int barrierId = ((IntLangValue)results[0]).Value;
        ResourceManager.DisposeCyclicBarrier(barrierId);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 barrierId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.DisposeCyclicBarrier(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeCyclicBarrier));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        int barrierId = Convert.ToInt32(arguments[0]);
        ResourceManager.DisposeCyclicBarrier(barrierId);
        return null;
    }
}
