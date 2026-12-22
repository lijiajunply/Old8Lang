using System.Globalization;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.AST.Statement;
using Old8Lang.TypeSystem;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 模式下的运行期类型错误（与解释器/虚拟机的 TYPE_ERROR 口径一致）。
/// </summary>
/// <remarks>
/// 静态已知的类型不匹配不能再直接生成 `call int fn(int)` 这类无效 IL：
/// 调用点改为发射这里的 helper，运行期抛 <see cref="TypeError"/>。
/// </remarks>
public static class IlTypeErrors
{
    /// <summary>按解释器的返回值规则转换运行期值，失败时抛 TYPE_ERROR。</summary>
    public static object? ConvertReturn(object? value, Type targetType)
    {
        if (Nullable.GetUnderlyingType(targetType) is { } underlyingType)
        {
            if (value is null or NullLangValue)
                return null;
            return ConvertReturn(value, underlyingType);
        }

        if (!targetType.IsValueType && (value is null || value is NullLangValue))
        {
            return null;
        }

        if (IsNumericTargetType(targetType) &&
            (IsExtendedClrNumericType(targetType) ||
             (value is not null && IsExtendedClrNumericType(value.GetType()))))
        {
            return ConvertExtendedNumericReturn(value, targetType);
        }

        var wrapped = IlValueBridge.Wrap(value);
        var expected = TypeName(targetType);
        var converted = TypeChecker.ValidateAndConvertReturnType(expected, wrapped,
            new ReturnStatement(wrapped), "<IL>");
        var result = IlValueBridge.Unwrap(converted);

        // 类型兼容性允许整数用于 double；CLR 返回槽仍需要 double 的装箱值。
        if (targetType == typeof(double) && result is int integer)
            return (double)integer;
        if (targetType == typeof(int) && result is double number)
            return (int)number;
        return result;
    }

    /// <summary>按声明的语言返回类型注解校验并转换运行期值（用于可空值类型等擦除为 object 的返回槽）。</summary>
    public static object? ConvertAnnotatedReturn(object? value, string expectedAnnotation)
    {
        if (string.IsNullOrWhiteSpace(expectedAnnotation))
            return value;

        var trimmed = expectedAnnotation.Trim();
        if (trimmed.EndsWith('?') && (value is null || value is NullLangValue))
            return null;

        var wrapped = IlValueBridge.Wrap(value);
        var converted = TypeChecker.ValidateAndConvertReturnType(trimmed, wrapped,
            new ReturnStatement(wrapped), "<IL>");
        var result = IlValueBridge.Unwrap(converted);

        var baseName = trimmed.EndsWith('?') ? trimmed[..^1].Trim() : trimmed;
        if (baseName.Equals("double", StringComparison.OrdinalIgnoreCase) && result is int integer)
            return (double)integer;
        if (baseName.Equals("int", StringComparison.OrdinalIgnoreCase) && result is double number)
            return (int)number;
        return result;
    }

    private static bool IsNumericTargetType(Type type) =>
        type == typeof(int) || type == typeof(double) || IsExtendedClrNumericType(type);

    private static bool IsExtendedClrNumericType(Type type) =>
        type == typeof(long) || type == typeof(float) || type == typeof(short) ||
        type == typeof(byte) || type == typeof(sbyte) || type == typeof(ushort) ||
        type == typeof(uint) || type == typeof(ulong) || type == typeof(decimal);

    private static object ConvertExtendedNumericReturn(object? value, Type targetType)
    {
        var unwrapped = IlValueBridge.UnwrapDynamic(value);
        if (unwrapped is null)
        {
            throw new TypeError(new SourcePosition(), TypeName(targetType), "null", "返回值类型不匹配");
        }

        try
        {
            if (unwrapped is string text)
            {
                if (targetType == typeof(decimal) &&
                    decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var decVal))
                    return decVal;
                if (targetType == typeof(ulong) &&
                    ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ulongVal))
                    return ulongVal;
                if (targetType == typeof(long) &&
                    long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
                    return longVal;
                if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var dblVal))
                    return Convert.ChangeType(dblVal, targetType, CultureInfo.InvariantCulture);

                throw new TypeError(new SourcePosition(), TypeName(targetType), "string", "返回值类型不匹配");
            }

            if (unwrapped is int or double or float or long or short or byte or sbyte or ushort or uint or ulong or decimal)
            {
                return Convert.ChangeType(unwrapped, targetType, CultureInfo.InvariantCulture);
            }
        }
        catch (TypeError)
        {
            throw;
        }
        catch (Exception)
        {
            throw new TypeError(new SourcePosition(), TypeName(targetType), TypeName(unwrapped.GetType()), "返回值类型不匹配");
        }

        throw new TypeError(new SourcePosition(), TypeName(targetType), TypeName(unwrapped.GetType()), "返回值类型不匹配");
    }

    /// <summary>把 CLR 类型映射成语言层类型名（用于错误消息）。</summary>
    public static string TypeName(Type? type)
    {
        if (type is null) return "object";
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return $"{TypeName(underlying)}?";

        return type switch
        {
            _ when type == typeof(int) => "int",
            _ when type == typeof(double) => "double",
            _ when type == typeof(string) => "string",
            _ when type == typeof(bool) => "bool",
            _ when type == typeof(char) => "char",
            _ when type == typeof(long) => "long",
            _ when type == typeof(ulong) => "ulong",
            _ when type == typeof(uint) => "uint",
            _ when type == typeof(short) => "short",
            _ when type == typeof(ushort) => "ushort",
            _ when type == typeof(byte) => "byte",
            _ when type == typeof(sbyte) => "sbyte",
            _ when type == typeof(float) => "float",
            _ when type == typeof(decimal) => "decimal",
            _ when type == typeof(object) => "object",
            _ => type.Name
        };
    }

    /// <summary>逻辑运算符的操作数不是布尔值（与 VM 的 TYPE_ERROR 一致）。</summary>
    public static object ThrowLogicOperandMismatch(string actualType)
        => throw new TypeError(new SourcePosition(),
            $"类型不匹配: 期望 bool，但得到 {actualType}。逻辑运算符的操作数必须是布尔类型");

    /// <summary>对不支持的类型执行运算（与 VM 的 INVALID_OPERATION_ERROR 一致）。</summary>
    public static object ThrowInvalidOperation(string message)
        => throw new InvalidOperationError(new SourcePosition(), message);

    /// <summary>
    /// 父类链上找不到目标方法（与解释器/VM 的 METHOD_NOT_FOUND_ERROR 一致）。
    /// </summary>
    /// <remarks>
    /// <c>super.method(...)</c> 的目标缺失时，IL 无法构造调用签名；与其在编译期
    /// 中断（异常会绕过语言层 try/catch），不如在调用点发射本方法，运行期抛可捕获的
    /// 语言异常。
    /// </remarks>
    public static object ThrowMethodNotFound(string className, string methodName, int line, int column)
        => throw new MethodNotFoundError(new SourcePosition(line, column), methodName, className);

    /// <summary>
    /// 父类方法存在但实参元数与目标重载不匹配（与解释器的 ARGUMENT_ERROR 同文）。
    /// </summary>
    /// <remarks>
    /// 消息不带 <c>参数错误：</c> 前缀，由 <see cref="ArgumentError"/> 统一补齐，
    /// 从而与解释器 <c>FuncLangValue</c> 抛出的措辞完全一致。
    /// </remarks>
    public static object ThrowArgument(string message, int line, int column)
        => throw new ArgumentError(new SourcePosition(line, column), message);

    /// <summary>
    /// 当前类没有父类却使用 <c>super</c>（与解释器/虚拟机的 INVALID_OPERATION_ERROR 同文）。
    /// </summary>
    public static object ThrowNoParentClass(string className, int line, int column)
        => throw new InvalidOperationError(new SourcePosition(line, column), $"类 '{className}' 没有父类");

    /// <summary>函数参数类型不匹配。</summary>
    public static object ThrowParameterMismatch(string expected, string actual, string parameterName)
        => throw new TypeError(new SourcePosition(), expected, actual,
            $"参数 '{parameterName}' 类型不匹配");

    /// <summary>函数参数类型不匹配（带调用点位置，供 <c>super</c> 调用点发射）。</summary>
    public static object ThrowParameterMismatchAt(string expected, string actual, string parameterName, int line, int column)
        => throw new TypeError(new SourcePosition(line, column), expected, actual,
            $"参数 '{parameterName}' 类型不匹配");

    /// <summary>
    /// 校验并规范化用户类静态方法的实参：静态类型无法确定（object）或已知不兼容时，
    /// 在调用点按语言口径抛可被 try/catch 捕获的 TYPE_ERROR，避免把错误类型直接压入 IL 调用栈。
    /// </summary>
    public static object? ValidateStaticMethodArgument(
        object? value,
        Type expectedType,
        string expectedName,
        string parameterName,
        int line,
        int column)
    {
        if (expectedType == typeof(object) || expectedType.ContainsGenericParameters)
            return value;

        var native = value is AST.Expression.LangValueType langValue ? IlValueBridge.UnwrapDynamic(langValue) : value;
        var targetType = Nullable.GetUnderlyingType(expectedType) ?? expectedType;

        if (native is null or NullLangValue)
        {
            if (targetType.IsValueType)
                throw CreateMismatch(expectedName, parameterName, line, column, value);
            return null;
        }

        if (targetType.IsInstanceOfType(native))
            return native;

        if (targetType == typeof(double) && native is int or char)
            return Convert.ToDouble(native, CultureInfo.InvariantCulture);

        if (targetType == typeof(int) && native is char charValue)
            return (int)charValue;

        if (targetType.IsEnum && native is int enumValue)
            return Enum.ToObject(targetType, enumValue);

        if (targetType == typeof(int) && native is Enum)
            return Convert.ToInt32(native);

        throw CreateMismatch(expectedName, parameterName, line, column, value);
    }

    private static TypeError CreateMismatch(
        string expected,
        string parameterName,
        int line,
        int column,
        object? value)
    {
        var actual = TypeChecker.GetLangValueType(IlValueBridge.Wrap(value));
        return new TypeError(new SourcePosition(line, column), expected, actual,
            $"参数 '{parameterName}' 类型不匹配");
    }

    /// <summary>索引不是 int（与解释器的 TYPE_ERROR 一致）。</summary>
    public static int ThrowIndexTypeMismatch(string actual)
        => throw new TypeError(new SourcePosition(), "int", actual, "索引类型不匹配");

    /// <summary>函数返回值类型不匹配。</summary>
    public static object ThrowReturnMismatch(string expected, string actual)
        => throw new TypeError(new SourcePosition(), expected, actual,
            "返回值类型不匹配");

    /// <summary>带类型注解的变量赋值类型不匹配。</summary>
    public static object ThrowAssignmentMismatch(string expected, string actual, string variableName)
        => throw new TypeError(new SourcePosition(), expected, actual,
            $"变量 '{variableName}' 赋值类型不匹配");

    /// <summary>
    /// 写入非可空值类型绑定的运行期空值守卫（G1）：动态值为 null 时按声明注解抛 TYPE_ERROR。
    /// </summary>
    /// <remarks>
    /// 编译器对注解全局变量的动态写入在槽位写入前调用本方法；非空值继续写槽，
    /// 失败时不修改槽位（旧值保持）。
    /// </remarks>
    public static void GuardNonNullableValueTypeWrite(object? value, string variableName, string annotation)
    {
        if (value is null or NullLangValue)
        {
            ThrowAssignmentMismatch(annotation, "null", variableName);
        }
    }

    /// <summary>对 const（只读）变量重赋值；与解释器的只读诊断保持一致。</summary>
    public static object ThrowReadonlyAssignment(string actualType, string variableName)
        => throw new TypeError(new SourcePosition(), "any", actualType,
            $"不能修改 const 变量 '{variableName}'（只读变量不可重新赋值）");

    /// <summary>
    /// 可选链（<c>?.</c>）接收者非空守卫：接收者为空时抛语言级 NULL_REFERENCE_ERROR。
    /// </summary>
    /// <remarks>
    /// <c>?.</c> 只保护它直接作用的那一跳；后续普通 <c>.</c> 的接收者若为 null，
    /// IL 之前直接在 null 上 <c>ldfld</c>，泄漏宿主的 NullReferenceException（RUNTIME_ERROR）。
    /// 这里在访问成员前显式检查，统一成语言级错误。
    /// </remarks>
    public static void GuardNonNullReceiver(object? receiver, string memberName)
    {
        if (receiver is null or NullLangValue)
        {
            throw new NullReferenceError(new SourcePosition(), memberName);
        }
    }
}
