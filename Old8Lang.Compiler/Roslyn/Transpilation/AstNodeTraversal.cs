using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>转译期通用 AST 子节点遍历：覆盖普通表达式以及不是 IOldLangTree 的语法包装类型。</summary>
internal static class AstNodeTraversal
{
    internal static IEnumerable<object> EnumerateChildren(object node)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        foreach (var property in node.GetType().GetProperties(flags))
        {
            if (property.GetIndexParameters().Length != 0) continue;
            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (Exception exception) when (exception is TargetInvocationException or AmbiguousMatchException
                                                  or NotSupportedException or MethodAccessException or TypeLoadException)
            {
                continue;
            }

            foreach (var child in ExpandValue(value)) yield return child;
        }

        foreach (var field in node.GetType().GetFields(flags))
        {
            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch (Exception exception) when (exception is TargetInvocationException
                                                  or NotSupportedException or TypeLoadException)
            {
                continue;
            }

            foreach (var child in ExpandValue(value)) yield return child;
        }
    }

    private static IEnumerable<object> ExpandValue(object? value)
    {
        switch (value)
        {
            case null:
            case string:
            case SourcePosition:
                yield break;
            case LangExpression expression:
                yield return expression;
                yield break;
            case IOldLangTree tree:
                yield return tree;
                yield break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    foreach (var child in ExpandValue(entry.Key)) yield return child;
                    foreach (var child in ExpandValue(entry.Value)) yield return child;
                }
                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    foreach (var child in ExpandValue(item)) yield return child;
                }
                yield break;
            default:
                var type = value.GetType();
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
                {
                    foreach (var child in ExpandValue(type.GetProperty("Key")!.GetValue(value)))
                        yield return child;
                    foreach (var child in ExpandValue(type.GetProperty("Value")!.GetValue(value)))
                        yield return child;
                    yield break;
                }

                if (!type.IsPrimitive && !type.IsEnum && IsAstWrapperType(type))
                    yield return value;
                yield break;
        }
    }

    private static bool IsAstWrapperType(Type type)
    {
        if (type == typeof(SourcePosition) || typeof(Type).IsAssignableFrom(type) ||
            typeof(MemberInfo).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type))
            return false;
        var ns = type.Namespace ?? string.Empty;
        return ns.StartsWith("Old8Lang", StringComparison.Ordinal);
    }
}
