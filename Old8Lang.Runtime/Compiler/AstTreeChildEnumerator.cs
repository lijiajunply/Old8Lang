using System.Collections;
using System.Reflection;
using Old8Lang.AST;

namespace Old8Lang.Compiler;

/// <summary>
/// 编译前 AST 遍历：按公共实例属性/字段枚举子节点（LockedBindingAnalysis / DeletionAnalysis / GlobalVariableAnalysis 共用）
/// </summary>
internal static class AstTreeChildEnumerator
{
    internal static IEnumerable<object> GetChildren(object node)
        => GetChildren(node, expandUnlisted: null);

    /// <param name="expandUnlisted">
    /// 对不属于 <see cref="IOldLangTree"/> 的集合元素或其它值的补充展开（例如 select 分支）；
    /// 返回 null 表示不展开。
    /// </param>
    internal static IEnumerable<object> GetChildren(object node,
        Func<object, IEnumerable<object>?>? expandUnlisted)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var type = node.GetType();

        foreach (var property in type.GetProperties(flags))
        {
            if (property.GetIndexParameters().Length != 0)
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

            foreach (var child in EnumerateTrees(value, expandUnlisted))
            {
                yield return child;
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch
            {
                continue;
            }

            foreach (var child in EnumerateTrees(value, expandUnlisted))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<object> EnumerateTrees(object? value,
        Func<object, IEnumerable<object>?>? expandUnlisted)
    {
        switch (value)
        {
            case null:
            case string:
                yield break;
            case IOldLangTree tree:
                yield return tree;
                yield break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is IOldLangTree keyTree)
                    {
                        yield return keyTree;
                    }

                    if (entry.Value is IOldLangTree valueTree)
                    {
                        yield return valueTree;
                    }
                }

                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    if (item is IOldLangTree itemTree)
                    {
                        yield return itemTree;
                    }
                    else if (expandUnlisted?.Invoke(item) is { } expandedItem)
                    {
                        foreach (var child in expandedItem)
                        {
                            yield return child;
                        }
                    }
                }

                yield break;
            default:
                if (expandUnlisted?.Invoke(value) is { } expandedValue)
                {
                    foreach (var child in expandedValue)
                    {
                        yield return child;
                    }
                }

                yield break;
        }
    }
}