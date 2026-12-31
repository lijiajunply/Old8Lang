using System.Runtime.CompilerServices;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>函数值的定长调用与形参绑定：命中定长入口时不创建参数数组和参数包。</summary>
public static partial class IlFast
{
    public static object? Invoke(object? callable, string file, int line, int column, int callLine, int callColumn) =>
        callable is IlCallable { DeclaredFunctionType: null, EntryPoint: IlEntry0 entry }
            ? Registered(entry())
            : InvokeSlow(callable, [], file, line, column, callLine, callColumn);

    public static object? Invoke(object? callable, object? a0, string file, int line, int column, int callLine,
        int callColumn) =>
        callable is IlCallable { DeclaredFunctionType: null, EntryPoint: IlEntry1 entry }
            ? Registered(entry(a0))
            : InvokeSlow(callable, [a0], file, line, column, callLine, callColumn);

    public static object? Invoke(object? callable, object? a0, object? a1, string file, int line, int column,
        int callLine, int callColumn) =>
        callable is IlCallable { DeclaredFunctionType: null, EntryPoint: IlEntry2 entry }
            ? Registered(entry(a0, a1))
            : InvokeSlow(callable, [a0, a1], file, line, column, callLine, callColumn);

    public static object? Invoke(object? callable, object? a0, object? a1, object? a2, string file, int line,
        int column, int callLine, int callColumn) =>
        callable is IlCallable { DeclaredFunctionType: null, EntryPoint: IlEntry3 entry }
            ? Registered(entry(a0, a1, a2))
            : InvokeSlow(callable, [a0, a1, a2], file, line, column, callLine, callColumn);

    public static object? Invoke(object? callable, object? a0, object? a1, object? a2, object? a3, string file,
        int line, int column, int callLine, int callColumn) =>
        callable is IlCallable { DeclaredFunctionType: null, EntryPoint: IlEntry4 entry }
            ? Registered(entry(a0, a1, a2, a3))
            : InvokeSlow(callable, [a0, a1, a2, a3], file, line, column, callLine, callColumn);

    /// <summary>返回任务的函数值仍须登记到结构化并发作用域；常见的 int 结果先行排除。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object? Registered(object? result) =>
        result is null or int ? result : IlStructuredConcurrency.RegisterTaskResult(result);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? InvokeSlow(object? callable, object?[] arguments, string file, int line, int column,
        int callLine, int callColumn)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlStructuredConcurrency.RegisterTaskResult(IlDynamicIntrinsics.InvokeCallable(callable, arguments, [],
            new SourcePosition(callLine, callColumn, file)));
    }

    /// <summary>定长入口的形参：缺少实参时在绑定该形参处报错，保持与逐个绑定相同的错误顺序。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? Bind(object? value, string name, string function, string file, int line, int column) =>
        ReferenceEquals(value, IlCallable.Missing) ? throw MissingArgument(name, function, file, line, column) : value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int BindInt(object? value, string annotation, string name, string function, string file, int line,
        int column) =>
        value is int typed
            ? typed
            : IlDynamicIntrinsics.ToInt(BindValidated(value, annotation, name, function, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double BindDouble(object? value, string annotation, string name, string function, string file,
        int line, int column) =>
        value is double typed
            ? typed
            : IlDynamicIntrinsics.ToDouble(BindValidated(value, annotation, name, function, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool BindBool(object? value, string annotation, string name, string function, string file, int line,
        int column) =>
        value is bool typed
            ? typed
            : IlDynamicIntrinsics.ToBool(BindValidated(value, annotation, name, function, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char BindChar(object? value, string annotation, string name, string function, string file, int line,
        int column) =>
        value is char typed
            ? typed
            : IlDynamicIntrinsics.ToChar(BindValidated(value, annotation, name, function, file, line, column));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? BindString(object? value, string annotation, string name, string function, string file,
        int line, int column) =>
        value as string ?? (string?)BindValidated(value, annotation, name, function, file, line, column);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object? BindValidated(object? value, string annotation, string name, string function, string file,
        int line, int column) =>
        IlDynamicIntrinsics.ValidateParameterType(Bind(value, name, function, file, line, column), annotation, name,
            function, IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(line, column, file));

    private static ArgumentError MissingArgument(string name, string function, string file, int line, int column) =>
        new(new SourcePosition(line, column, file), $"函数 '{function}' 的参数 '{name}' 缺少实参且没有默认值");
}
