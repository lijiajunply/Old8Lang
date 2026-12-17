using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Old8Lang.Execution;

/// <summary>
/// 记录 CLR 元组对象的语言层直接元素与命名字段。
/// </summary>
public static class TupleElementStore
{
    private static readonly ConditionalWeakTable<object, object?[]> Elements = new();
    private static readonly ConditionalWeakTable<object, string?[]> Names = new();

    public static void Register(object tuple, object?[] elements)
    {
        Elements.AddOrUpdate(tuple, elements);
    }

    public static bool TryGetElements(object? tuple, [NotNullWhen(true)] out object?[]? elements)
    {
        elements = null;
        return tuple is not null && Elements.TryGetValue(tuple, out elements);
    }

    public static void RegisterNames(object tuple, string?[] names)
    {
        Names.AddOrUpdate(tuple, names);
    }

    public static bool TryGetNames(object? tuple, [NotNullWhen(true)] out string?[]? names)
    {
        names = null;
        return tuple is not null && Names.TryGetValue(tuple, out names);
    }

    public static bool TryGetNameIndex(object? tuple, string name, out int index)
    {
        index = -1;
        if (!TryGetNames(tuple, out var names)) return false;
        for (var i = names.Length - 1; i >= 0; i--)
        {
            if (names[i] == name)
            {
                index = i;
                return true;
            }
        }
        return false;
    }
}
