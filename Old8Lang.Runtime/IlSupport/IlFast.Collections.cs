using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 列表的内联快速路径。接收者恰为 <see cref="List{T}"/>（元素 <c>object?</c>）时直接操作，
/// 其余类型、越界和需要解包的值都转入既有桥接。
/// </summary>
public static partial class IlFast
{
    /// <summary>元素类型已证明为原生值的 <c>Add</c>；返回被添加的元素。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? ListAddValue(object? receiver, object? value, IRuntimeContext? manager, string file, int line,
        int column, int callLine, int callColumn)
    {
        if (!TryAsList(receiver, out var list))
            return ListAddSlow(receiver, value, manager, file, line, column, callLine, callColumn);
        if (NativeListElementAnnotationStore.GetElementAnnotation(list) is { } annotation)
            value = IlDynamicIntrinsics.ValidateType(value, annotation, "列表元素",
                new SourcePosition(callLine, callColumn, file));
        AddLocked(list, value);
        return value;
    }

    /// <summary>元素类型未知的 <c>Add</c>：语言值须解包、任务须登记，二者走桥接。</summary>
    public static object? ListAdd(object? receiver, object? value, IRuntimeContext? manager, string file, int line,
        int column, int callLine, int callColumn) =>
        value is LangValueType or Task
            ? ListAddSlow(receiver, value, manager, file, line, column, callLine, callColumn)
            : ListAddValue(receiver, value, manager, file, line, column, callLine, callColumn);

    /// <summary>未逃逸出当前函数的列表：没有其他线程可见，追加时不加锁。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? PrivateListAddValue(List<object?>? list, object? value, IRuntimeContext? manager, string file,
        int line, int column, int callLine, int callColumn)
    {
        if (list is null) return ListAddSlow(null, value, manager, file, line, column, callLine, callColumn);
        if (NativeListElementAnnotationStore.GetElementAnnotation(list) is { } annotation)
            value = IlDynamicIntrinsics.ValidateType(value, annotation, "列表元素",
                new SourcePosition(callLine, callColumn, file));
        list.Add(value);
        return value;
    }

    public static object? PrivateListAdd(List<object?>? list, object? value, IRuntimeContext? manager, string file,
        int line, int column, int callLine, int callColumn) =>
        value is LangValueType or Task
            ? ListAddSlow(list, value, manager, file, line, column, callLine, callColumn)
            : PrivateListAddValue(list, value, manager, file, line, column, callLine, callColumn);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? GetItem(List<object?>? list, int index, string file, int line, int column) =>
        list is not null && (uint)index < (uint)list.Count
            ? list[index]
            : GetItemSlow(list, index, file, line, column);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? GetItem(object? collection, int index, string file, int line, int column) =>
        TryAsList(collection, out var list) && (uint)index < (uint)list.Count
            ? list[index]
            : GetItemSlow(collection, index, file, line, column);

    public static object? GetItem(object? collection, object? key, string file, int line, int column) =>
        key is int index
            ? GetItem(collection, index, file, line, column)
            : GetItemSlow(collection, key, file, line, column);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetItem(List<object?>? list, int index, object? value, string file, int line, int column)
    {
        if (list is not null && (uint)index < (uint)list.Count)
        {
            if (NativeListElementAnnotationStore.GetElementAnnotation(list) is { } annotation)
                value = IlDynamicIntrinsics.ValidateType(value, annotation, "列表元素",
                    new SourcePosition(line, column, file));
            list[index] = value;
        }
        else SetItemSlow(list, index, value, file, line, column);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetItem(object? collection, int index, object? value, string file, int line, int column)
    {
        if (TryAsList(collection, out var list) && (uint)index < (uint)list.Count)
        {
            if (NativeListElementAnnotationStore.GetElementAnnotation(list) is { } annotation)
                value = IlDynamicIntrinsics.ValidateType(value, annotation, "列表元素",
                    new SourcePosition(line, column, file));
            list[index] = value;
        }
        else SetItemSlow(collection, index, value, file, line, column);
    }

    public static void SetItem(object? collection, object? key, object? value, string file, int line, int column)
    {
        if (key is int index) SetItem(collection, index, value, file, line, column);
        else SetItemSlow(collection, key, value, file, line, column);
    }

    /// <summary>成员写法 <c>xs.Count</c>；接收者不是列表时读取其同名成员。</summary>
    public static object? ReadCount(object? receiver, string name, IRuntimeContext? manager, string file, int line,
        int column, int callLine, int callColumn)
    {
        if (TryAsList(receiver, out var list)) return list.Count;
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlBuiltInBridge.GetMember(receiver, name, new SourcePosition(callLine, callColumn, file), manager);
    }

    /// <summary>调用写法 <c>xs.Count()</c>；接收者不是列表时调用其同名方法。</summary>
    public static object? InvokeCount(object? receiver, string name, IRuntimeContext? manager, string file, int line,
        int column, int callLine, int callColumn)
    {
        if (TryAsList(receiver, out var list)) return list.Count;
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlStructuredConcurrency.RegisterTaskResult(IlBuiltInBridge.InvokeInstance(receiver, name, [],
            new SourcePosition(callLine, callColumn, file), manager, []));
    }

    /// <summary><c>for-in</c> 的源：列表用结构体枚举器，其余走通用枚举。遍历中修改列表仍抛相同错误。</summary>
    public static ItemSequence Enumerate(object? source) => new(source, default);

    public static ItemSequence Enumerate(object? source, SourcePosition position) => new(source, position);

    public readonly struct ItemSequence(object? source, SourcePosition position)
    {
        public ItemEnumerator GetEnumerator() => new(source, position);
    }

    public struct ItemEnumerator : IDisposable
    {
        private readonly IEnumerator<object?>? _other;
        private List<object?>.Enumerator _items;

        internal ItemEnumerator(object? source, SourcePosition position = default)
        {
            if (TryAsList(source, out var list)) _items = list.GetEnumerator();
            else _other = IlDynamicIntrinsics.Enumerate(source, position).GetEnumerator();
        }

        public object? Current => _other is null ? _items.Current : _other.Current;

        public bool MoveNext() => _other is null ? _items.MoveNext() : _other.MoveNext();

        public void Dispose() => _other?.Dispose();
    }

    /// <summary>精确类型比较比 <c>is</c> 更便宜，也把行为未知的派生列表留给桥接。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAsList(object? value, out List<object?> list)
    {
        if (value is not null && value.GetType() == typeof(List<object?>))
        {
            list = Unsafe.As<List<object?>>(value);
            return true;
        }

        list = null!;
        return false;
    }

    /// <summary>并发 <c>Add</c> 不丢更新，沿用桥接层对接收者加锁的约定；容量提示只在需要扩容时查询。</summary>
    private static void AddLocked(List<object?> list, object? value)
    {
        lock (list)
        {
            if (list.Count == list.Capacity) CapacityListRuntime.EnsureBeforeAdd(list, 1);
            list.Add(value);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? ListAddSlow(object? receiver, object? value, IRuntimeContext? manager, string file, int line,
        int column, int callLine, int callColumn)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlStructuredConcurrency.RegisterTaskResult(IlBuiltInBridge.InvokeInstance(receiver, "Add", [value],
            new SourcePosition(callLine, callColumn, file), manager, []));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? GetItemSlow(object? collection, object? key, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return IlDynamicIntrinsics.GetIndex(collection, key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetItemSlow(object? collection, object? key, object? value, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        IlDynamicIntrinsics.SetIndex(collection, key, value);
    }
}
