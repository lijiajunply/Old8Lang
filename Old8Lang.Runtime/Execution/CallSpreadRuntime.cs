using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>函数调用实参展开：只接受数组和列表，拒绝 null 与其他值。</summary>
public static class CallSpreadRuntime
{
    public static bool HasSpread(IReadOnlyList<LangExpression> args) =>
        args.Any(a => a is SpreadElementExpression);

    public static IEnumerable<LangValueType> ExtractValues(LangValueType value, SourcePosition position)
    {
        switch (value)
        {
            case null:
                throw new ArgumentError(position, "调用实参展开不能展开 null");
            case ListLangValue list:
                return list.GetItems();
            case ArrayLangValue array:
                return array.GetItems();
            default:
                throw new ArgumentError(position, $"调用实参展开只支持数组或列表，实际为 {value.TypeToString()}");
        }
    }

    /// <summary>IL/VM 共享的 object 值展开，错误类型、位置与解释器一致。</summary>
    public static void AppendObjectArgument(List<object?> target, object? value, SourcePosition position)
    {
        if (value is null)
            throw new ArgumentError(position, "调用实参展开不能展开 null");
        if (value is TupleLangValue tuple)
            throw new ArgumentError(position, $"调用实参展开只支持数组或列表，实际为 {tuple.TypeToString()}");
        try
        {
            SpreadRuntime.AppendObjectList(target, value);
        }
        catch (TypeError)
        {
            var typeName = value is LangValueType langValue ? langValue.TypeToString() : value.GetType().Name;
            throw new ArgumentError(position, $"调用实参展开只支持数组或列表，实际为 {typeName}");
        }
    }

    public static List<object?> ExpandObjectPositional(IReadOnlyList<object?> rawValues, string spreadFlags,
        SourcePosition position)
    {
        var expanded = new List<object?>(rawValues.Count);
        for (var i = 0; i < rawValues.Count; i++)
        {
            if (i < spreadFlags.Length && spreadFlags[i] == '1')
                AppendObjectArgument(expanded, rawValues[i], position);
            else
                expanded.Add(rawValues[i]);
        }
        return expanded;
    }

    /// <summary>IL 调用点逐项收集实参：展开项立即做类型校验，普通项直接加入。</summary>
    public static void AddArgument(List<object?> target, object? value, bool isSpread,
        int line, int column, string? fileName)
    {
        if (isSpread)
            AppendObjectArgument(target, value, new SourcePosition(line, column, fileName));
        else
            target.Add(value);
    }
}
