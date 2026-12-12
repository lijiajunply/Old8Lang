using Old8Lang.AST.Visitor;
using System.Reflection;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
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
        ClassName = ClassType.Name;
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
            throw CreateNativeInvocationError(ex.InnerException, $"构造 '{ClassName}'");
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
        if (!last.GetCustomAttributes(typeof(ParamArrayAttribute), false).Any())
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
        catch (Exception)
        {
            // 转换失败由调用方统一报参数错误
        }

        return false;
    }

    /// <summary>
    /// 把原生方法/构造内部抛出的异常转换为语言级错误，避免宿主异常逃逸。
    /// </summary>
    internal static Exception CreateNativeInvocationError(Exception inner, string context) => inner switch
    {
        DivideByZeroException => new ZeroDivisionError(new SourcePosition()),
        ArgumentException argument => new ArgumentError(new SourcePosition(), $"{context}: {argument.Message}"),
        _ => new InvalidOperationError(new SourcePosition(), $"{context}: {inner.Message}")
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
        return InstanceObj is not null
            ? $"NativeObject({InstanceObj})"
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

    /// <summary>
    /// 将位置参数和命名参数重新排序为完整的位置参数列表（用于原生方法调用）
    /// </summary>
    /// <param name="method">原生方法信息</param>
    /// <param name="positionalArgs">位置参数列表</param>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    /// <returns>重新排序后的参数列表</returns>
    internal List<LangExpression> ReorderArgumentsWithNamedParameters(
        MethodInfo method,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition)
    {
        var parameters = method.GetParameters();

        if (parameters.Length == 0)
        {
            if (namedArgs.Count > 0)
            {
                throw new ArgumentError(callPosition,
                    $"方法 '{method.Name}' 不接受任何参数，但提供了命名参数");
            }

            return positionalArgs;
        }

        // 1. 验证命名参数的合法性
        ValidateNamedArguments(namedArgs);

        // 2. 创建参数槽位数组
        var paramSlots = new LangExpression?[parameters.Length];
        var parameterFilled = new bool[parameters.Length];

        // 3. 填充位置参数
        for (int i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= parameters.Length)
            {
                throw new ArgumentError(callPosition,
                    $"方法 '{method.Name}' 期望最多 {parameters.Length} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
            }

            paramSlots[i] = positionalArgs[i];
            parameterFilled[i] = true;
        }

        // 4. 填充命名参数
        foreach (var namedArg in namedArgs)
        {
            // 查找参数索引
            int paramIndex = -1;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].Name == namedArg.Name)
                {
                    paramIndex = i;
                    break;
                }
            }

            if (paramIndex == -1)
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{method.Name}' 没有名为 '{namedArg.Name}' 的参数");
            }

            // 检查是否已经通过位置参数提供
            if (parameterFilled[paramIndex])
            {
                throw new ArgumentError(namedArg.Position,
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
            }

            paramSlots[paramIndex] = namedArg.Value;
            parameterFilled[paramIndex] = true;
        }

        // 5. 填充默认参数值或验证必需参数
        for (int i = 0; i < parameters.Length; i++)
        {
            if (!parameterFilled[i])
            {
                // 检查是否有默认值
                if (parameters[i].HasDefaultValue)
                {
                    // 使用默认值 - 将 .NET 默认值转换为 Old8Lang 表达式
                    var defaultValue = parameters[i].DefaultValue;
                    paramSlots[i] = ObjToValue(defaultValue);
                }
                else if (parameters[i].IsOptional)
                {
                    // 可选参数但没有默认值，使用 null
                    paramSlots[i] = new NullLangValue(callPosition);
                }
                else
                {
                    throw new ArgumentError(callPosition,
                        $"方法 '{method.Name}' 的必需参数 '{parameters[i].Name}' (第{i + 1}个参数) 未提供值");
                }
            }
        }

        // 6. 转换为列表并返回
        var result = new List<LangExpression>(paramSlots.Length);
        for (int i = 0; i < paramSlots.Length; i++)
        {
            if (paramSlots[i] is null)
            {
                throw new ArgumentError(callPosition,
                    $"内部错误：方法 '{method.Name}' 的参数槽位 {i} 未被填充");
            }

            result.Add(paramSlots[i]!);
        }

        return result;
    }

    /// <summary>
    /// 验证命名参数的合法性
    /// </summary>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    internal void ValidateNamedArguments(List<NamedArgument> namedArgs)
    {
        // 检查命名参数是否重复
        var seenNames = new HashSet<string>();
        foreach (var namedArg in namedArgs.Where(namedArg => !seenNames.Add(namedArg.Name)))
        {
            throw new ArgumentError(namedArg.Position,
                $"命名参数 '{namedArg.Name}' 重复指定");
        }
    }
}
