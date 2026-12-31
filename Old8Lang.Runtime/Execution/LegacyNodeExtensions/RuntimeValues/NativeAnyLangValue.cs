using Old8Lang.AST.Visitor;
using System.Reflection;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Runtime;
using System.Collections.Concurrent;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// 原生映射 适用于有构造函数的类
/// 也可以直接包装已有的 .NET 对象实例
/// </summary>
public partial class NativeAnyLangValue : ImportInfo
{
    internal Type? ClassType { get; set; }
    public readonly string ClassName;

    // 注册名称（用于别名功能，如果为null则使用ClassName）
    public readonly string RegisterName;

    internal readonly string? _dllName;
    internal readonly string? _path;

    internal ConstructorInfo? Constructor { get; set; }
    internal object? InstanceObj { get; set; }

    // 成员信息缓存 - 按类型缓存，所有同类型实例共享
    internal static readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, MemberInfo?>> MemberCache = new();

    /// <summary>
    /// 获取缓存的成员信息（属性、字段或方法）
    /// </summary>
    internal MemberInfo? GetCachedMember(string memberName)
    {
        if (ClassType is null) return null;

        // 获取或创建该类型的缓存字典
        var typeCache = MemberCache.GetOrAdd(ClassType, _ => new ConcurrentDictionary<string, MemberInfo?>());

        // 从缓存中获取或查询成员
        return typeCache.GetOrAdd(memberName, name =>
        {
            // 依次尝试：属性 -> 字段 -> 方法
            MemberInfo? member = ClassType.GetProperty(name);
            if (member is not null) return member;

            member = ClassType.GetField(name);
            if (member is not null) return member;

            member = ClassType.GetMethod(name);
            return member; // 如果都找不到，返回 null
        });
    }

    /// <summary>
    /// 从 DLL 导入类型的构造函数
    /// </summary>
    public NativeAnyLangValue(string dllName, string className, string path, string? registerName = null)
    {
        _dllName = dllName;
        ClassName = className;
        _path = path;
        RegisterName = registerName ?? className;
    }

    /// <summary>
    /// 直接包装已有对象实例的构造函数
    /// </summary>
    public NativeAnyLangValue(object nativeObject, SourcePosition position = default) : base(position)
    {
        InstanceObj = nativeObject ?? throw new ArgumentNullException(nameof(nativeObject));
        ClassType = nativeObject.GetType();
        ClassName = nativeObject is Old8Lang.Runtime.IlSupport.IlClassInstance classInstance
            ? classInstance.ClassName
            : ClassType.Name;
        RegisterName = ClassName;
        _dllName = null;
        _path = null;
    }


    /// <summary>
    /// 创建一个共享类型信息、但拥有独立实例槽位的新持有者（模块导出的类每次实例化都需要独立对象）。
    /// </summary>
    internal NativeAnyLangValue CreateInstanceHolder() =>
        new(_dllName ?? string.Empty, ClassName, _path ?? string.Empty, RegisterName)
        {
            ClassType = ClassType,
            Constructor = Constructor
        };

    /// <summary>
    /// 按实参实例化。参数绑定支持可选参数默认值与 <c>params</c> 数组；
    /// 找不到匹配构造时抛语言级 <see cref="ArgumentError"/>，而不是宿主反射异常。
    /// </summary>
    public void New(object?[] pa, SourcePosition position = default)
    {
        var constructor = SelectConstructor(pa, out var converted);
        if (constructor is null)
        {
            throw new ArgumentError(position,
                $"类型 '{ClassName}' 没有匹配 {pa.Length} 个参数的构造函数");
        }

        try
        {
            InstanceObj = constructor.Invoke(converted!);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw CreateNativeInvocationError(ex.InnerException, $"构造 '{ClassName}'", position);
        }
    }

    /// <summary>
    /// 选择构造函数：先匹配无需转换的非 <c>params</c> 构造，再匹配 <c>params</c> 构造，
    /// 最后允许数值/字符串转换。返回 null 表示没有可用构造。
    /// </summary>
    private ConstructorInfo? SelectConstructor(object?[] args, out object?[]? converted)
    {
        converted = null;
        if (Constructor is { } fixedCtor &&
            TryBindNativeArguments(fixedCtor.GetParameters(), args, false, out var fixedBound, out _))
        {
            converted = fixedBound;
            return fixedCtor;
        }

        if (ClassType is null)
            return null;

        // pass: (是否允许转换, 是否只匹配 params 构造)
        (bool AllowConversion, bool ParamsOnly)[] passes =
        [
            (false, false), (false, true), (true, false), (true, true)
        ];

        var constructors = ClassType.GetConstructors();
        foreach (var (allowConversion, paramsOnly) in passes)
        {
            foreach (var candidate in constructors)
            {
                var parameters = candidate.GetParameters();
                if (HasParamArray(parameters, out _) != paramsOnly)
                    continue;
                if (!TryBindNativeArguments(parameters, args, allowConversion, out var bound, out _))
                    continue;

                converted = bound;
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 按形参列表绑定实参，支持可选参数默认值与 <c>params</c> 数组。
    /// </summary>
    /// <param name="parameters">方法/构造函数形参</param>
    /// <param name="values">实参值</param>
    /// <param name="allowConversion">是否允许数值/字符串隐式转换</param>
    /// <param name="bound">绑定后的完整实参数组</param>
    /// <param name="failure">失败原因（调用方用于拼装语言错误）</param>
    internal static bool TryBindNativeArguments(
        ParameterInfo[] parameters,
        IReadOnlyList<object?> values,
        bool allowConversion,
        out object?[] bound,
        out string? failure)
    {
        bound = [];
        failure = null;

        var hasParams = HasParamArray(parameters, out var elementType);
        var fixedCount = hasParams ? parameters.Length - 1 : parameters.Length;

        if (!hasParams && values.Count > fixedCount)
        {
            failure = $"期望最多 {fixedCount} 个参数，实际提供了 {values.Count} 个";
            return false;
        }

        if (values.Count < fixedCount)
        {
            for (var index = values.Count; index < fixedCount; index++)
            {
                var parameter = parameters[index];
                if (!parameter.IsOptional && !parameter.HasDefaultValue)
                {
                    failure = $"期望 {fixedCount} 个参数，实际提供了 {values.Count} 个";
                    return false;
                }
            }
        }

        var result = new object?[parameters.Length];
        for (var index = 0; index < fixedCount; index++)
        {
            var parameter = parameters[index];
            if (index < values.Count)
            {
                if (allowConversion && values[index] is { } value && !parameter.ParameterType.IsInstanceOfType(value) &&
                    HostArgumentConverter.Handles(parameter.ParameterType))
                {
                    if (!HostArgumentConverter.TryConvert(value, parameter.ParameterType, NativeCallContext.Current,
                            out result[index], out var reason))
                    {
                        failure = $"参数 '{parameter.Name}' {reason}";
                        return false;
                    }

                    continue;
                }

                if (!TryConvertNativeValue(values[index], parameter.ParameterType, allowConversion, out var converted))
                {
                    failure = $"参数 '{parameter.Name}' 无法转换为 {parameter.ParameterType.Name}";
                    return false;
                }

                result[index] = converted;
            }
            else
            {
                result[index] = parameter.DefaultValue;
            }
        }

        if (hasParams)
        {
            var count = values.Count - fixedCount;
            var array = Array.CreateInstance(elementType, count);
            for (var index = 0; index < count; index++)
            {
                if (!TryConvertNativeValue(values[fixedCount + index], elementType, allowConversion,
                        out var converted))
                {
                    failure = $"参数 '{parameters[^1].Name}[{index}]' 无法转换为 {elementType.Name}";
                    return false;
                }

                array.SetValue(converted, index);
            }

            result[^1] = array;
        }

        bound = result;
        return true;
    }

    private static bool HasParamArray(ParameterInfo[] parameters, out Type elementType)
    {
        elementType = typeof(object);
        if (parameters.Length == 0)
            return false;

        var last = parameters[^1];
        if (last.GetCustomAttributes(typeof(ParamArrayAttribute), false).Length == 0)
            return false;

        elementType = last.ParameterType.IsArray ? last.ParameterType.GetElementType()! : last.ParameterType;
        return true;
    }

    private static bool TryConvertNativeValue(object? value, Type target, bool allowConversion, out object? converted)
    {
        converted = value;
        var effectiveType = Nullable.GetUnderlyingType(target) ?? target;

        if (value is null)
            return !target.IsValueType || Nullable.GetUnderlyingType(target) is not null;

        if (effectiveType.IsInstanceOfType(value))
            return true;

        if (!allowConversion)
            return false;

        try
        {
            if (effectiveType.IsEnum && value is string name)
            {
                converted = Enum.Parse(effectiveType, name);
                return true;
            }

            if (effectiveType == typeof(string))
            {
                converted = value.ToString();
                return true;
            }

            if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(effectiveType))
            {
                converted = Convert.ChangeType(value, effectiveType,
                    System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 转换失败由调用方统一报参数错误
        }

        return false;
    }

    /// <summary>
    /// 把原生方法/构造内部抛出的异常转换为语言级错误，避免宿主异常逃逸。
    /// </summary>
    internal static Exception CreateNativeInvocationError(Exception inner, string context,
        SourcePosition position = default) => inner switch
    {
        DivideByZeroException => new ZeroDivisionError(position),
        ArgumentException argument => new ArgumentError(position, $"{context}: {argument.Message}"),
        _ => new InvalidOperationError(position, $"{context}: {inner.Message}", inner)
    };

    /// <summary>
    /// 获取包装的 .NET 对象
    /// </summary>
    public object? GetNativeObject() => InstanceObj;

    /// <summary>
    /// 获取对象的类型信息
    /// </summary>
    public Type? GetNativeType() => ClassType;

    /// <summary>
    /// 类型转换为字符串
    /// </summary>
    public override string TypeToString()
    {
        return InstanceObj is not null
            ? $"NativeObject<{ClassName}>"
            : $"NativeType<{ClassName}>";
    }

    /// <summary>
    /// 显示字符串
    /// </summary>
    public override string ToDisplayString()
    {
        if (InstanceObj is LangObject langObject &&
            (RecordRuntime.TryGetIlRecord(langObject.GetType(), out _) ||
             Execution.UnionRuntime.TryGetIlUnion(langObject.GetType(), out _)))
            return RecordRuntime.LangObjectToString(langObject);
        if (InstanceObj is Old8Lang.Runtime.IlSupport.IlClassInstance classInstance)
            return classInstance.ToString() ?? classInstance.ClassName;
        return InstanceObj is not null
            ? InstanceObj.ToString() ?? ClassName
            : $"NativeType({ClassName})";
    }

    /// <summary>
    /// 字符串表示
    /// </summary>
    public override string ToString()
    {
        return InstanceObj?.ToString() ?? ClassName;
    }

    /// <summary>
    /// 获取值的实际.NET对象
    /// </summary>
    public override object GetValue()
    {
        return InstanceObj ?? new object();
    }

    /// <summary>
    /// 相等比较
    /// </summary>
    public override bool Equal(LangValueType? otherValueType)
    {
        if (otherValueType is NativeAnyLangValue other)
        {
            // 如果都有实例对象，比较实例
            if (InstanceObj is not null && other.InstanceObj is not null)
            {
                return InstanceObj.Equals(other.InstanceObj);
            }
            // 如果都是类型引用，比较类型
            if (InstanceObj is null && other.InstanceObj is null)
            {
                return ClassName == other.ClassName;
            }
        }
        return false;
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        return ((IRuntimeVisitor<TResult>)visitor).VisitNativeAnyLangValue(this);
    }

    internal List<LangExpression> ReorderArgumentsWithNamedParameters(
        MethodInfo method,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition) =>
        NativeCallArgumentBinder.ReorderArgumentsWithNamedParameters(method, positionalArgs, namedArgs, callPosition);

    internal void ValidateNamedArguments(List<NamedArgument> namedArgs) =>
        NativeCallArgumentBinder.ValidateNamedArguments(namedArgs);

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            // 使用缓存获取成员
            var member = GetCachedMember(id.IdName);

            // 尝试访问属性
            if (member is PropertyInfo prop)
            {
                try
                {
                    // 如果有实例对象，访问实例成员；否则访问静态成员
                    var value = prop.GetValue(InstanceObj);
                    return ObjToValue(value);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationError(this, $"访问属性 '{id.IdName}' 失败: {ex.Message}");
                }
            }

            // 尝试访问字段
            if (member is FieldInfo field)
            {
                try
                {
                    // 如果有实例对象，访问实例成员；否则访问静态成员
                    var value = field.GetValue(InstanceObj);
                    return ObjToValue(value);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationError(this, $"访问字段 '{id.IdName}' 失败: {ex.Message}");
                }
            }

            throw new AttributeError(this, id.IdName, ClassName);
        }

        if (dotExpression is Instance instance)
        {
            var memberName = instance.Id.IdName;

            // 原生类引用（没有实例）上的同名调用按构造处理：VectorN(3.0, 4.0)、Vector2(1, 2)
            if (InstanceObj is null && ClassType is not null && memberName == ClassType.Name)
            {
                New(EvaluateInstanceValues(instance, manager), instance.Position);
                return this;
            }

            // 使用缓存获取方法
            var member = GetCachedMember(memberName);
            if (member is not MethodInfo method)
                throw new AttributeError(this, memberName, ClassName);

            // 处理命名参数：将命名参数重新排序为位置参数
            var orderedArgs = instance.NamedArgs is { Count: > 0 }
                ? ReorderArgumentsWithNamedParameters(method, instance.Ids, instance.NamedArgs, instance.Position)
                : instance.Ids;

            // 计算参数值
            var arguments = orderedArgs.Select(arg => arg.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();

            // 将 Old8Lang 值转换为 .NET 对象，并按形参列表做元数校验 / params 展开
            var nativeArguments = arguments.Select(ValueToObj).ToArray();
            using var nativeCallScope = VariateManager.PushNativeCallManager(manager);
            if (!TryBindNativeArguments(method.GetParameters(), nativeArguments, true, out var bound, out var failure))
            {
                throw new ArgumentError(instance.Position, $"方法 '{memberName}' {failure}");
            }

            var errorPosition = instance.Position.Line > 0 ? instance.Position : Position;
            try
            {
                // params 数组已由绑定器展开，其余情况复用委托缓存
                var parameters = method.GetParameters();
                var hasParamArray = Array.Exists(parameters, parameter =>
                    parameter.GetCustomAttributes(typeof(ParamArrayAttribute), false).Length > 0);
                var result = hasParamArray
                    ? method.Invoke(InstanceObj, bound)
                    : MethodInvokerCache.Invoke(method, InstanceObj, bound);

                // 将结果转换为 Old8Lang 值
                return HostTaskBridge.ConvertResult(result, errorPosition);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw CreateNativeInvocationError(ex.InnerException, $"调用方法 '{memberName}'", errorPosition);
            }
            catch (ArgumentException ex)
            {
                // 委托缓存直接调用原生方法时，参数类异常不会被包装成 TargetInvocationException。
                // 与 TargetInvocationException 分支保持一致，统一报语言级参数错误，
                // 否则同一类非法实参在解释/IL 下是 INVALID_OPERATION_ERROR，与构造路径的 ARGUMENT_ERROR 不一致。
                throw new ArgumentError(errorPosition, $"调用方法 '{memberName}' 失败: {ex.Message}");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationError(errorPosition, $"调用方法 '{memberName}' 失败: {ex.Message}", ex);
            }
        }

        throw new InvalidOperationError(this, "不支持的点操作表达式类型");
    }

    /// <summary>求值一次方法调用的实参（位置参数在前，命名参数按声明顺序追加）。</summary>
    private static object?[] EvaluateInstanceValues(Instance instance, VariateManager manager)
    {
        var expressions = new List<LangExpression>(instance.Ids);
        if (instance.NamedArgs is { Count: > 0 })
            expressions.AddRange(instance.NamedArgs.Select(item => item.Value));

        return [.. expressions.Select(expression => ValueToObj(expression.Accept(RuntimeVisitors.CreateInterpreter(manager))))];
    }
}
