using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations.Concurrency;

/// <summary>
/// 以 int 实参调用 ResourceManager 静态方法并返回 int/bool 的并发全局函数骨架。
/// </summary>
/// <remarks>
/// 解释器按 <see cref="IntLangValue"/> 取值，VM 沿用 <see cref="Convert.ToInt32(object?)"/>，
/// IL 侧统一用 <see cref="ConcurrencyIlHelpers.EmitLoadIntArgument"/> 处理实参转换。
/// </remarks>
public abstract class IntResourceGlobalFunction<TResult> : BaseGlobalFunction
    where TResult : struct
{
    /// <summary>被包装的 ResourceManager 静态方法，用于 IL 调用点。</summary>
    protected abstract MethodInfo ResourceMethod { get; }

    /// <summary>用已转换的 int 实参调用资源方法。</summary>
    protected abstract TResult Invoke(ReadOnlySpan<int> arguments);

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        Span<int> arguments = results.Count <= 8 ? stackalloc int[results.Count] : new int[results.Count];
        for (var i = 0; i < arguments.Length; i++)
            arguments[i] = ((IntLangValue)results[i]).Value;

        return Wrap(Invoke(arguments));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        foreach (var parameter in parameters)
            ConcurrencyIlHelpers.EmitLoadIntArgument(parameter, ilGenerator, local);
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, ResourceMethod, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(TResult);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        Span<int> values = arguments.Length <= 8 ? stackalloc int[arguments.Length] : new int[arguments.Length];
        for (var i = 0; i < values.Length; i++)
            values[i] = Convert.ToInt32(arguments[i]);

        return Invoke(values);
    }

    private static LangValueType Wrap(TResult value) => value switch
    {
        int intValue => new IntLangValue(intValue),
        bool boolValue => new BoolLangValue(boolValue),
        _ => throw new NotSupportedException($"不支持的返回类型 {typeof(TResult)}")
    };
}

/// <summary>
/// 以 int 实参调用 ResourceManager 静态方法且无返回值的并发全局函数骨架。
/// </summary>
public abstract class IntVoidResourceGlobalFunction : BaseGlobalFunction
{
    /// <summary>被包装的 ResourceManager 静态方法，用于 IL 调用点。</summary>
    protected abstract MethodInfo ResourceMethod { get; }

    /// <summary>用已转换的 int 实参调用资源方法。</summary>
    protected abstract void Invoke(ReadOnlySpan<int> arguments);

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        Span<int> arguments = results.Count <= 8 ? stackalloc int[results.Count] : new int[results.Count];
        for (var i = 0; i < arguments.Length; i++)
            arguments[i] = ((IntLangValue)results[i]).Value;

        Invoke(arguments);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        foreach (var parameter in parameters)
            ConcurrencyIlHelpers.EmitLoadIntArgument(parameter, ilGenerator, local);
        GlobalFunctionIlBoundary.EmitCall(ilGenerator, PrimaryName, ResourceMethod, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        Span<int> values = arguments.Length <= 8 ? stackalloc int[arguments.Length] : new int[arguments.Length];
        for (var i = 0; i < values.Length; i++)
            values[i] = Convert.ToInt32(arguments[i]);

        Invoke(values);
        return null;
    }
}