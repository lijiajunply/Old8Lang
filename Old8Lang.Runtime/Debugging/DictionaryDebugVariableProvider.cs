using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Debugging;

/// <summary>
/// 基于平面字典的变量视图（虚拟机调试使用）。
/// </summary>
/// <remarks>
/// 虚拟机在暂停时把当前帧的局部变量、闭包捕获变量与全局变量快照成
/// <c>IReadOnlyDictionary&lt;string, object?&gt;</c>，这里直接在该快照上读取，
/// 求值过程不会回写执行状态。
/// </remarks>
public sealed class DictionaryDebugVariableProvider(
    IReadOnlyDictionary<string, object?> locals,
    IReadOnlyDictionary<string, object?>? globals = null) : IDebugVariableProvider
{
    private readonly IReadOnlyDictionary<string, object?> _globals =
        globals ?? new Dictionary<string, object?>(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool TryGetVariable(string name, out object? value)
    {
        if (locals.TryGetValue(name, out value))
        {
            return true;
        }

        return _globals.TryGetValue(name, out value);
    }

    /// <inheritdoc />
    public bool TryGetMember(object? target, string memberName, out object? value) =>
        DebugValueAccess.TryGetMember(target, memberName, out value);

    /// <inheritdoc />
    public bool TryGetIndex(object? target, object? index, out object? value) =>
        DebugValueAccess.TryGetIndex(target, index, out value);

    /// <inheritdoc />
    public bool TryGetSlice(object? target, object? start, object? end, object? step, out object? value) =>
        DebugValueAccess.TryGetSlice(target, start, end, step, out value);

    /// <inheritdoc />
    public object? Normalize(object? value) => value;

    /// <inheritdoc />
    public bool IsInstanceOf(object? value, string typeName)
    {
        if (value is BytecodeObjectInstance instance)
        {
            var normalized = typeName.Trim();
            var genericIndex = normalized.IndexOf('<');
            if (genericIndex > 0)
            {
                normalized = normalized[..genericIndex].Trim();
            }

            return string.Equals(instance.ClassName, normalized, StringComparison.Ordinal) ||
                   instance.Metadata?.BaseClassName is { } parent &&
                   string.Equals(parent, normalized, StringComparison.Ordinal);
        }

        return DebugValueAccess.IsInstanceOf(value, typeName);
    }
}
