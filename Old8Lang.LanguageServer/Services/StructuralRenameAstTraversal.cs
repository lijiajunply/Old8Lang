using System.Collections;
using System.Reflection;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>结构重命名 AST 遍历辅助：识别语法容器节点并展开字段/属性/集合子节点。</summary>
internal static class StructuralRenameAstTraversal
{
    internal static bool IsAstContainer(object value)
    {
        var type = value.GetType();
        if (type.IsValueType || type == typeof(string) || type.IsEnum)
        {
            return false;
        }

        var ns = type.Namespace ?? string.Empty;
        return ns.StartsWith("Old8Lang.AST", StringComparison.Ordinal) ||
               ns.StartsWith("Old8Lang.Syntax", StringComparison.Ordinal);
    }

    internal static IEnumerable<object?> EnumerateChildren(object node)
    {
        var type = node.GetType();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        foreach (var field in type.GetFields(flags))
        {
            if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string))
            {
                continue;
            }

            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            foreach (var child in ExpandValue(value))
            {
                yield return child;
            }
        }

        foreach (var property in type.GetProperties(flags))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var propertyType = property.PropertyType;
            if (propertyType.IsPrimitive || propertyType.IsEnum || propertyType == typeof(string) ||
                propertyType == typeof(SourcePosition) || propertyType == typeof(SourceLocation))
            {
                continue;
            }

            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            foreach (var child in ExpandValue(value))
            {
                yield return child;
            }
        }
    }

    internal static IEnumerable<object?> ExpandValue(object? value)
    {
        if (value == null)
        {
            yield break;
        }

        if (value is string or SourcePosition or SourceLocation)
        {
            yield break;
        }

        if (value is IEnumerable enumerable)
        {
            foreach (var item in enumerable)
            {
                if (item != null && IsAstContainer(item))
                {
                    yield return item;
                }
            }

            yield break;
        }

        if (IsAstContainer(value))
        {
            yield return value;
        }
    }
}
