using Old8Lang.Bytecode.VM;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Execution;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 实例方法抽象基类 - 提供通用的参数验证和错误处理
/// </summary>
public abstract class BaseInstanceMethod : IInstanceMethod
{
    /// <summary>
    /// 方法名称（支持多个别名）
    /// </summary>
    public abstract string[] Names { get; }

    /// <summary>
    /// 目标类型（此方法适用的类型）
    /// </summary>
    public abstract Type TargetType { get; }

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
    /// 方法文档说明
    /// 默认返回 null
    /// </summary>
    public virtual string? Documentation => null;

    /// <inheritdoc cref="IInstanceMethod.PropagatesCallbackThrow"/>
    public virtual bool PropagatesCallbackThrow => false;

    /// <summary>
    /// 检查此方法是否可以接受给定的参数列表（数量与类型）。
    /// </summary>
    public virtual bool CanAccept(List<LangExpression> parameters)
        => CallableArgumentMatching.CanAccept(parameters, MinParameterCount, MaxParameterCount, ParameterTypes,
            TryGetParameterType, IsTypeCompatible);

    /// <summary>
    /// 计算此方法与给定参数列表的匹配分数；不匹配返回 -1。
    /// </summary>
    public virtual int CalculateMatchScore(List<LangExpression> parameters)
        => CanAccept(parameters)
            ? CallableArgumentMatching.CalculateMatchScore(parameters, ParameterTypes, TryGetParameterType,
                IsNumericConversion)
            : -1;

    /// <summary>
    /// 尝试获取表达式的类型。
    /// </summary>
    protected virtual Type? TryGetParameterType(LangExpression expression)
    {
        // IL 桥接把已经求值的语言值作为表达式传入；此时按值本身判断类型，
        // 否则运行期无法在重载组里选中带谓词/比较器的版本。
        if (expression is BridgedArgumentExpression bridged)
        {
            return bridged.Value is FuncLangValue ? typeof(FuncLangValue) : bridged.Value.GetType();
        }

        // 匿名函数（lambda）作为参数时按「函数值」处理，而不是用它的返回类型参与重载解析。
        if (expression is FuncLangValue { IsLambdaExpression: true } or LambdaExpression)
            return typeof(FuncLangValue);

        return null;
    }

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
    public LangValueType Execute(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        ValidateInstance(instance, position);
        ValidateParameterCount(parameters.Count, position);
        return ExecuteInternal(instance, parameters, manager, position);
    }

    /// <summary>
    /// 字节码模式执行（虚拟机模式）
    /// </summary>
    /// <remarks>
    /// 与全局函数同理：无返回值的原生实例方法（如 <c>Dictionary.Clear()</c>）在 C# 侧返回 <c>null</c>，
    /// 语言层应看到「没有值」（<see cref="VoidLangValue"/>）而不是 <c>null</c>。
    /// </remarks>
    public object? ExecuteInVM(object? instance, object?[] arguments)
    {
        object? result;
        try
        {
            ValidateInstanceForVM(instance);
            ValidateParameterCountForVM(arguments.Length);
            result = ExecuteInVMInternal(instance, arguments);
        }
        // 语言错误直接穿过 VM 回调边界，逐层捕获并重抛可能耗尽递归保护预留的栈。
        catch (Exception ex) when (ex is not Old8Exception && PropagatesCallbackThrow && ex is ILanguageThrow)
        {
            throw;
        }
        catch (NotSupportedException)
        {
            // VM 依赖该异常判定「原生方法不可用」并回退，不能改写为语言错误。
            throw;
        }
        catch (IndexOutOfRangeException ex)
        {
            throw new IndexError(new SourcePosition(), ex.Message);
        }
        catch (FormatException ex)
        {
            throw new CastError(new SourcePosition(), ex.Message);
        }
        catch (ArgumentException ex)
        {
            // 与解释器实例方法边界的包装保持一致：宿主参数异常视为非法操作。
            throw new InvalidOperationError(new SourcePosition(),
                $"{PrimaryName} 方法调用失败: {ex.Message}");
        }
        catch (KeyNotFoundException ex)
        {
            throw new InvalidOperationError(new SourcePosition(), ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationError(new SourcePosition(), ex.Message);
        }
        catch (Exception ex) when (ex is not Old8Exception)
        {
            // 兜底：实例方法实现不得把宿主异常泄漏给语言层。
            throw new InvalidOperationError(new SourcePosition(), $"{PrimaryName} 方法调用失败: {ex.Message}");
        }

        return result ?? (ReturnsVoid(instance) ? VoidLangValue.Instance : null);
    }

    private readonly Dictionary<Type, bool> _returnsVoidCache = new();

    /// <summary>
    /// 该方法在语言层是否没有返回值（IL 侧声明 <c>typeof(void)</c>）
    /// </summary>
    private bool ReturnsVoid(object? instance)
    {
        var instanceType = instance?.GetType() ?? TargetType;
        lock (_returnsVoidCache)
        {
            if (_returnsVoidCache.TryGetValue(instanceType, out var cached))
            {
                return cached;
            }
        }

        bool returnsVoid;
        try
        {
            // 返回类型声明不依赖实参（唯一依赖参数的 ThreadJoinMethod 返回的不是 void）
            returnsVoid = GetReturnTypeInternal(instanceType, []) == typeof(void);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            returnsVoid = false;
        }

        lock (_returnsVoidCache)
        {
            _returnsVoidCache[instanceType] = returnsVoid;
        }

        return returnsVoid;
    }

    /// <summary>
    /// 解释器模式执行的内部实现
    /// </summary>
    protected abstract LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position);

    /// <summary>
    /// 获取返回类型（语言层无返回值时归一化为 <see cref="VoidLangValue"/>）
    /// </summary>
    public Type GetReturnType(Type instanceType, List<LangExpression> parameters)
    {
        var declared = GetReturnTypeInternal(instanceType, parameters);
        return declared == typeof(void) ? typeof(VoidLangValue) : declared;
    }

    /// <summary>
    /// 获取返回类型的内部实现
    /// </summary>
    protected abstract Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters);

    /// <summary>
    /// 字节码模式执行的内部实现
    /// </summary>
    protected abstract object? ExecuteInVMInternal(object? instance, object?[] arguments);

    /// <summary>
    /// 验证实例类型
    /// </summary>
    protected void ValidateInstance(LangValueType instance, SourcePosition position)
    {
        if (instance == null)
        {
            throw new InvalidOperationError(position, $"{PrimaryName} 方法的实例不能为 null");
        }

        var instanceType = instance.GetType();
        if (!TargetType.IsAssignableFrom(instanceType))
        {
            throw new InvalidOperationError(position,
                $"{PrimaryName} 方法只能在 {TargetType.Name} 类型上调用，但实际类型是 {instanceType.Name}");
        }
    }

    /// <summary>
    /// 验证实例类型（字节码模式）
    /// </summary>
    protected void ValidateInstanceForVM(object? instance)
    {
        if (instance == null)
        {
            throw new ArgumentNullException(nameof(instance), $"{PrimaryName} 方法的实例不能为 null");
        }

        var instanceType = instance.GetType();

        // 直接类型匹配（LangValueType 通用方法在 VM 模式下允许任意非 null 对象，如异常/类实例）
        if (TargetType == typeof(LangValueType) || TargetType.IsAssignableFrom(instanceType))
        {
            return;
        }

        // 检查类型等价（VM 模式下的类型映射）
        if (IsEquivalentType(instanceType, TargetType))
        {
            return;
        }

        throw new ArgumentException(
            $"{PrimaryName} 方法只能在 {TargetType.Name} 类型上调用，但实际类型是 {instanceType.Name}",
            nameof(instance));
    }

    /// <summary>
    /// 检查两个类型是否等价（用于 VM 模式）
    /// </summary>
    private static bool IsEquivalentType(Type actualType, Type targetType)
    {
        return VMTypeMapper.IsEquivalentType(actualType, targetType);
    }

    /// <summary>
    /// 验证参数数量
    /// </summary>
    protected void ValidateParameterCount(int count, SourcePosition position)
    {
        if (count < MinParameterCount)
        {
            throw new ArgumentError(position,
                $"{PrimaryName} 方法需要至少 {MinParameterCount} 个参数，但只提供了 {count} 个");
        }

        if (MaxParameterCount != -1 && count > MaxParameterCount)
        {
            throw new ArgumentError(position,
                $"{PrimaryName} 方法最多接受 {MaxParameterCount} 个参数，但提供了 {count} 个");
        }
    }

    /// <summary>
    /// 验证参数数量（字节码模式）
    /// </summary>
    protected void ValidateParameterCountForVM(int count)
    {
        if (count < MinParameterCount)
        {
            throw new ArgumentException($"{PrimaryName} 方法需要至少 {MinParameterCount} 个参数，但只提供了 {count} 个");
        }

        if (MaxParameterCount != -1 && count > MaxParameterCount)
        {
            throw new ArgumentException($"{PrimaryName} 方法最多接受 {MaxParameterCount} 个参数，但提供了 {count} 个");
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
    /// 获取主方法名称（第一个名称）
    /// </summary>
    protected string PrimaryName => Names[0];
}
