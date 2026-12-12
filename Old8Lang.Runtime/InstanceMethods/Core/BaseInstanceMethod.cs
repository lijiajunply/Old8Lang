using Old8Lang.Bytecode.VM;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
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

    /// <summary>
    /// 检查此方法是否可以接受给定的参数列表
    /// 默认实现：检查参数数量是否在范围内，以及类型是否匹配
    /// </summary>
    public virtual bool CanAccept(List<LangExpression> parameters, LocalManager? local)
    {
        var count = parameters.Count;

        // 检查参数数量
        if (count < MinParameterCount)
            return false;

        if (MaxParameterCount != -1 && count > MaxParameterCount)
            return false;

        // 如果没有指定参数类型，接受任意类型（向后兼容）
        if (ParameterTypes == null)
            return true;

        // 检查每个参数的类型
        for (int i = 0; i < count && i < ParameterTypes.Length; i++)
        {
            var expectedType = ParameterTypes[i];
            if (expectedType == null)
                continue; // null 表示接受任意类型

            // 尝试获取参数的类型
            var paramType = TryGetParameterType(parameters[i], local);
            if (paramType == null)
                continue; // 无法确定类型时，假设匹配

            // 检查类型是否兼容
            if (!IsTypeCompatible(paramType, expectedType))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 计算此方法与给定参数列表的匹配分数
    /// 分数越高表示匹配越精确
    /// </summary>
    public virtual int CalculateMatchScore(List<LangExpression> parameters, LocalManager? local)
    {
        if (!CanAccept(parameters, local))
            return -1;

        var count = parameters.Count;

        // 如果没有指定参数类型，返回基础分数（向后兼容）
        if (ParameterTypes == null)
            return 0;

        int score = 0;
        for (int i = 0; i < count && i < ParameterTypes.Length; i++)
        {
            var expectedType = ParameterTypes[i];
            if (expectedType == null)
            {
                // 任意类型：+0 分
                continue;
            }

            var paramType = TryGetParameterType(parameters[i], local);
            if (paramType == null)
            {
                // 无法确定类型：+10 分（中等优先级）
                score += 10;
                continue;
            }

            if (paramType == expectedType)
            {
                // 精确匹配：+100 分
                score += 100;
            }
            else if (expectedType.IsAssignableFrom(paramType))
            {
                // 隐式转换匹配：+50 分
                score += 50;
            }
            else if (IsNumericConversion(paramType, expectedType))
            {
                // 数值类型转换：+30 分
                score += 30;
            }
        }

        return score;
    }

    /// <summary>
    /// 尝试获取表达式的类型
    /// </summary>
    protected virtual Type? TryGetParameterType(LangExpression expression, LocalManager? local)
    {
        // IL 桥接把已经求值的语言值作为表达式传入；此时按值本身判断类型，
        // 否则运行期（没有 LocalManager）无法在重载组里选中带谓词/比较器的版本。
        if (expression is BridgedArgumentExpression bridged)
        {
            return bridged.Value is FuncLangValue ? typeof(FuncLangValue) : bridged.Value.GetType();
        }

        // 匿名函数（lambda）作为参数时按「函数值」处理，而不是用它的返回类型参与重载解析。
        // IL 模式下这类参数会被编译成 .NET 委托，解释器/虚拟机模式下就是 FuncLangValue。
        if (expression is FuncLangValue { IsLambdaExpression: true } or LambdaExpression)
            return typeof(FuncLangValue);

        if (local == null)
            return null;

        // IL 模式下的具名函数引用同样以委托形式传递
        if (expression is LangId namedFunction &&
            (local.DelegateVar.ContainsKey(namedFunction.IdName) ||
             local.DelegateVar.Keys.Any(key =>
                 key.StartsWith($"{namedFunction.IdName}$", StringComparison.Ordinal))))
        {
            return typeof(FuncLangValue);
        }

        try
        {
            return expression.Accept(new TypeInferenceVisitor(local));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 检查两个类型是否兼容
    /// </summary>
    protected virtual bool IsTypeCompatible(Type sourceType, Type targetType)
    {
        if (targetType.IsAssignableFrom(sourceType))
            return true;

        // 数值类型之间的隐式转换
        if (IsNumericConversion(sourceType, targetType))
            return true;

        return false;
    }

    /// <summary>
    /// 检查是否是数值类型之间的转换
    /// </summary>
    protected virtual bool IsNumericConversion(Type sourceType, Type targetType)
    {
        var numericTypes = new HashSet<Type>
        {
            typeof(byte), typeof(sbyte),
            typeof(short), typeof(ushort),
            typeof(int), typeof(uint),
            typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal)
        };

        return numericTypes.Contains(sourceType) && numericTypes.Contains(targetType);
    }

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
    /// IL 模式生成 IL 代码
    /// </summary>
    public void GenerateIl(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        ValidateParameterCount(parameters.Count, position);
        GenerateIlInternal(instance, parameters, ilGenerator, local, position);
    }

    /// <summary>
    /// IL 模式获取返回类型
    /// </summary>
    /// <remarks>
    /// 无返回值的实例方法（如 <c>List.Insert</c>）在语言层用 <see cref="VoidLangValue"/> 承载：
    /// 声明为 <see cref="VoidLangValue"/> 而不是 <c>void</c>，调用点在栈上留下一个统一空值，
    /// 结果可以安全地存进变量或被当作表达式使用，与解释器/VM 一致。
    /// </remarks>
    public Type GetReturnType(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        var declared = GetReturnTypeInternal(instanceType, parameters, local);
        if (declared == typeof(void))
        {
            return typeof(VoidLangValue);
        }

        return declared;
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
        catch (Old8Exception)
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
        catch (Exception ex)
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
            returnsVoid = GetReturnTypeInternal(instanceType, [], null!) == typeof(void);
        }
        catch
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
    /// IL 模式生成 IL 代码的内部实现
    /// </summary>
    protected abstract void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position);

    /// <summary>
    /// IL 模式获取返回类型的内部实现
    /// </summary>
    protected abstract Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local);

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
        return parameters.Select(p => p.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();
    }

    /// <summary>
    /// 获取主方法名称（第一个名称）
    /// </summary>
    protected string PrimaryName => Names[0];
}
