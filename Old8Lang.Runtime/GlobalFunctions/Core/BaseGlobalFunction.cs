using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Execution;
using Old8Lang.Error;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Core;

/// <summary>
/// 全局函数抽象基类 - 提供通用的参数验证和错误处理
/// </summary>
public abstract class BaseGlobalFunction : IGlobalFunction
{
    /// <summary>
    /// 函数名称（支持多个别名）
    /// </summary>
    public abstract string[] Names { get; }

    /// <summary>
    /// 参数名称列表（用于支持命名参数）
    /// 默认返回 null，表示不支持命名参数
    /// 子类可以重写此属性以提供参数名称
    /// </summary>
    public virtual string[]? ParameterNames => null;

    /// <summary>
    /// 最小参数数量
    /// </summary>
    public abstract int MinParameterCount { get; }

    /// <summary>
    /// 最大参数数量（-1 表示不限制）
    /// </summary>
    public abstract int MaxParameterCount { get; }

    /// <summary>
    /// 参数类型列表（用于重载解析）
    /// 默认返回 null，表示接受任意类型（向后兼容）
    /// </summary>
    public virtual Type?[]? ParameterTypes => null;

    /// <summary>
    /// 声明的返回类型（用于 IDE 显示）
    /// 默认返回 null，表示动态类型
    /// </summary>
    public virtual Type? DeclaredReturnType => null;

    /// <summary>
    /// 函数文档说明
    /// 默认返回 null
    /// </summary>
    public virtual string? Documentation => null;

    /// <summary>
    /// 检查此函数是否可以接受给定的参数列表（数量与类型）。
    /// </summary>
    public virtual bool CanAccept(List<LangExpression> parameters)
        => CallableArgumentMatching.CanAccept(parameters, MinParameterCount, MaxParameterCount, ParameterTypes,
            TryGetParameterType, IsTypeCompatible);

    /// <summary>
    /// 计算此函数与给定参数列表的匹配分数；不匹配返回 -1。
    /// </summary>
    public virtual int CalculateMatchScore(List<LangExpression> parameters)
        => CanAccept(parameters)
            ? CallableArgumentMatching.CalculateMatchScore(parameters, ParameterTypes, TryGetParameterType,
                IsNumericConversion)
            : -1;

    /// <summary>
    /// 尝试获取表达式的类型。
    /// </summary>
    protected virtual Type? TryGetParameterType(LangExpression expression) => null;

    /// <summary>
    /// 检查两个类型是否兼容。
    /// </summary>
    protected virtual bool IsTypeCompatible(Type sourceType, Type targetType)
        => CallableArgumentMatching.IsTypeCompatible(sourceType, targetType, IsNumericConversion);

    /// <summary>
    /// 检查是否是数值类型之间的转换。
    /// </summary>
    protected virtual bool IsNumericConversion(Type sourceType, Type targetType)
        => CallableArgumentMatching.IsNumericConversion(sourceType, targetType);

    /// <summary>
    /// 解释器模式执行
    /// </summary>
    public LangValueType Execute(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        ValidateParameterCount(parameters.Count, position);
        return ExecuteInternal(parameters, manager, position);
    }

    /// <summary>
    /// 字节码模式执行（虚拟机模式）
    /// </summary>
    /// <remarks>
    /// 无返回值的原生函数（<c>Sleep</c> / <c>PrintLine</c> / 并发原语等）在 C# 侧返回 <c>null</c>，
    /// 但语言层语义是「没有值」（<see cref="VoidLangValue"/>），与 <c>null</c> 不同
    /// （解释器在 <c>ExecuteInternal</c> 里显式返回 <see cref="VoidLangValue"/>）。
    /// 这里按 IL 侧声明的返回类型归一化，使 <c>r &lt;- Sleep(1)</c> 之后 <c>r == null</c> 为 false，
    /// 与解释器一致。
    /// </remarks>
    public object? ExecuteInVM(object?[] arguments)
    {
        ValidateParameterCountForVM(arguments.Length);
        var result = ExecuteInVMInternal(arguments);
        return result ?? (ReturnsVoid ? VoidLangValue.Instance : null);
    }

    private bool? _returnsVoid;

    /// <summary>
    /// 该函数在语言层是否没有返回值
    /// </summary>
    /// <remarks>
    /// 与 IL 侧共用同一份声明（<see cref="GetReturnTypeInternal"/> 返回 <c>typeof(void)</c>），
    /// 避免两处清单漂移；判定失败时按「有返回值」处理。
    /// </remarks>
    public bool ReturnsVoid => _returnsVoid ??= DetectReturnsVoid();

    private bool DetectReturnsVoid()
    {
        try
        {
            // 全局函数的返回类型声明不依赖实参与局部变量表（仅用于取 typeof(void) 标记）
            return GetReturnTypeInternal([]) == typeof(void);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return false;
        }
    }

    /// <summary>
    /// 解释器模式执行的内部实现
    /// </summary>
    protected abstract LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position);

    /// <summary>
    /// 获取返回类型（语言层无返回值时归一化为 <see cref="VoidLangValue"/>）
    /// </summary>
    public Type GetReturnType(List<LangExpression> parameters)
    {
        var declared = GetReturnTypeInternal(parameters);
        return declared == typeof(void) ? typeof(VoidLangValue) : declared;
    }

    /// <summary>
    /// 获取返回类型的内部实现
    /// </summary>
    protected abstract Type GetReturnTypeInternal(List<LangExpression> parameters);

    /// <summary>
    /// 字节码模式执行的内部实现
    /// </summary>
    protected abstract object? ExecuteInVMInternal(object?[] arguments);

    /// <summary>
    /// 验证参数数量
    /// </summary>
    protected void ValidateParameterCount(int count, SourcePosition position)
    {
        if (count < MinParameterCount)
        {
            throw new ArgumentError(position, $"{Names[0]} 函数需要至少 {MinParameterCount} 个参数，但只提供了 {count} 个");
        }

        if (MaxParameterCount != -1 && count > MaxParameterCount)
        {
            throw new ArgumentError(position, $"{Names[0]} 函数最多接受 {MaxParameterCount} 个参数，但提供了 {count} 个");
        }
    }

    /// <summary>
    /// 验证参数数量（字节码模式）
    /// </summary>
    protected void ValidateParameterCountForVM(int count)
    {
        if (count < MinParameterCount)
        {
            throw new ArgumentException($"{Names[0]} 函数需要至少 {MinParameterCount} 个参数，但只提供了 {count} 个");
        }

        if (MaxParameterCount != -1 && count > MaxParameterCount)
        {
            throw new ArgumentException($"{Names[0]} 函数最多接受 {MaxParameterCount} 个参数，但提供了 {count} 个");
        }
    }

    /// <summary>
    /// 执行参数表达式并返回结果
    /// </summary>
    protected List<LangValueType> EvaluateParameters(List<LangExpression> parameters, VariateManager manager)
    {
        return [.. parameters.Select(p => p.Accept(RuntimeVisitors.CreateInterpreter(manager)))];
    }

    /// <summary>
    /// 获取主函数名称（第一个名称）
    /// </summary>
    protected string PrimaryName => Names[0];
}
