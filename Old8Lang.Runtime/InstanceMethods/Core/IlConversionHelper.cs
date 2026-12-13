namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 模式下 <c>as</c> 的运行期转换（沿用解释器的 <c>Converse</c> 语义）。
/// </summary>
/// <remarks>
/// 静态类型为 <c>object</c> 的值可能装着字符串/数字；之前直接
/// <c>unbox.any int</c>，`"1" as int` 抛 InvalidCastException。
/// 这里包装成语言值后调用 <see cref="LangValueType.Converse"/>，
/// 与解释器一致（字符串会解析、无法解析时抛 FORMAT_ERROR）。
/// </remarks>
public static class IlConversionHelper
{
    /// <summary>把 <paramref name="value"/> 转换为语言类型名对应的值。</summary>
    public static object? ConvertTo(object? value, string typeName)
    {
        var wrapped = IlValueBridge.Wrap(value);
        var target = new AST.Expression.Value.TypeLangValue(typeName);
        var result = wrapped.Converse(target, new Interpreter.VariateManager());
        return IlValueBridge.Unwrap(result);
    }

    /// <summary>
    /// 将值（特别是字典）转换为指定的自定义类实例。
    /// </summary>
    public static object? ConvertToClass(object? value, Type targetType)
    {
        if (value is null)
        {
            return null;
        }

        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        if (value is not System.Collections.IDictionary dictionary)
        {
            // as 是安全转换：与解释器 Converse 抛 TypeError → 调用点返回 null 的语义一致，
            // 类型无关时返回 null，不能抛 InvalidCastException 终止程序。
            return null;
        }

        var instance = targetType.GetConstructor(Type.EmptyTypes) is not null
            ? Activator.CreateInstance(targetType)!
            : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(targetType);

        const System.Reflection.BindingFlags memberFlags =
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance;

        foreach (System.Collections.DictionaryEntry entry in dictionary)
        {
            if (entry.Key is not string memberName)
            {
                continue;
            }

            var field = targetType.GetField(memberName, memberFlags);
            if (field is not null)
            {
                field.SetValue(instance, ConvertMemberValue(entry.Value, field.FieldType));
                continue;
            }

            var prop = targetType.GetProperty(memberName, memberFlags);
            if (prop?.CanWrite == true)
            {
                prop.SetValue(instance, ConvertMemberValue(entry.Value, prop.PropertyType));
            }
        }

        return instance;
    }

    private static object? ConvertMemberValue(object? value, Type memberType)
    {
        if (value is null)
        {
            return memberType.IsValueType ? Activator.CreateInstance(memberType) : null;
        }

        if (memberType.IsInstanceOfType(value))
        {
            return value;
        }

        var underlying = Nullable.GetUnderlyingType(memberType) ?? memberType;
        if (underlying.IsInstanceOfType(value))
        {
            return value;
        }

        if (value is IConvertible && underlying.IsPrimitive)
        {
            return Convert.ChangeType(value, underlying);
        }

        return value;
    }
}
