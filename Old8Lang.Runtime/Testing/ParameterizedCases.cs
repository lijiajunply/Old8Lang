using System.Collections;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Runtime;

namespace Old8Lang.Testing;

/// <summary>
/// <c>TestRunner.Each</c> 的共用规则：展开数据、生成显示名、逐组注册
/// </summary>
/// <remarks>
/// 解释器与 IL 传入语言值，虚拟机传入自己的原生值，因此这里按 <c>object</c> 处理两种表示。
/// </remarks>
internal static class ParameterizedCases
{
    private const int MaxDataLength = 60;

    /// <summary>
    /// 把每组数据注册为独立用例
    /// </summary>
    /// <param name="testName">声明时的用例名。</param>
    /// <param name="cases">数据集合：列表、数组或元组。</param>
    /// <param name="display">按当前后端的显示口径格式化一组数据。</param>
    /// <param name="invoke">以展开后的参数执行测试函数，并等待其完成。</param>
    /// <param name="position">调用位置，用于参数错误。</param>
    public static void Register(
        string testName,
        object? cases,
        Func<object?, string> display,
        Action<object?[]> invoke,
        SourcePosition position)
    {
        if (TestRunner._currentSuite is null)
        {
            throw new InvalidOperationError(position, "必须在 Describe 块内部调用 Each");
        }

        if (Expand(cases) is not { } rows)
        {
            throw new ArgumentError(position, "Each 的 cases 必须是列表、数组或元组");
        }

        if (rows.Length == 0)
        {
            throw new ArgumentError(position, $"Each '{testName}' 的 cases 为空，没有可以运行的数据");
        }

        TestRunner.Each(testName,
        [
            .. rows.Select(row => (Shorten(display(row)), (Action)(() => invoke(Expand(row) ?? [row]))))
        ]);
    }

    /// <summary>
    /// 列表、数组和元组展开为元素；其他值返回 <c>null</c>
    /// </summary>
    private static object?[]? Expand(object? value) => value switch
    {
        ListLangValue list => [.. list.Values],
        ArrayLangValue array => [.. array.RunResult],
        TupleLangValue tuple => [.. tuple.ItemValues],
        NamedTupleValue named => [.. named.Elements],
        _ when VmTupleShape.TryGetElements(value, out var elements) => elements,
        IList list => [.. list.Cast<object?>()],
        _ => null
    };

    private static string Shorten(string text)
    {
        var singleLine = text.ReplaceLineEndings(" ");
        return singleLine.Length <= MaxDataLength ? singleLine : string.Concat(singleLine.AsSpan(0, MaxDataLength - 1), "…");
    }
}
