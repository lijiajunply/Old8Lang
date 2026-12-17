using System.Collections;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>
/// IL 动态 for-in 的枚举器适配：语言层集合实现 <see cref="ILangList"/> 而非
/// <see cref="IEnumerable"/>，静态类型为 <c>object</c> 时直接调用
/// <see cref="IEnumerable.GetEnumerator"/> 会在运行期找不到实现。
/// </summary>
public static class ForInIterableAdapter
{
    public static IEnumerator GetEnumerator(object? iterable)
    {
        if (iterable is IEnumerable enumerable)
            return enumerable.GetEnumerator();

        if (iterable is ILangList languageList)
            return languageList.GetItems().GetEnumerator();

        // 保持非可迭代值原有的运行期失败路径。
        return ((IEnumerable)iterable!).GetEnumerator();
    }
}
