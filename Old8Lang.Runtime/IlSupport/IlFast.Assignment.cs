using System.Runtime.CompilerServices;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>动态值写入标量槽位：类型相符时只拆箱，否则走与动态形态相同的校验和转换。</summary>
public static partial class IlFast
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AssignInt(object? value, string annotation, string name, string file, int line, int column) =>
        value is int typed
            ? typed
            : IlDynamicIntrinsics.ToInt(Validate(value, annotation, name, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AssignDouble(object? value, string annotation, string name, string file, int line,
        int column) =>
        value is double typed
            ? typed
            : IlDynamicIntrinsics.ToDouble(Validate(value, annotation, name, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AssignBool(object? value, string annotation, string name, string file, int line, int column) =>
        value is bool typed
            ? typed
            : IlDynamicIntrinsics.ToBool(Validate(value, annotation, name, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char AssignChar(object? value, string annotation, string name, string file, int line, int column) =>
        value is char typed
            ? typed
            : IlDynamicIntrinsics.ToChar(Validate(value, annotation, name, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? AssignString(object? value, string annotation, string name, string file, int line,
        int column) =>
        value as string ?? (string?)Validate(value, annotation, name, file, line, column);

    /// <summary>
    /// <c>int 目标 &lt;- int + 动态值</c>：右侧确为 int 时直接相加，避免装箱中间结果。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AddAssignInt(int left, object? right, string annotation, string name,
        string file, int line, int column)
    {
        if (right is not int typed) return AddAssignIntSlow(left, right, annotation, name, file, line, column);
        return AddChecked(left, typed, file, line, column);
    }

    /// <summary>顶层 string 槽位沿用既有转换：<c>null</c> 存为显示文本。</summary>
    public static string TopLevelString(string? value) => value ?? IlDynamicIntrinsics.ToStringValue(null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddAssignIntSlow(int left, object? right, string annotation, string name, string file,
        int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return AssignInt(IlDynamicIntrinsics.Add(left, right), annotation, name, file, line, column);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? Validate(object? value, string annotation, string name, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlDynamicIntrinsics.ValidateType(value, annotation, name, new SourcePosition(line, column, file));
    }
}
