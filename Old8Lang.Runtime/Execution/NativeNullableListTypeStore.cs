using System.Runtime.CompilerServices;

namespace Old8Lang.Execution;

/// <summary>原生列表显式可空标量元素注解；以列表实例身份保存，不改变容器与索引写入路径。</summary>
public static class NativeNullableListTypeStore
{
    private static readonly ConditionalWeakTable<List<object?>, string> Types = new();

    /// <summary>只在声明校验成功后调用；显式其他泛型列表声明清除旧的可空标记。</summary>
    public static void RegisterValidated(object? value, string? annotation)
    {
        if (value is not List<object?> list || string.IsNullOrWhiteSpace(annotation))
            return;

        if (!NativeListElementAnnotationStore.TryGetElementAnnotation(annotation, out var element))
        {
            Types.Remove(list);
            return;
        }

        var canonical = element.Trim().ToLowerInvariant();
        if (canonical is "int?" or "double?" or "bool?" or "char?" or "string?" &&
            !TypeSystem.TypeAliasRuntime.MayRequireValidation(element))
            Types.AddOrUpdate(list, canonical);
        else
            Types.Remove(list);
    }

    public static string? GetElementType(object value) =>
        value is List<object?> list && Types.TryGetValue(list, out var element) ? element : null;
}
