using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Debugging;

/// <summary>
/// 基于解释器作用域的变量视图（解释模式调试使用）。
/// </summary>
/// <remarks>
/// 解释模式暂停时持有的是 <see cref="VariateManager"/>，变量以 <see cref="LangValueType"/>
/// 形式存储。这里把值归一化成求值器使用的 CLR 表示：标量与集合取 <c>GetValue()</c>，
/// 用户类实例保留 <see cref="AnyLangValue"/> 以便继续读取字段。
/// </remarks>
public sealed class LangValueDebugVariableProvider(VariateManager manager) : IDebugVariableProvider
{
    /// <inheritdoc />
    public bool TryGetVariable(string name, out object? value)
    {
        var found = manager.GetValue(new LangId(name));
        if (found is null)
        {
            value = null;
            return false;
        }

        value = Normalize(found);
        return true;
    }

    /// <inheritdoc />
    public bool TryGetMember(object? target, string memberName, out object? value)
    {
        switch (target)
        {
            case AnyLangValue instance:
                if (instance.InstanceData.TryGetValue(memberName, out var fieldValue))
                {
                    value = Normalize(fieldValue);
                    return true;
                }

                value = null;
                return false;
            case LangValueType langValue:
                return DebugValueAccess.TryGetMember(Normalize(langValue), memberName, out value);
            default:
                return DebugValueAccess.TryGetMember(target, memberName, out value);
        }
    }

    /// <inheritdoc />
    public bool TryGetIndex(object? target, object? index, out object? value) =>
        DebugValueAccess.TryGetIndex(Normalize(target), index, out value);

    /// <inheritdoc />
    public bool TryGetSlice(object? target, object? start, object? end, object? step, out object? value) =>
        DebugValueAccess.TryGetSlice(Normalize(target), start, end, step, out value);

    /// <inheritdoc />
    public object? Normalize(object? value) => value switch
    {
        null => null,
        AnyLangValue instance => instance,
        LangValueType langValue => langValue.GetValue(),
        _ => value
    };

    /// <inheritdoc />
    public bool IsInstanceOf(object? value, string typeName)
    {
        switch (value)
        {
            case AnyLangValue instance:
            {
                var normalized = typeName.Trim();
                var genericIndex = normalized.IndexOf('<');
                if (genericIndex > 0)
                {
                    normalized = normalized[..genericIndex].Trim();
                }

                return string.Equals(instance.Metadata.ClassName, normalized, StringComparison.Ordinal) ||
                       string.Equals(instance.Metadata.ParentClassName, normalized, StringComparison.Ordinal);
            }
            case LangValueType langValue:
                return DebugValueAccess.IsInstanceOf(Normalize(langValue), typeName);
            default:
                return DebugValueAccess.IsInstanceOf(value, typeName);
        }
    }
}
