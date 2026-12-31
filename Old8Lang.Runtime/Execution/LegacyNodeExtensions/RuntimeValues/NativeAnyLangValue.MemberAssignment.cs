using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.Intermediates;

public partial class NativeAnyLangValue
{
    /// <summary>
    /// 写入宿主对象的属性或字段。只读属性/字段或未知成员抛 <see cref="AttributeError"/>（CMD-100）。
    /// </summary>
    public bool TrySetMember(string memberName, LangValueType value, SourcePosition position)
    {
        if (InstanceObj is null)
            return false;

        var member = GetCachedMember(memberName);
        switch (member)
        {
            case PropertyInfo property:
            {
                var setter = property.SetMethod;
                if (setter is not { IsPublic: true } || setter.IsStatic)
                    throw new AttributeError(position, memberName, ClassName);
                var raw = ValueToObj(value);
                if (!TryConvertNativeValue(raw, property.PropertyType, true, out var typed))
                    throw new TypeError(position, property.PropertyType.Name, value.TypeToString());
                try
                {
                    property.SetValue(InstanceObj, typed);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    throw CreateNativeInvocationError(ex.InnerException, $"设置属性 '{memberName}'", position);
                }
                return true;
            }
            case FieldInfo field:
            {
                if (field.IsInitOnly || field.IsLiteral || field.IsStatic)
                    throw new AttributeError(position, memberName, ClassName);
                var raw = ValueToObj(value);
                if (!TryConvertNativeValue(raw, field.FieldType, true, out var typed))
                    throw new TypeError(position, field.FieldType.Name, value.TypeToString());
                field.SetValue(InstanceObj, typed);
                return true;
            }
            case MethodInfo:
                throw new AttributeError(position, memberName, ClassName);
            default:
                return false;
        }
    }
}
