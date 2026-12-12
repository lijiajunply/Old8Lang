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
/// CreateCancellationTokenSource 函数 - 创建取消令牌源
/// </summary>
public sealed class CreateCancellationTokenSourceFunction : BaseGlobalFunction
{
    public override string[] Names => ["CreateCancellationTokenSource"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        int id = ResourceManager.CreateCancellationTokenSource();
        return new IntLangValue(id);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CreateCancellationTokenSource));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return ResourceManager.CreateCancellationTokenSource();
    }
}

/// <summary>
/// Cancel 函数 - 取消令牌源
/// </summary>
public sealed class CancelFunction : BaseGlobalFunction
{
    public override string[] Names => ["Cancel"];
    public override string[] ParameterNames => ["ctsId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int ctsId = ((IntLangValue)results[0]).Value;
        ResourceManager.Cancel(ctsId);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 ctsId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.Cancel(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.Cancel));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        int ctsId = Convert.ToInt32(arguments[0]);
        ResourceManager.Cancel(ctsId);
        return null;
    }
}

/// <summary>
/// CancelAfter 函数 - 延迟取消令牌源
/// </summary>
public sealed class CancelAfterFunction : BaseGlobalFunction
{
    public override string[] Names => ["CancelAfter"];
    public override string[] ParameterNames => ["ctsId", "delayMs"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int ctsId = ((IntLangValue)results[0]).Value;
        int delayMs = ((IntLangValue)results[1]).Value;
        ResourceManager.CancelAfter(ctsId, delayMs);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 ctsId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 加载 delayMs 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[1], ilGenerator, local);

        // 调用 ResourceManager.CancelAfter(int, int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.CancelAfter));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        int ctsId = Convert.ToInt32(arguments[0]);
        int delayMs = Convert.ToInt32(arguments[1]);
        ResourceManager.CancelAfter(ctsId, delayMs);
        return null;
    }
}

/// <summary>
/// DisposeCancellationTokenSource 函数 - 销毁取消令牌源
/// </summary>
public sealed class DisposeCancellationTokenSourceFunction : BaseGlobalFunction
{
    public override string[] Names => ["DisposeCancellationTokenSource"];
    public override string[] ParameterNames => ["ctsId"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        int ctsId = ((IntLangValue)results[0]).Value;
        ResourceManager.DisposeCancellationTokenSource(ctsId);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载 ctsId 参数
        ConcurrencyIlHelpers.EmitLoadIntArgument(parameters[0], ilGenerator, local);

        // 调用 ResourceManager.DisposeCancellationTokenSource(int)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ResourceManager), nameof(ResourceManager.DisposeCancellationTokenSource));
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, method, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        int ctsId = Convert.ToInt32(arguments[0]);
        ResourceManager.DisposeCancellationTokenSource(ctsId);
        return null;
    }
}
