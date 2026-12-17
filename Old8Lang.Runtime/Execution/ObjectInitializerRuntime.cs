using System.Reflection;
using System.Runtime.ExceptionServices;
using Old8Lang.AST;
using Old8Lang.Error;

namespace Old8Lang.Execution;

public static class ObjectInitializerRuntime
{
    public static void SetMemberGuarded(object? instance, string memberName, object? value)
    {
        if (instance is null)
        {
            SetMember(instance, memberName, value);
            return;
        }

        PropertyInitGuard.Begin(instance);
        try
        {
            SetMember(instance, memberName, value);
        }
        finally
        {
            PropertyInitGuard.End(instance);
        }
    }

    public static void SetMember(object? instance, string memberName, object? value)
    {
        if (instance is null)
            throw new NullReferenceError(new SourcePosition(), memberName);
        var type = instance.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var setter = type.GetMethod(PropertyRuntime.SetterName(memberName), flags)
                     ?? type.GetMethod(PropertyRuntime.InitSetterName(memberName), flags);
        if (setter is not null)
        {
            if (!setter.IsPublic)
                throw new AccessViolationError(new SourcePosition(), memberName, type.Name,
                    setter.IsFamily || setter.IsFamilyOrAssembly ? "protected" : "private");
            try
            {
                var converted = ConvertValue(value, setter.GetParameters()[0].ParameterType);
                setter.Invoke(instance, [converted]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }
            MarkMemberAssigned(instance, memberName);
            return;
        }

        var field = type.GetField(memberName, flags);
        if (field is not null)
        {
            if (field.IsPrivate || field.IsFamily)
                throw new AccessViolationError(new SourcePosition(), memberName, type.Name,
                    field.IsPrivate ? "private" : "protected");
            field.SetValue(instance, ConvertValue(value, field.FieldType));
            MarkMemberAssigned(instance, memberName);
            return;
        }

        var property = type.GetProperty(memberName, flags);
        if (property?.SetMethod is { } propertySetter)
        {
            if (!propertySetter.IsPublic)
                throw new AccessViolationError(new SourcePosition(), memberName, type.Name,
                    propertySetter.IsFamily || propertySetter.IsFamilyOrAssembly ? "protected" : "private");
            try
            {
                property.SetValue(instance, ConvertValue(value, property.PropertyType));
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }
            MarkMemberAssigned(instance, memberName);
            return;
        }

        throw new AttributeError(new SourcePosition(), memberName, type.Name);
    }

    public static void MarkMemberAssigned(object? instance, string memberName)
    {
        if (instance is null) return;
        var markerName = PropertyRuntime.RequiredMarkerName(memberName);
        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            var marker = type.GetField(markerName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (marker is not null && marker.FieldType == typeof(bool))
            {
                marker.SetValue(instance, false);
                return;
            }
        }
    }

    private static object? ConvertValue(object? value, Type targetType)
    {
        if (value is null) return null;
        if (targetType == typeof(object) || targetType.IsInstanceOfType(value)) return value;
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsEnum) return Enum.ToObject(underlying, value);
        return Convert.ChangeType(value, underlying);
    }

    public static object ValidateRequired(object? instance)
    {
        if (instance is null) return null!;
        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal)) continue;
                if (field.FieldType == typeof(bool) && field.GetValue(instance) is true)
                    throw new InvalidOperationError(new SourcePosition(),
                        $"缺少必填属性 '{field.Name[PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
            }
        }
        return instance;
    }
}
