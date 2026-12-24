using System.Runtime.CompilerServices;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>已知类型的成员访问：空接收者错误、类槽位赋值与动态边界写入原生字段。</summary>
public static partial class IlFast
{
    public static Exception NullMember(string name, string file, int line, int column) =>
        new NullReferenceError(new SourcePosition(line, column, file), $"无法读取 null 的成员 '{name}'");

    public static Exception NullTarget(string name, string file, int line, int column) =>
        new NullReferenceError(new SourcePosition(line, column, file), $"无法写入 null 的成员 '{name}'");

    public static Exception NullReceiver(string name, string file, int line, int column) =>
        new NullReferenceError(new SourcePosition(line, column, file), $"无法调用 null 的方法 '{name}'");

    /// <summary>动态值写入类槽位：类型相符时只转换引用，否则走与动态形态相同的校验。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T? AssignClass<T>(object? value, string annotation, string name, string file, int line, int column)
        where T : IlClassInstance =>
        value as T ?? CastClass<T>(Validate(value, annotation, name, file, line, column));

    /// <summary>已按注解校验的值转为生成类。同名但不属于本次编译的类实例报 <c>TYPE_ERROR</c>。</summary>
    public static T? CastClass<T>(object? value) where T : IlClassInstance
    {
        if (value is T typed) return typed;
        var native = value is Old8Lang.AST.Expression.LangValueType language ? IlValueBridge.Unwrap(language) : value;
        return native switch
        {
            T unwrapped => unwrapped,
            null => null,
            _ => throw new TypeError(CurrentPosition, DisplayName(typeof(T)), IlTypeIntrinsics.DescribeType(value),
                "赋值类型不匹配")
        };
    }

    /// <summary>类槽位上的后缀更新：运算结果仍须是该类实例。</summary>
    public static object? PostIncrementClass<T>(ref T? slot, bool isIncrement, SourcePosition position)
        where T : IlClassInstance
    {
        object? value = slot;
        var old = IlDynamicIntrinsics.PostIncrement(ref value, isIncrement, position);
        slot = CastClass<T>(value);
        return old;
    }

    /// <summary>动态值写入 <c>int</c> 字段；与变量不同，枚举值报 <c>TYPE_ERROR</c>。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AssignIntField(object? value, string annotation, string name, string file, int line,
        int column) =>
        value is int typed ? typed : AssignIntFieldSlow(value, annotation, name, file, line, column);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AssignIntFieldSlow(object? value, string annotation, string name, string file, int line,
        int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlDynamicIntrinsics.ToInt(IlDynamicIntrinsics.ValidateFieldType(value, annotation, name,
            new SourcePosition(line, column, file)));
    }

    // 以下供 TrySetField 使用：反射、字典转换等动态写入最终都经过这里，类型不符一律报 TYPE_ERROR。

    public static int StoreInt(object? value, string annotation, string name) =>
        value is int typed
            ? typed
            : IlDynamicIntrinsics.ToInt(
                IlDynamicIntrinsics.ValidateFieldType(value, annotation, name, CurrentPosition));

    public static bool StoreBool(object? value, string annotation, string name) =>
        value is bool typed ? typed : IlDynamicIntrinsics.ToBool(ValidateStore(value, annotation, name));

    public static char StoreChar(object? value, string annotation, string name) =>
        value is char typed ? typed : IlDynamicIntrinsics.ToChar(ValidateStore(value, annotation, name));

    public static string? StoreString(object? value, string annotation, string name) =>
        value as string ?? (IlValueBridge.Unwrap(IlValueBridge.Wrap(ValidateStore(value, annotation, name))) as string);

    public static T? StoreClass<T>(object? value, string annotation, string name) where T : IlClassInstance =>
        value as T ?? CastClass<T>(ValidateStore(value, annotation, name));

    private static SourcePosition CurrentPosition =>
        IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();

    private static object? ValidateStore(object? value, string annotation, string name) =>
        IlDynamicIntrinsics.ValidateType(value, annotation, name, CurrentPosition);

    private static string DisplayName(Type type)
    {
        const string marker = "__cls_";
        var index = type.Name.LastIndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? type.Name : type.Name[(index + marker.Length)..];
    }
}
