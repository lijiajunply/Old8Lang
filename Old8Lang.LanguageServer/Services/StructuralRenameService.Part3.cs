using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from StructuralRenameService.</summary>
public static partial class StructuralRenameService
{

    private static bool IsAstContainer(object value)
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

    private static IEnumerable<object?> EnumerateChildren(object node)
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
            catch
            {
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
            catch
            {
                continue;
            }

            foreach (var child in ExpandValue(value))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<object?> ExpandValue(object? value)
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
