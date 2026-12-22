using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Semantic;

/// <summary>
/// 编译前 AST 遍历：按公共实例属性/字段枚举子节点（LockedBindingAnalysis / DeletionAnalysis / GlobalVariableAnalysis 共用）
/// </summary>
internal static class AstTreeChildEnumerator
{
    private const BindingFlags MemberFlags = BindingFlags.Public | BindingFlags.Instance;

    // 供全局变量分析等多次遍历同一 AST 的场景复用成员元数据：
    // 同一类型的属性/字段列表只取一次，避免逐节点重复反射查找。
    private sealed class MemberSet(PropertyInfo[] properties, FieldInfo[] fields)
    {
        public PropertyInfo[] Properties { get; } = properties;
        public FieldInfo[] Fields { get; } = fields;
    }

    private static readonly ConcurrentDictionary<Type, MemberSet> MemberCache = new();

    private static MemberSet GetMemberSet(Type type)
    {
        if (MemberCache.TryGetValue(type, out var cached))
        {
            return cached;
        }

        var properties = type.GetProperties(MemberFlags);
        var filtered = new List<PropertyInfo>(properties.Length);
        foreach (var property in properties)
        {
            if (property.GetIndexParameters().Length == 0 && MayContainChild(property.PropertyType))
            {
                filtered.Add(property);
            }
        }

        var fields = type.GetFields(MemberFlags);
        var filteredFields = new List<FieldInfo>(fields.Length);
        foreach (var field in fields)
        {
            if (MayContainChild(field.FieldType))
            {
                filteredFields.Add(field);
            }
        }

        var created = new MemberSet([.. filtered], [.. filteredFields]);
        return MemberCache.GetOrAdd(type, created);
    }

    /// <summary>
    /// 该成员声明类型是否可能承载 AST 子节点。非树、非集合、非 object 的 sealed 类型
    /// （int/bool/enum/string/SourcePosition/LangToken 等）在原有遍历里读取后也会被忽略，
    /// 直接跳过可避免对这类属性生成反射调用桩造成的首次编译成本；非 sealed 类型仍保留，
    /// 以防运行时实际值是其实现 IOldLangTree/IEnumerable 的派生类型。
    /// </summary>
    /// <remarks>
    /// 该判定与 <c>expandUnlisted</c>（目前仅 GVA 展开 SelectCase）必须保持同步：
    /// 若将来新增可把非树值展开成 AST 子节点的类型，需要一并在此放行，否则会静默漏扫。
    /// Type/MemberInfo/Delegate 是特例：当前 AST 不把它们作为语言子节点承载者，按声明类型排除。
    /// </remarks>
    private static bool MayContainChild(Type type)
    {
        if (type == typeof(string)) return false;
        if (type == typeof(object)) return true;
        if (typeof(IOldLangTree).IsAssignableFrom(type)) return true;
        if (typeof(SelectCase).IsAssignableFrom(type)) return true;
        if (typeof(IEnumerable).IsAssignableFrom(type)) return true;
        if (type.IsSealed) return false;
        if (typeof(Type).IsAssignableFrom(type) ||
            typeof(MemberInfo).IsAssignableFrom(type) ||
            typeof(Delegate).IsAssignableFrom(type))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 把节点的直接子节点追加到 <paramref name="target"/>。
    /// 调用方复用同一个列表即可避免每个节点分配迭代器与结果列表。
    /// </summary>
    internal static void AppendChildren(object node, List<object> target,
        Func<object, IEnumerable<object>?>? expandUnlisted)
    {
        var members = GetMemberSet(node.GetType());

        foreach (var property in members.Properties)
        {
            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            AppendValue(value, target, expandUnlisted);
        }

        foreach (var field in members.Fields)
        {
            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            AppendValue(value, target, expandUnlisted);
        }
    }

    private static void AppendValue(object? value, List<object> target,
        Func<object, IEnumerable<object>?>? expandUnlisted)
    {
        switch (value)
        {
            case null:
            case string:
                return;
            case IOldLangTree tree:
                target.Add(tree);
                return;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is IOldLangTree keyTree)
                    {
                        target.Add(keyTree);
                    }

                    if (entry.Value is IOldLangTree valueTree)
                    {
                        target.Add(valueTree);
                    }
                }

                return;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    if (item is IOldLangTree itemTree)
                    {
                        target.Add(itemTree);
                    }
                    else if (expandUnlisted?.Invoke(item) is { } expandedItem)
                    {
                        foreach (var child in expandedItem)
                        {
                            target.Add(child);
                        }
                    }
                }

                return;
            default:
                if (expandUnlisted?.Invoke(value) is { } expandedValue)
                {
                    foreach (var child in expandedValue)
                    {
                        target.Add(child);
                    }
                }

                return;
        }
    }

    internal static IEnumerable<object> GetChildren(object node)
        => GetChildren(node, expandUnlisted: null);

    /// <param name="node">参数。</param>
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
            if (property.GetIndexParameters().Length != 0 || !MayContainChild(property.PropertyType))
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

            foreach (var child in EnumerateTrees(value, expandUnlisted))
            {
                yield return child;
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (!MayContainChild(field.FieldType))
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