using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Old8Lang.Execution;

/// <summary>
/// 记录 CLR 元组对象的语言层直接元素。
/// </summary>
/// <remarks>
/// VM 用右嵌套 <see cref="Tuple{T1,T2}"/> 表示多元素元组，宿主观察只看 <c>ITuple</c>
/// 会读到嵌套结构。构造方登记扁平元素后，调试器与宿主观察按语言层语义展开；
/// 弱键避免延长元组生命周期。
/// </remarks>
public static class TupleElementStore
{
    private static readonly ConditionalWeakTable<object, object?[]> Elements = new();

    public static void Register(object tuple, object?[] elements)
    {
        Elements.AddOrUpdate(tuple, elements);
    }

    public static bool TryGetElements(object? tuple, [NotNullWhen(true)] out object?[]? elements)
    {
        elements = null;
        return tuple is not null && Elements.TryGetValue(tuple, out elements);
    }
}
